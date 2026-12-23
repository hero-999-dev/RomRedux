namespace RomRedux;

// A path and a file system object are two independent reasons to leave something alone.
// Keep the original name even if the directory moves or that name is reused.
internal readonly record struct NodeId(ulong Volume, ulong Low, ulong High = 0);

// Collected from the same metadata read as Probe, before a file can enter the queue.
// Last access is intentionally absent. Simply reading the file must not invalidate it.
internal readonly record struct FileVersion(NodeId Id, long Length, long Written, long Changed,
    long Created, uint Links, uint Attributes, uint WriteNsec = 0, uint ChangeNsec = 0);

internal sealed class Protection
{
    readonly HashSet<NodeId> folders = [];
    readonly HashSet<NodeId> files = [];
    readonly HashSet<string> names = new(StringComparer.FromComparison(Native.PathComparison));
    readonly HashSet<string> physical = new(StringComparer.FromComparison(Native.PathComparison));
    readonly bool blocked;
#if LINUX
    readonly MountAliases mounts = new();
#endif

    public Protection(IEnumerable<string>? excluded, IReadOnlyDictionary<string, NodeId[]>? remembered, bool blocked)
    {
        this.blocked = blocked;
        if (blocked) return;
        foreach (string path in Engine.BuiltInProtected.Concat(excluded ?? []))
        {
            string full = Engine.Normalize(path);
            names.Add(full);
            if (remembered != null && remembered.TryGetValue(full, out NodeId[]? ids))
                foreach (var id in ids) folders.Add(id);
            if (!Local(full)) continue;
            // Only a protected name may be resolved through a link, and only to obtain
            // metadata for the deny list. Work paths never get that exception.
            if (Identify(full, true, out var identity, out var directory, out string? canonical))
            {
                (directory ? folders : files).Add(identity);
                if (canonical != null) physical.Add(canonical);
            }
        }
    }

    static bool Local(string path) => !OperatingSystem.IsWindows() || !path.StartsWith(@"\\", StringComparison.Ordinal);

    internal static Dictionary<string, NodeId[]> Remember(IEnumerable<string> paths, Dictionary<string, NodeId[]> existing)
    {
        var result = new Dictionary<string, NodeId[]>(StringComparer.FromComparison(Native.PathComparison));
        foreach (string path in paths)
        {
            string full = Engine.Normalize(path);
            HashSet<NodeId> ids = existing.TryGetValue(full, out var prior) ? [.. prior] : [];
            if (Local(full) && Native.Identity(full, true, out var id, out bool folder, out _) && folder) ids.Add(id);
            if (ids.Count > 0) result[full] = ids.ToArray();
        }
        return result;
    }

    bool Identify(string path, bool resolve, out NodeId id, out bool directory, out string? canonical)
    {
#if MAC || LINUX
        canonical = null;
        if (!Native.Identity(path, resolve, out id, out directory, out _)) return false;
#if LINUX
        canonical = mounts.Physical(path);
#endif
        return true;
#else
        return Native.ReadIdentity(path, resolve, true, out id, out directory, out _, out canonical);
#endif
    }

    static bool Contains(HashSet<string> set, string path)
    {
        foreach (string p in set)
            if (path.StartsWith(p, Native.PathComparison) && (path.Length == p.Length ||
                Path.EndsInDirectorySeparator(p) || path[p.Length] == Path.DirectorySeparatorChar)) return true;
        return false;
    }

    // A folder replacement, volume change or different exclusions makes a trend
    // ambiguous. This digest is for display only. It never grants access to a path.
    // A single file may legitimately receive a new inode during an APFS exchange.
    internal string? Scope(string path, FileAttributes attributes)
    {
        if (blocked || !Native.Identity(path, false, out var id, out var directory, out _) ||
            id == default || directory != attributes.HasFlag(FileAttributes.Directory)) return null;
        static string Key(NodeId n) => $"{n.Volume:X16}{n.Low:X16}{n.High:X16}";
        string root = directory ? "D" + Key(id) : $"F{id.Volume:X16}";
        string input = string.Join('\0', root, string.Join('\0', names.Order(StringComparer.Ordinal)),
            string.Join('\0', folders.Select(Key).Order(StringComparer.Ordinal)),
            string.Join('\0', files.Select(Key).Order(StringComparer.Ordinal)));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input)));
    }

    // Children of an already checked directory can use this inexpensive name check.
    public bool ByName(string full) => blocked || Native.IsProtectedName(Path.GetFileName(full)) || Contains(names, full);

    public bool ByFileId(NodeId id) => files.Contains(id) || folders.Contains(id);

    public bool Denies(string path, bool allowMissing = false, Func<NodeId, bool>? restored = null)
    {
        if (blocked) return true;
        string full = Engine.Normalize(path);
        if (ByName(full) || !Engine.SafePath(full, allowMissing)) return true;
        // A selected file, its parent, an alias of a parent and a renamed folder are all
        // covered. Never rely on Unicode folding for a file system's notion of equality.
        for (string? part = full; part != null; part = Path.GetDirectoryName(part))
        {
            if (!Identify(part, false, out var id, out _, out var canonical))
            {
                if (allowMissing && Missing(part)) continue;
                return true;
            }
            if (ByFileId(id) || restored?.Invoke(id) == true || (canonical != null && Contains(physical, canonical))) return true;
        }
        return false;
    }

    /// <summary>
    /// For walking down from a folder that Denies has passed: asks only about this folder, not again about every
    /// one above it. Good for listing names and sizes. Before a file's contents are read or changed, Denies has the word.
    /// </summary>
    public bool DeniesBelow(string dir, Func<NodeId, bool>? restored = null) =>
        ByName(dir) || !Identify(dir, false, out var id, out bool folder, out var canonical) ||
        !folder || ByFileId(id) || restored?.Invoke(id) == true || (canonical != null && Contains(physical, canonical));

    static bool Missing(string path)
    {
        try { File.GetAttributes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }
}

#if LINUX
// A bind mount can start *below* an excluded directory. Its root's inode then
// differs from that directory's inode. Compare the underlying paths on the same
// device as well, including Btrfs subvolume roots. Never use these names for I/O.
sealed class MountAliases
{
    readonly List<(string Mount, string Root)> entries = [];

    public MountAliases()
    {
        try
        {
            foreach (string line in File.ReadLines("/proc/self/mountinfo"))
            {
                string[] fields = line.Split(' ', 6);
                if (fields.Length != 6 || !fields[3].StartsWith('/') || !fields[4].StartsWith('/')) continue;
                entries.Add((Unescape(fields[4]), fields[2] + Unescape(fields[3]).TrimEnd('/')));
            }
            entries.Sort((a, b) => b.Mount.Length.CompareTo(a.Mount.Length));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { entries.Clear(); }
    }

    static string Unescape(string value) => value.Replace(@"\040", " ").Replace(@"\011", "\t")
        .Replace(@"\012", "\n").Replace(@"\134", @"\");

    public string? Physical(string path)
    {
        foreach (var (mount, root) in entries)
        {
            if (mount == "/") return root + path;
            if (path.StartsWith(mount, StringComparison.Ordinal) &&
                (path.Length == mount.Length || path[mount.Length] == '/')) return root + path[mount.Length..];
        }
        return null;
    }
}
#endif
