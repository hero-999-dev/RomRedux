#if MAC || LINUX
using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>
/// Started with sudo, RomRedux keeps the list and the history of the user who ran sudo instead of root's own, so the
/// normal copy sees what the administrator copy did. Every file and folder it writes there goes back to that user.
/// </summary>
static class SudoUser
{
    [DllImport("libc", SetLastError = true)] static extern IntPtr getpwuid(uint uid);

    public static void Share()
    {
        if (!Unix.Root) return;
        string? name = Environment.GetEnvironmentVariable("SUDO_USER");
        if (!uint.TryParse(Environment.GetEnvironmentVariable("SUDO_UID"), out uint uid) || uid == 0) return;
        if (!uint.TryParse(Environment.GetEnvironmentVariable("SUDO_GID"), out uint gid)) return;
        string? home = Home(uid, name);
        if (home == null || !Directory.Exists(home)) return;
        string folder = OperatingSystem.IsMacOS()
            ? Path.Combine(home, "Library", "Application Support", "RomRedux")
            : Path.Combine(home, ".local", "share", "RomRedux");
        try
        {
            // Each level made here belongs to the user, as if they had made it themselves.
            string at = home;
            foreach (string part in Path.GetRelativePath(home, folder).Split('/'))
            {
                at = Path.Combine(at, part);
                if (Directory.Exists(at)) continue;
                Directory.CreateDirectory(at);
                Unix.Own(at, uid, gid);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        Memory.SharedFolder = folder;
        Memory.HandBack = path => Unix.Own(path, uid, gid);
    }

    // The home folder from the user database, not from HOME: sudo on Linux sets HOME to root's.
    static string? Home(uint uid, string? name)
    {
        IntPtr pw = getpwuid(uid);
        if (pw == IntPtr.Zero) return null;
        // struct passwd: name, password, uid, gid; macOS has a change time and a class before gecos and dir.
        if (name != null && Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(pw, 0)) != name) return null;
        return Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(pw, OperatingSystem.IsMacOS() ? 48 : 32));
    }
}
#endif
