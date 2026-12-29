using Microsoft.Win32;

namespace RomRedux;

/// <summary>
/// The line that RomRedux-Setup.exe (setup/RomRedux.nsi) writes into Windows' list of installed apps, for this user alone.
/// The app updates and removes itself, so it also keeps this line right and takes it away. A copy from the ZIP has none.
/// </summary>
internal static class Installed
{
    /// <summary>The tests give a key of their own.</summary>
    internal static string Key { get; set; } = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\RomRedux";

    /// <summary>Whether the setup put the program into this folder.</summary>
    internal static bool Owns(string folder)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return false;
            using RegistryKey? entry = Registry.CurrentUser.OpenSubKey(Key);
            return Same(entry?.GetValue("InstallLocation") as string, folder);
        }
        catch (Exception e) when (Refused(e)) { return false; }
    }

    /// <summary>Whether an installed copy is there, in whatever folder.</summary>
    internal static bool Somewhere()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return false;
            using RegistryKey? entry = Registry.CurrentUser.OpenSubKey(Key);
            return entry?.GetValue("InstallLocation") is string { Length: > 0 } folder && File.Exists(Path.Combine(folder, "RomRedux.exe"));
        }
        catch (Exception e) when (Refused(e)) { return true; }
    }

    /// <summary>The same line the setup writes, for a copy that moves in by itself. Throws when Windows refuses.</summary>
    internal static void Write(string folder, string version, long bytes)
    {
        if (!OperatingSystem.IsWindows()) return;
        string exe = Path.Combine(folder, "RomRedux.exe");
        using RegistryKey entry = Registry.CurrentUser.CreateSubKey(Key);
        entry.SetValue("DisplayName", "RomRedux");
        entry.SetValue("DisplayVersion", version);
        entry.SetValue("Publisher", "hero-999-dev");
        entry.SetValue("DisplayIcon", exe);
        entry.SetValue("InstallLocation", folder);
        entry.SetValue("URLInfoAbout", "https://github.com/hero-999-dev/RomRedux");
        entry.SetValue("UninstallString", $"\"{exe}\" {Uninstall.Argument}");
        entry.SetValue("EstimatedSize", (int)(bytes / 1024), RegistryValueKind.DWord);
        entry.SetValue("NoModify", 1, RegistryValueKind.DWord);
        entry.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    /// <summary>After an update inside the app the list shows the new version.</summary>
    internal static void Refresh(string folder, string version)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || !Owns(folder)) return;
            using RegistryKey? entry = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (entry != null && entry.GetValue("DisplayVersion") as string != version) entry.SetValue("DisplayVersion", version);
        }
        catch (Exception e) when (Refused(e)) { }
    }

    /// <summary>Removes the line if it belongs to this folder; another copy's stays. Null when nothing of it is left.</summary>
    internal static string? Forget(string folder)
    {
        try
        {
            if (OperatingSystem.IsWindows() && Owns(folder)) Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
            return null;
        }
        catch (Exception e) when (Refused(e)) { return e.Message; }
    }

    static bool Same(string? a, string b) => !string.IsNullOrEmpty(a) &&
        Path.TrimEndingDirectorySeparator(a).Equals(Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    static bool Refused(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}
