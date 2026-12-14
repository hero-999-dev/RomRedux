#if MAC || LINUX
namespace RomRedux;

/// <summary>The mount points the system has right now, read again at most every half minute.</summary>
static class Mounts
{
    static readonly object Gate = new();
    static string[] points = [];
    static DateTime read;

    static string[] Points()
    {
        lock (Gate)
        {
            if (DateTime.UtcNow - read < TimeSpan.FromSeconds(30)) return points;
            var list = new List<string>();
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try { list.Add(drive.RootDirectory.FullName.TrimEnd('/') is { Length: > 0 } p ? p : "/"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            if (!list.Contains("/")) list.Add("/");
            points = list.OrderByDescending(p => p.Length).ToArray();
            read = DateTime.UtcNow;
            return points;
        }
    }

    /// <summary>The longest mount point the path lies under: the disk it is on.</summary>
    public static string Of(string path, StringComparison comparison)
    {
        foreach (string p in Points())
        {
            if (p == "/" || path.Equals(p, comparison) || (path.StartsWith(p, comparison) && path.Length > p.Length && path[p.Length] == '/'))
                return p;
        }
        return "/";
    }
}
#endif
