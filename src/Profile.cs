using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RomRedux;

// One profile can be open in more than one window, or in the weekly worker.
// Compare its contents under a process-wide file lock. Hold the lock from the
// last check until an operation and its history write have both finished.
public sealed partial class Memory
{
    const int CurrentFormat = 1;
    const string CopyKind = "RomRedux.Protection.1";
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);

    sealed class ProtectionCopy
    {
        public string Kind { get; set; } = "";
        public required List<string> Excluded { get; set; }
        public required Dictionary<string, NodeId[]> Folders { get; set; }
    }

    [JsonInclude] internal int ProtectionFormat { get; private set; }
    [JsonIgnore] public bool NeedsReview { get; private set; }
    [JsonIgnore] public bool IsStale { get; private set; }
    [JsonIgnore] public bool SaveFailed { get; private set; }
    [JsonIgnore] public bool Unavailable { get; private set; }
    [JsonIgnore] public bool BusyElsewhere { get; private set; }
    [JsonIgnore] public bool CanProcess => !NeedsReview && !IsStale && !SaveFailed && !Unavailable && !BusyElsewhere;

    internal string ProfileFile => file;
    string CopyFile => file + ".protection.json";
    string LockFile => file + ".lock";
    static readonly byte[] LockHeader = "RomRedux.Profile.1\n"u8.ToArray();
    string? revision, copyRevision;
    /// <summary>Changes with the protected folders. Figures measured under another one are not used.</summary>
    internal string? ProtectionStamp => copyRevision;
    Dictionary<string, NodeId[]> folders = new(Paths);
    List<string> savedExclusions = [];
    Lease? operation;
    bool ownPending;

    internal string Warning => Unavailable ? L.T("Ayarlar okunamadı. Erişimi kontrol edip uygulamayı yeniden aç.")
        : IsStale ? L.T("Ayarlar başka bir pencerede değişti. Güncel korumayı yüklemek için bu pencereyi yeniden aç.")
        : NeedsReview ? L.T("Koruma listesi doğrulanamadı. İşlemler durdu. Korunanlar listesini kontrol et.")
        : BusyElsewhere ? L.T("Başka bir pencere bu ayarları kullanıyor. İşlem bitince tekrar dene.")
        : SaveFailed ? L.T("Ayarlar kaydedilemedi. Bu penceredeki korumalar geçerli. İşlemler durdu.")
        : "";

    static bool StorageFailure(Exception e) => e is IOException or UnauthorizedAccessException or
        System.Security.SecurityException or NotSupportedException or ArgumentException;

    static bool ValidPath(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\0')) return false;
        try { _ = Engine.Normalize(name); return true; }
        catch (Exception e) when (StorageFailure(e)) { return false; }
    }

    static bool Valid(List<string>? paths) => paths != null && paths.All(ValidPath);

    static bool SafeFile(string path)
    {
        return Engine.SafePath(path) && Native.Identity(path, false, out _, out bool folder, out uint links)
            && !folder && links == 1;
    }

    static byte[]? ReadProfile(string path)
    {
        if (!Engine.SafePath(path, allowMissing: true)) throw new IOException();
        try
        {
            _ = File.GetAttributes(path);
            if (!SafeFile(path)) throw new IOException();
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    /// <summary>
    /// A small file beside the memory for figures that can be read again at any time, with the same care about links as
    /// the memory itself. It never decides anything: a missing or broken one only means reading once more.
    /// </summary>
    internal byte[]? ReadBeside(string name)
    {
        try { return Beside(name) is { } path ? ReadProfile(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal void WriteBeside(string name, byte[] bytes)
    {
        try
        {
            if (Beside(name) is { } path && Directory.Exists(Path.GetDirectoryName(path))) Replace(path, bytes, Digest(ReadProfile(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    string? Beside(string name) => file.Length == 0 ? null : Path.Combine(Path.GetDirectoryName(file)!, name);

    static string? Digest(byte[]? bytes) => bytes == null ? null : Convert.ToHexString(SHA256.HashData(bytes));

    static Memory Parse(byte[] bytes)
    {
        string json = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        var memory = JsonSerializer.Deserialize<Memory>(json, Options) ?? throw new JsonException();
        if (!Valid(memory.Excluded) || !Valid(memory.Targets) || memory.History == null ||
            memory.History.Any(h => h == null || h.Path == null || h.Run == null || h.Action == null) ||
            memory.Suggestions == null || memory.Suggestions.Any(s => s == null || !ValidPath(s.Path)) ||
            memory.Algorithm == null || memory.Language == null || memory.Theme == null ||
            memory.ReportProofs == null || memory.ProtectionFormat is < 0 or > CurrentFormat)
            throw new JsonException();
        // Pre-0.5 profiles were Turkish. Absence of Language has a meaning distinct from "".
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty(nameof(Language), out _)) memory.Language = "tr";
        if (!root.TryGetProperty(nameof(Excluded), out _) &&
            (memory.ProtectionFormat != 0 || !root.TryGetProperty(nameof(Algorithm), out _))) throw new JsonException();
        return memory;
    }

    static ProtectionCopy ParseCopy(byte[] bytes)
    {
        var copy = JsonSerializer.Deserialize<ProtectionCopy>(bytes, Options) ?? throw new JsonException();
        if (copy.Kind != CopyKind || !Valid(copy.Excluded) || copy.Folders == null ||
            copy.Folders.Any(pair => !ValidPath(pair.Key) || pair.Value == null || pair.Value.Contains(default)))
            throw new JsonException();
        return copy;
    }

    // Never replace either the unreadable file or a previous .bad copy. Startup
    // may inspect the same profile twice (theme first, then the window).
    static void Retain(string path, byte[] bytes)
    {
        string bad = path + ".bad";
        if (File.Exists(bad) || Directory.Exists(bad))
        {
            if (SafeFile(bad) && File.ReadAllBytes(bad).AsSpan().SequenceEqual(bytes)) return;
            bad += "." + Digest(bytes);
            if (File.Exists(bad) && SafeFile(bad) && File.ReadAllBytes(bad).AsSpan().SequenceEqual(bytes)) return;
        }
        WriteNew(bad, bytes);
    }

    public static Memory Load(string? file = null)
    {
        var memory = new Memory();
        try
        {
            string path = Path.GetFullPath(file ?? Locate());
            byte[]? main = ReadProfile(path);
            if (main != null)
            {
                try { memory = Parse(main); }
                catch (JsonException)
                {
                    memory.NeedsReview = true;
                    Retain(path, main);
                }
            }
            memory.file = path;
            memory.revision = Digest(main);
            byte[]? safety = ReadProfile(memory.CopyFile);
            memory.copyRevision = Digest(safety);
            if (safety != null)
            {
                try
                {
                    ProtectionCopy copy = ParseCopy(safety);
                    memory.folders = new(copy.Folders, Paths);
                    if (main == null || !memory.Excluded.SequenceEqual(copy.Excluded, Paths))
                    {
                        memory.Excluded = memory.Excluded.Union(copy.Excluded, Paths).ToList();
                        memory.NeedsReview = true;
                    }
                }
                catch (JsonException)
                {
                    memory.NeedsReview = true;
                    Retain(memory.CopyFile, safety);
                }
            }
            else if (memory.ProtectionFormat != 0) memory.NeedsReview = true;
            memory.savedExclusions = [.. memory.Excluded];
            if (File.Exists(memory.LockFile))
            {
                try
                {
                    using FileStream handle = memory.OpenLock(create: false);
                    if (ReadPending(handle)) memory.NeedsReview = true;
                }
                catch (IOException) { memory.BusyElsewhere = true; }
            }
        }
        catch (Exception e) when (StorageFailure(e)) { memory.Unavailable = true; }
        memory.LoadReadings();
        return memory;
    }

    bool Current()
    {
        if (IsStale || Unavailable) return false;
        if (file.Length == 0) return true; // An in-memory model has no other writer.
        try
        {
            if (Digest(ReadProfile(file)) == revision && Digest(ReadProfile(CopyFile)) == copyRevision) return true;
            IsStale = true;
        }
        catch (Exception e) when (StorageFailure(e)) { SaveFailed = true; }
        return false;
    }

    // A copy is also used for previews, suggestions, weekly selection and recovery.
    public Engine CreateEngine()
    {
        if (CanProcess && operation == null && file.Length > 0 && File.Exists(LockFile))
        {
            try
            {
                using FileStream handle = OpenLock(create: false);
                if (ReadPending(handle)) NeedsReview = true;
            }
            catch (Exception e) when (StorageFailure(e)) { BusyElsewhere = true; }
        }
        return new(Excluded, folders, !CanProcess || !Current());
    }

    sealed class Lease(Memory owner, FileStream handle) : IDisposable
    {
        public readonly FileStream Handle = handle;
        public void Dispose()
        {
            Handle.Dispose();
            if (owner.operation == this) owner.operation = null;
        }
    }

    static bool ReadPending(FileStream stream)
    {
        stream.Position = 0;
        Span<byte> header = stackalloc byte[LockHeader.Length];
        stream.ReadExactly(header);
        if (!header.SequenceEqual(LockHeader) || stream.Length != LockHeader.Length + 1) throw new IOException();
        return stream.ReadByte() != 0;
    }

    static void Mark(FileStream stream, bool pending)
    {
        stream.Position = LockHeader.Length;
        stream.WriteByte(pending ? (byte)1 : (byte)0);
        stream.Flush(true);
    }

    FileStream OpenLock(bool create)
    {
        string path = LockFile;
        if (!Engine.SafePath(path, allowMissing: true)) throw new IOException();
        if (create && !File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!Engine.SafePath(path, allowMissing: true)) throw new IOException();
            using var fresh = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            fresh.Write(LockHeader);
            Mark(fresh, false);
            HandBack?.Invoke(path);
        }
        if (!SafeFile(path)) throw new IOException();
        return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    Lease? Acquire(bool review = false, bool retry = false)
    {
        if (file.Length == 0 || Unavailable || IsStale || (NeedsReview && !review) || (SaveFailed && !retry)) return null;
        FileStream? stream = null;
        try
        {
            stream = OpenLock(create: true);
            BusyElsewhere = false;
            if (ReadPending(stream) && !ownPending && !review) { NeedsReview = true; return null; }
            if (!Current())
            {
                // A temporarily unreadable main file must not allow a weekly run
                // with older exclusions after the file becomes readable again.
                if (retry && SaveFailed && !IsStale && !Excluded.SequenceEqual(savedExclusions, Paths))
                {
                    ownPending = true;
                    Mark(stream, true);
                }
                return null;
            }
            var lease = new Lease(this, stream);
            stream = null;
            return lease;
        }
        catch (Exception e) when (StorageFailure(e))
        {
            if (e is IOException && File.Exists(LockFile) && stream == null) BusyElsewhere = true;
            else SaveFailed = true;
            return null;
        }
        finally { stream?.Dispose(); }
    }

    public IDisposable? BeginOperation()
    {
        if (operation != null) return null;
        return operation = Acquire();
    }

    internal IDisposable? BeginIdleCheck()
    {
        if (!CanProcess) return null;
        var lease = BeginOperation();
        // Another window won a race. The timer may retry, but it must not
        // leave this window disabled just because a passive check lost it.
        if (lease == null && BusyElsewhere) BusyElsewhere = false;
        return lease;
    }

    internal bool CheckCurrentProfile() => operation != null && CanProcess && Current();

    static void WriteNew(string path, byte[] bytes)
    {
        if (!Engine.SafePath(path, allowMissing: true)) throw new IOException();
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(true);
        HandBack?.Invoke(path);
    }

    static string Replace(string path, byte[] bytes, string? expected)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WriteNew(temp, bytes);
            if (!SafeFile(temp) || Digest(ReadProfile(path)) != expected) throw new IOException();
            File.Move(temp, path, overwrite: expected != null);
            string hash = Digest(bytes)!;
            if (Digest(ReadProfile(path)) != hash) throw new IOException();
            return hash;
        }
        finally
        {
            if (SafeFile(temp) && Digest(ReadProfile(temp)) == Digest(bytes)) File.Delete(temp);
        }
    }

    public bool Save() => Store(review: false);

    // Only the explicit on-screen confirmation can end recovery. A preferences
    // change, a scheduled run or closing the window cannot accept an empty list.
    public bool ConfirmProtection() => NeedsReview && Store(review: true);

    bool Store(bool review)
    {
        if (NeedsReview && !review) return false;
        using var temporary = operation == null ? Acquire(review, retry: true) : null;
        Lease? lease = operation ?? temporary;
        if (lease == null || !Current()) return false;
        try
        {
            if (!Valid(Excluded)) throw new IOException();
            var remembered = Protection.Remember(Excluded, folders);
            var merged = savedExclusions.Union(Excluded, Paths).ToList();
            var body = CopyBytes(Excluded, remembered);
            bool changingProtection = review || copyRevision != Digest(body) || ownPending;
            if (changingProtection)
            {
                // Commit additions before replacing the main file. On removal keep the
                // previous restrictions until both files have been verified.
                ownPending = true;
                Mark(lease.Handle, true);
                var interim = merged.SequenceEqual(Excluded, Paths)
                    ? body : CopyBytes(merged, Protection.Remember(merged, folders));
                if (Digest(interim) != copyRevision) copyRevision = Replace(CopyFile, interim, copyRevision);
            }
            PrepareReadings(review || !savedExclusions.SequenceEqual(Excluded, Paths) ||
                changingProtection && ProtectionFormat > 0, Digest(body)!);
            ProtectionFormat = CurrentFormat;
            byte[] updated = JsonSerializer.SerializeToUtf8Bytes(this, Options);
            revision = Replace(file, updated, revision);
            if (changingProtection)
            {
                if (Digest(body) != copyRevision) copyRevision = Replace(CopyFile, body, copyRevision);
                Mark(lease.Handle, false);
                ownPending = false;
            }
            savedExclusions = [.. Excluded];
            folders = remembered;
            SaveFailed = NeedsReview = BusyElsewhere = false;
            return true;
        }
        catch (Exception e) when (StorageFailure(e) || e is JsonException)
        {
            SaveFailed = true;
            return false;
        }
    }

    static byte[] CopyBytes(List<string> excluded, Dictionary<string, NodeId[]> remembered) =>
        JsonSerializer.SerializeToUtf8Bytes(new ProtectionCopy
        {
            Kind = CopyKind, Excluded = excluded, Folders = remembered,
        }, Options);
}
