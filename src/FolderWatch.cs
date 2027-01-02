using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>
/// Knows which compressed folders have changed. Windows keeps one flag for each folder and this looks at it at every beat:
/// no thread, no buffer and no file names, so watching costs next to no memory. What changed is for the check to find out.
/// </summary>
internal sealed class FolderWatch : IDisposable
{
    /// <summary>An update or a copy is over when nothing has changed for this long.</summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromMinutes(10);
    /// <summary>A folder that never comes to rest is looked at after this long, and no folder more often than this.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromHours(1);

    internal static string Option => L.T("Klasörleri izle");
    internal static string Hint => L.F("Sıkıştırdığın bir klasör değişip kazancını kaybedince, örneğin bir oyun güncellenince, haber verir. Açınca ve her oturum açılışında klasörlere arka planda bir kez bakar; “Ne geri doldu?” böylece hazır olur. Kendiliğinden sıkıştırmaz, harici diskleri izlemez. “{0}” ayarını da açar.", Background.Option);

    internal static string Ended => L.F("“{0}” ayarı da kapandı. RomRedux klasörleri yalnızca arka planda çalışırken izleyebilir.", Option);

    sealed class Item(string key, IntPtr handle)
    {
        internal string Key = key;
        internal readonly IntPtr Handle = handle;
        internal TimeSpan? First, Last, Checked, Tried;
        internal bool Unreadable;
        internal readonly DateTime Since = DateTime.UtcNow;
        internal DateTime? Noticed;
    }

    readonly Dictionary<string, Item> items = new(StringComparer.OrdinalIgnoreCase);
    readonly Func<TimeSpan> clock;
    readonly Func<DriveInfo, bool> external;

    internal FolderWatch(Func<TimeSpan>? clock = null, Func<DriveInfo, bool>? external = null)
    {
        this.clock = clock ?? (() => TimeSpan.FromMilliseconds(Environment.TickCount64));
        this.external = external ?? Native.IsExternal;
    }

    internal int Count => items.Count;

    /// <summary>Since when each folder is watched without a break, and when a change was last seen in it.</summary>
    internal WatchedFolder[] State => [.. items.Select(i => new WatchedFolder(i.Key, i.Value.Since, i.Value.Noticed, i.Value.Unreadable))];

    /// <summary>
    /// Watches exactly these folders, each with the key of its last compression. A folder with a new key was just worked on
    /// by RomRedux itself, so what was noticed about it until now no longer counts. Its watching goes on without a break.
    /// </summary>
    internal void Use(IEnumerable<KeyValuePair<string, string>> folders)
    {
        var wanted = new Dictionary<string, string>(folders, StringComparer.OrdinalIgnoreCase);
        foreach (string path in items.Keys.Where(p => !wanted.ContainsKey(p)).ToArray()) Drop(path);
        if (items.Any(i => wanted[i.Key] != i.Value.Key)) Notice();
        foreach (var (path, key) in wanted)
        {
            if (items.TryGetValue(path, out Item? known))
            {
                if (known.Key != key) (known.Key, known.First, known.Last, known.Checked, known.Tried, known.Unreadable) = (key, null, null, null, null, false);
                continue;
            }
            if (!Watchable(path)) continue;
            IntPtr handle = FindFirstChangeNotificationW(Native.LongPath(path), true, Names | Sizes | Writes);
            if (handle != Invalid) items[path] = new(key, handle);
        }
    }

