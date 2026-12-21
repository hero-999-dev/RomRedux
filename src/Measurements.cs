using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RomRedux;

// Only aggregate readings are persisted. The cache never contains a work list or a
// permission, and it has no separate file whose ownership has to be established.
internal sealed record Measurement(string Path, NodeId Root, long RootWrite, DateTime MeasuredUtc,
    int Files, long Size, long Disk, long Gain, string Fingerprint, GainEstimates? Gains = null)
{
    internal const int Limit = 512;
    internal bool Valid(DateTime now) =>
        !string.IsNullOrEmpty(Path) && Root != default && RootWrite > 0 &&
        MeasuredUtc.Kind == DateTimeKind.Utc && MeasuredUtc <= now && now - MeasuredUtc <= TimeSpan.FromDays(7) &&
        Files >= 0 && Size >= 0 && Disk >= 0 && Gains != null && Gains.Valid(Size) && Gains.Default == Gain &&
        Fingerprint is { Length: 64 } && Fingerprint.All(char.IsAsciiHexDigit);

    // Check the currently selected name, never a path obtained from the cache.
    internal static bool RootStamp(string path, out NodeId id, out long written)
    {
        written = 0;
        if (!Native.Identity(path, false, out id, out _, out _) || id == default) return false;
        try
        {
            written = File.GetLastWriteTimeUtc(path).ToFileTimeUtc();
            return written > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or System.Security.SecurityException) { return false; }
    }

    internal bool SameRoot(string path) =>
        RootStamp(path, out var id, out long written) && id == Root && written == RootWrite;
}

// A changed file in a subdirectory need not affect the top directory's timestamp.
// Feed the metadata from the protected scan into a bounded, streaming digest. A
// different enumeration order can only cause a miss. No sample bytes are stored.
internal sealed class MeasurementScan : IDisposable
{
    readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    readonly NodeId root;
    readonly long written;
    public bool Complete { get; set; }
    internal MeasurementScan(string path) => Complete = Measurement.RootStamp(path, out root, out written);

    internal void Include(string path, FileVersion v, long disk, bool compressed, bool blocked, bool eligible)
    {
        if (!Complete) return;
        if (v.Id == default) { Complete = false; return; }
        ReadOnlySpan<ulong> fields = [
            (ulong)path.Length, v.Id.Volume, v.Id.Low, v.Id.High, (ulong)v.Length,
            (ulong)v.Written, (ulong)v.Changed, (ulong)v.Created, v.Links, v.Attributes,
            v.WriteNsec, v.ChangeNsec, (ulong)disk, compressed ? 1UL : 0, blocked ? 1UL : 0, eligible ? 1UL : 0
        ];
        hash.AppendData(MemoryMarshal.AsBytes(fields));
        hash.AppendData(MemoryMarshal.AsBytes(path.AsSpan()));
    }

    internal Measurement? Finish(TargetResult result, Measurement? previous)
    {
        if (!Complete || !Measurement.RootStamp(result.Path, out var id, out long stamp) ||
            id != root || written != stamp) return null;
        string digest = Convert.ToHexString(hash.GetHashAndReset());
        if (previous != null && previous.Root == root && previous.RootWrite == written &&
            previous.Fingerprint == digest && previous.Size == result.Logical && previous.Disk == result.DiskBefore &&
            previous.Files == result.Files && previous.Gains?.Valid(result.Loose) == true && previous.Valid(DateTime.UtcNow))
        {
            result.Estimate(previous.Gains);
            result.ReusedEstimate = true;
            return previous;
        }
        return new Measurement(result.Path, root, written, DateTime.UtcNow, result.Files, result.Logical,
            result.DiskBefore, 0, digest);
    }

    public void Dispose() => hash.Dispose();
}

