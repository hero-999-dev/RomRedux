using System.Security.Cryptography;
using System.Text;

namespace RomRedux;

// An explicit compression binds the selected root to an object. Never obtain a
// work path from history. A scan, even one that succeeds, cannot grant consent.
internal sealed record RepeatTarget(string Path, string Identity, string Run, DateTime When, int Position)
{
    static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);
    internal static string? Key(NodeId id, bool folder, long birth, long nanos)
    {
        if (id == default || birth <= 0 || nanos is < 0 or >= 1_000_000_000) return null;
        var text = FormattableString.Invariant(
            $"RomRedux.Target.1/{(folder ? 'D' : 'F')}/{id.Volume:X16}/{id.Low:X16}/{id.High:X16}/{birth:X16}/{nanos:X8}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    internal static bool LaterRestore(List<HistoryEntry> history, int index, string path)
    {
        string? identity = history[index].TargetKey;
        for (int i = index + 1; i < history.Count; i++)
        {
            var later = history[i];
            // Partial and cancelled restores are deliberate too. An explicit
            // new compression of this root is needed to opt back in.
            if (later.Action == "decompress" && (SelectionPreview.Overlap(path, later.Path) ||
                (identity != null && identity == later.TargetKey))) return true;
        }
        return false;
    }

    internal static Dictionary<string, RepeatTarget> Bound(Memory memory)
    {
        var result = new Dictionary<string, RepeatTarget>(Paths);
        if (!memory.CanProcess) return result;
        var last = new Dictionary<string, int>(Paths);
        var choices = new Dictionary<string, int>(Paths);
        for (int i = 0; i < memory.History.Count; i++)
        {
            var entry = memory.History[i];
            last[entry.Path] = i;
            if (!entry.Repeated) choices[entry.Path] = i;
        }
        foreach (string path in memory.Targets)
        {
            if (!last.TryGetValue(path, out int index) || !choices.TryGetValue(path, out int chosen) ||
                !System.IO.Path.IsPathFullyQualified(path) ||
                path.StartsWith(@"\\", StringComparison.Ordinal) || path != Engine.Normalize(path) ||
                System.IO.Path.GetPathRoot(path) == path) continue;
            var h = memory.History[index];
            // A file that was open during a repeat is tried again next time. A refusal
            // (identity, access, an unknown error) still needs a new manual compression.
            static bool Usable(HistoryEntry x) => x.Action == "compress" && !x.Cancelled &&
                (x.Failed == 0 || x.Changed > 0 || x.Busy >= x.Failed) && x.When.Year >= 2000 && x.When.ToUniversalTime() <= DateTime.UtcNow &&
                x.TargetKey is { Length: 64 } key && key.All(char.IsAsciiHexDigit);
            if (!Usable(h) || !Usable(memory.History[chosen]) || LaterRestore(memory.History, chosen, path)) continue;
            result[path] = new(path, h.TargetKey!, h.Run, h.When, chosen);
        }
        return result;
    }

    internal static Dictionary<string, RepeatTarget> Eligible(Memory memory, Engine engine)
    {
        var available = Bound(memory);
        foreach (var target in available.Values.ToArray())
            if (!target.Current(engine)) available.Remove(target.Path);
        // Deduplicate only after validation. A stale parent must not subsume
        // an independently selected, still valid child.
        return SelectionPreview.Roots(available.Keys).ToDictionary(p => p, p => available[p], Paths);
    }

    internal bool Current(Engine engine) => !engine.IsProtected(Path) && Native.TargetKey(Path) == Identity;

    internal static bool CurrentBatch(Memory memory, Engine engine, IReadOnlyList<RepeatApproval> approvals)
    {
        if (approvals.Count == 0 || !memory.CheckCurrentProfile() ||
            SelectionPreview.Roots(approvals.Select(a => a.Target.Path)).Count != approvals.Count) return false;
        var bound = Bound(memory);
        return approvals.All(a => bound.GetValueOrDefault(a.Target.Path) == a.Target && a.Target.Current(engine));
    }
}

// Names can change after a restore, and a mounted folder can have more than
// one name. Apply a second veto by object ID during the protected walk. A
// recycled ID can only exclude data. It can never make a target eligible.
internal sealed class RestoreFilter
{
    readonly Dictionary<string, int> selected = new(StringComparer.FromComparison(Native.PathComparison));
    readonly Dictionary<NodeId, int> restored = new();
    readonly int last = -1;

    internal RestoreFilter(Memory memory)
    {
        for (int i = 0; i < memory.History.Count; i++)
        {
            var entry = memory.History[i];
            if (!entry.Repeated && entry.Action == "compress") selected[entry.Path] = i;
            if (entry is { Action: "decompress", RestoredObject: { } id } && id != default)
                restored[id] = last = i;
            if (entry.RestoreVetoes is { } vetoes)
                foreach (var veto in vetoes)
                    if (veto != default) restored[veto] = last = i + 1;
        }
    }

    internal Func<NodeId, bool>? Filter(string path)
    {
        int position = selected.GetValueOrDefault(path, -1);
        return position >= last ? null : id => restored.TryGetValue(id, out int seen) && seen > position;
    }
}

// One measurement, valid only for the current review. The queued scan must
// reproduce it before the first write, including the folder and protection set.
// Method is the one the review counted with: the confirmed scan must leave out the same files.
internal sealed record RepeatApproval(RepeatTarget Target, Measurement Stamp, string Scope, int Files, long Bytes,
    Algorithm? Method = null)
{
    internal string Path => Target.Path;
    internal bool Matches(TargetResult result) => !result.Unavailable && result.Path == Path &&
        result.TargetKey == Target.Identity && result.Scope == Scope &&
        result.LooseFiles == Files && result.Loose == Bytes &&
        result.ReviewStamp is { } now && Stamp.Root == now.Root && Stamp.RootWrite == now.RootWrite &&
        Stamp.Fingerprint == now.Fingerprint && Stamp.Files == now.Files && Stamp.Disk == now.Disk && Stamp.Size == now.Size;
}
