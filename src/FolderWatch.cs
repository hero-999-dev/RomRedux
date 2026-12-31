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
    internal static string Hint => L.F("Sıkıştırdığın bir klasör değişip kazancını kaybedince, örneğin bir oyun güncellenince, haber verir. Kendiliğinden sıkıştırmaz, harici diskleri izlemez. “{0}” ayarını da açar.", Background.Option);

    internal static string Ended => L.F("“{0}” ayarı da kapandı. RomRedux klasörleri yalnızca arka planda çalışırken izleyebilir.", Option);

    sealed class Item(string key, IntPtr handle)
    {
        internal readonly string Key = key;
        internal readonly IntPtr Handle = handle;
        internal TimeSpan? First, Last, Checked;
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

    /// <summary>
    /// Watches exactly these folders, each with the key of its last compression. A folder with a new key was just worked on
    /// by RomRedux itself, so what was noticed about it until now no longer counts.
    /// </summary>
    internal void Use(IEnumerable<KeyValuePair<string, string>> folders)
    {
        var wanted = new Dictionary<string, string>(folders, StringComparer.OrdinalIgnoreCase);
        foreach (string path in items.Keys.Where(p => !wanted.TryGetValue(p, out string? key) || key != items[p].Key).ToArray()) Drop(path);
        foreach (var (path, key) in wanted)
        {
            if (items.ContainsKey(path) || !Watchable(path)) continue;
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

    /// <summary>The folders that changed, came to rest and were not looked at lately.</summary>
    internal List<string> Due()
    {
        var due = new List<string>();
        if (items.Count == 0) return due;
        TimeSpan now = clock();
        List<string>? gone = null;
        foreach (var (path, item) in items)
        {
            if (WaitForSingleObject(item.Handle, 0) == 0)
            {
                item.First ??= now;
                item.Last = now;
                if (!FindNextChangeNotification(item.Handle)) { (gone ??= []).Add(path); continue; }
            }
            if (item.Last is not { } last || item.First is not { } first) continue;
            if (item.Checked is { } seen && now - seen < Rest) continue;
            if (now - last >= Settle || now - first >= Rest) due.Add(path);
        }
        gone?.ForEach(Drop); // the folder itself was removed
        return due;
    }

    /// <summary>These were looked at. A change that came during the look is still in Windows' flag and counts anew.</summary>
    internal void Done(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            if (items.TryGetValue(path, out Item? item)) (item.First, item.Last, item.Checked) = (null, null, clock());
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
}