public sealed partial class Memory
{
    // Old profiles opt out. Corrupt optional cache entries are discarded independently
    // of the profile's exclusion list and its recovery copy.
    public bool MeasureOnStartup { get; set; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal JsonElement? Measurements { get; private set; }
    readonly Dictionary<string, Measurement> readings = new(Paths);
    readonly Dictionary<string, IdleReference> idleReadings = new(StringComparer.Ordinal);
    internal IdleReference? IdleReading(string key) => idleReadings.GetValueOrDefault(key);

    internal bool RememberIdleReadings(List<IdleReference> first)
    {
        if (!SuggestWhenIdle || !CheckCurrentProfile()) return false;
        bool added = false;
        foreach (var item in first)
        {
            if (idleReadings.Count >= Measurement.Limit) break;
            if (item.Valid(DateTime.UtcNow)) added |= idleReadings.TryAdd(item.Key, item);
        }
        return !added || Save();
    }
    // Take the snapshot on the UI thread. Saving an unrelated preference while
    // the worker scans must not mutate the dictionary under its enumerator.
    internal IReadOnlyDictionary<string, Measurement> PreviousReadings => new Dictionary<string, Measurement>(readings, Paths);

    void LoadReadings()
    {
        var cache = Measurements;
        Measurements = null;
        try { ReadEntries(cache); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            readings.Clear();
            idleReadings.Clear();
        }
    }

    void ReadEntries(JsonElement? cache)
    {
        if (!CanProcess || copyRevision == null || cache is not JsonElement { ValueKind: JsonValueKind.Object } obj ||
            !obj.TryGetProperty("Format", out var tag) || tag.ValueKind != JsonValueKind.String ||
            tag.GetString() != "RomRedux.Measurements.1" ||
            !obj.TryGetProperty("Protection", out var key) || key.ValueKind != JsonValueKind.String ||
            key.GetString() != copyRevision ||
            !obj.TryGetProperty("Entries", out var array) || array.ValueKind != JsonValueKind.Array ||
            array.GetArrayLength() > Measurement.Limit || !obj.TryGetProperty("Checksum", out var checksum) ||
            checksum.ValueKind != JsonValueKind.String ||
            checksum.GetString() != Digest(JsonSerializer.SerializeToUtf8Bytes(array))) return;
        var targets = new HashSet<string>(Targets, Paths);
        DateTime now = DateTime.UtcNow;
        foreach (var item in array.EnumerateArray())
        {
            try
            {
                var value = item.Deserialize<Measurement>();
                if (value != null && value.Valid(now) && targets.Contains(value.Path)) readings[value.Path] = value;
            }
            catch (JsonException) { }
        }
        if (!SuggestWhenIdle || !obj.TryGetProperty("Idle", out var idle) || idle.ValueKind != JsonValueKind.Array ||
            idle.GetArrayLength() > Measurement.Limit || !obj.TryGetProperty("IdleChecksum", out var digest) ||
            digest.ValueKind != JsonValueKind.String || digest.GetString() != Digest(JsonSerializer.SerializeToUtf8Bytes(idle))) return;
        foreach (var element in idle.EnumerateArray())
        {
            try
            {
                var item = element.Deserialize<IdleReference>();
                if (item != null && item.Valid(now)) idleReadings.TryAdd(item.Key, item);
            }
            catch (JsonException) { }
        }
    }

    void PrepareReadings(bool reset, string protection)
    {
        if (reset) readings.Clear();
        var targets = new HashSet<string>(Targets, Paths);
        DateTime now = DateTime.UtcNow;
        if (reset || !SuggestWhenIdle) idleReadings.Clear();
        if (idleReadings.Count > 0)
        {
            var latest = new Dictionary<string, HistoryEntry>(Paths);
            foreach (var entry in History)
                if (targets.Contains(entry.Path) && !entry.UnfinishedRepeat) latest[entry.Path] = entry;
            var keep = latest.Values.Where(IdleReference.Legacy).Select(IdleReference.KeyOf).ToHashSet(StringComparer.Ordinal);
            foreach (var item in idleReadings.Values.ToArray())
                if (!keep.Contains(item.Key) || !item.Valid(now)) idleReadings.Remove(item.Key);
        }
        foreach (var item in readings.Values.ToArray())
            if (!targets.Contains(item.Path) || !item.Valid(now)) readings.Remove(item.Path);
        foreach (var entry in readings.Values.OrderByDescending(x => x.MeasuredUtc).Skip(Measurement.Limit).ToArray())
            readings.Remove(entry.Path);
        // This is a corruption check for optional display data. All authorization
        // decisions still come from the live profile and filesystem.
        Measurements = readings.Count == 0 && idleReadings.Count == 0 ? null : JsonSerializer.SerializeToElement(new
        {
            Format = "RomRedux.Measurements.1",
            Protection = protection,
            Entries = readings.Values,
            Checksum = Digest(JsonSerializer.SerializeToUtf8Bytes(readings.Values)),
            Idle = idleReadings.Values,
            IdleChecksum = Digest(JsonSerializer.SerializeToUtf8Bytes(idleReadings.Values)),
        });
    }

    internal void ForgetReadings() => readings.Clear();

    // A previous reading is explicitly historical until the full metadata pass
    // has verified it. Never open a file to show a measurement at startup.
    internal IEnumerable<(string Path, Measurement Reading)> LastReadings()
    {
        if (!CanProcess || readings.Count == 0) yield break;
        var engine = CreateEngine();
        if (!CanProcess) yield break;
        foreach (string path in SelectionPreview.Restored(Targets))
        {
            if (readings.TryGetValue(path, out var item) && item.Valid(DateTime.UtcNow) &&
                !engine.IsProtected(path) && item.SameRoot(path)) yield return (path, item);
        }
    }

    // Only the UI can commit a finished preview while it owns the operation lease.
    internal bool RememberReadings(IReadOnlyList<TargetResult> results)
    {
        if (!CanProcess || operation == null || !Current()) return false;
        bool changed = false;
        var targets = new HashSet<string>(Targets, Paths);
        var measured = new HashSet<string>(results.Select(x => x.Path), Paths);
        foreach (var key in readings.Keys.ToArray())
            if (!measured.Contains(key) && measured.Any(p => SelectionPreview.Overlap(key, p)))
                changed |= readings.Remove(key);
        foreach (var r in results)
        {
            if (!targets.Contains(r.Path) || r.Unavailable || r.Reading is not { } entry)
                changed |= readings.Remove(r.Path);
            else if (!readings.TryGetValue(r.Path, out var previous) || previous != entry)
            {
                readings[r.Path] = entry;
                changed = true;
            }
        }
        return changed;
    }
}