    // An open handle would keep Windows from ejecting an external drive.
    bool Watchable(string path)
    {
        try
        {
            var drive = new DriveInfo(Native.VolumeOf(path));
            return drive.DriveType == DriveType.Fixed && drive.IsReady && drive.DriveFormat == "NTFS" && !external(drive) && Directory.Exists(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>Takes up Windows' flags.</summary>
    internal void Notice()
    {
        if (items.Count == 0) return;
        TimeSpan now = clock();
        List<string>? gone = null;
        foreach (var (path, item) in items)
        {
            if (WaitForSingleObject(item.Handle, 0) != 0) continue;
            item.First ??= now;
            item.Last = now;
            if (!FindNextChangeNotification(item.Handle)) (gone ??= []).Add(path);
            // After the flag was set up again: what came before that moment is part of this notice.
            item.Noticed = DateTime.UtcNow;
        }
        gone?.ForEach(Drop); // the folder itself was removed
    }

    /// <summary>The folders that changed, came to rest and were not looked at lately.</summary>
    internal List<string> Due()
    {
        Notice();
        var due = new List<string>();
        TimeSpan now = clock();
        foreach (var (path, item) in items)
        {
            if (item.Last is not { } last || item.First is not { } first) continue;
            if (item.Checked is { } seen && now - seen < Rest) continue;
            if (now - last >= Settle || now - first >= Rest) due.Add(path);
        }
        return due;
    }

    /// <summary>
    /// These were looked at. A change that came during the look is still in Windows' flag and counts anew.
    /// Folders in <paramref name="again"/> could not be measured and come up once more after <see cref="Rest"/>.
    /// </summary>
    internal void Done(IEnumerable<string> paths, IReadOnlyCollection<string>? again = null)
    {
        foreach (string path in paths)
        {
            if (!items.TryGetValue(path, out Item? item)) continue;
            item.Checked = clock();
            if (again?.Contains(path, StringComparer.OrdinalIgnoreCase) != true) item.First = item.Last = null;
        }
    }

    /// <summary>
    /// The folder nobody has looked at yet, or else the one with the oldest figures from before its watching began or its
    /// last change. Null when all figures are up to date. A folder that could not be read comes up again after <see cref="Rest"/>.
    /// </summary>
    internal string? Behind(Func<string, DateTime?> looked, Func<string, bool> wanted)
    {
        string? found = null;
        DateTime oldest = DateTime.MaxValue;
        TimeSpan now = clock();
        foreach (var (path, item) in items)
        {
            if (!wanted(path) || (item.Tried is { } tried && now - tried < Rest)) continue;
            DateTime when = looked(path) ?? DateTime.MinValue;
            // A change that has not come to rest yet is for Due.
            if (when >= item.Since && (item.First != null || !(item.Noticed > when))) continue;
            if (found == null || when < oldest) (found, oldest) = (path, when);
        }
        return found;
    }

    /// <summary>Ends a look at a folder that was <see cref="Behind"/>.</summary>
    internal void Looked(string path, bool read)
    {
        if (!items.TryGetValue(path, out Item? item)) return;
        item.Unreadable = !read;
        item.Tried = read ? null : clock();
    }

    /// <summary>Has a folder looked at by <see cref="Due"/> although no change was seen: it lost something while nobody watched.</summary>
    internal void Mark(string path)
    {
        if (items.TryGetValue(path, out Item? item)) (item.First, item.Last, item.Checked) = (clock() - Rest, clock() - Rest, null);
    }

    /// <summary>Runs this on the current thread with the lowest priority for processor, disk and memory.</summary>
    internal static T Unhurried<T>(Func<T> work)
    {
        bool low = SetThreadPriority(GetCurrentThread(), 0x10000);
        try { return work(); }
        finally { if (low) SetThreadPriority(GetCurrentThread(), 0x20000); }
    }

    void Drop(string path)
    {
        if (items.Remove(path, out Item? item)) FindCloseChangeNotification(item.Handle);
    }

    public void Dispose()
    {
        foreach (string path in items.Keys.ToArray()) Drop(path);
    }

    const uint Names = 0x1, Sizes = 0x8, Writes = 0x10;
    static readonly IntPtr Invalid = -1;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr FindFirstChangeNotificationW(string path, [MarshalAs(UnmanagedType.Bool)] bool below, uint filter);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool FindNextChangeNotification(IntPtr handle);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool FindCloseChangeNotification(IntPtr handle);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetThreadPriority(IntPtr thread, int priority);
}
