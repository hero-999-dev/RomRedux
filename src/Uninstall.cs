using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;

namespace RomRedux;

/// <summary>
/// Removes this copy of RomRedux: its schedule and sign-in entries, its records, its shortcuts, what updates left behind
/// and at last the program. Only things known to be its own are touched. Other files in its folder stay, and so do
/// the user's compressed files, which every program goes on reading.
/// </summary>
internal static class Uninstall
{
    internal const string Argument = "--uninstall", ConfirmedArgument = "--confirmed";
    internal const string WindowsFile = "Uninstall RomRedux.cmd";

    /// <summary>The app was opened by the uninstall file.</summary>
    internal static bool Asked { get; private set; }
    /// <summary>The question was already answered in the window that asked for administrator rights.</summary>
    internal static bool Confirmed { get; private set; }

    internal static void Read(string[] args)
    {
        Asked = args.Contains(Argument);
        Confirmed = Asked && args.Contains(ConfirmedArgument);
    }

    internal static string Option => L.T("RomRedux’u kaldır");
    internal static string Question(string profile) => L.F("RomRedux tamamen kaldırılsın mı?\n\nProgram, ayarlar, listeler, işlem geçmişi, raporlar, otomatik tekrar, arka planda başlatma ve kısayollar silinir. Bu geri alınamaz. Kayıtların yeri:\n{0}\n\nKendi dosyalarına dokunulmaz. Sıkıştırılmış olanlar öyle kalır ve RomRedux olmadan da açılır. Eski hallerine dönsünler istersen önce “{1}” düğmesini kullan.", Path.GetDirectoryName(profile), L.T("Geri aç")) +
        (ShellMenu.Current() ? "\n\n" + L.T("Sağ tık menüsündeki satır da silinir.") : "") +
        (Winget.Here ? "\n\n" + Winget.Remove : "");
    internal static string Working => L.T("Kaldırılıyor");
    internal static string ByHand(Place at) => L.F("Program dosyaları silinemedi. Bunu elle sil:\n{0}", at.Bundle ?? at.Home);
    internal static string Refused => L.T("Yönetici onayı verilmedi. Hiçbir şey silinmedi.");
    internal static string Finished(List<string> left, Place at) => (left.Count > 0
        ? L.F("RomRedux kaldırıldı, ama şunlar silinemedi. Elle silebilirsin:\n\n{0}", string.Join("\n", left))
        : at.ByWinget ? L.T("Ayarlar, geçmiş, raporlar ve kısayollar silindi.")
        : L.T("RomRedux kaldırıldı. Bu pencereyi kapatınca program dosyaları da silinir.")) + (at.ByWinget ? "\n\n" + Winget.Remove : "");

    /// <summary>What belongs to one copy and where; the tests give folders and settings of their own.</summary>
    internal sealed record Place
    {
        public required string Exe { get; init; }
        public required string Profile { get; init; }
        public string Local { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "RomRedux");
        public string Temp { get; init; } = Path.GetTempPath();
        public string User { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public string[] Shortcuts { get; init; } = ShortcutFolders();
        /// <summary>Each gives null when nothing is left of it, otherwise why not.</summary>
        public Func<string?> Repeat { get; init; } = Schedule.Forget;
        public Func<string?> SignIn { get; init; } = Autostart.Forget;
        public Func<string?> Menu { get; init; } = ShellMenu.Forget;
        /// <summary>The line in Windows' list of apps; it names the folder it belongs to.</summary>
        public Func<string, string?> Listed { get; init; } = Installed.Forget;

        public string Home => Path.GetDirectoryName(Exe)!;
        public bool ByWinget => Winget.Owns(Home);
        /// <summary>The Mac app as a whole, or null elsewhere.</summary>
        public string? Bundle => OperatingSystem.IsMacOS() && Path.GetFullPath(Path.Combine(Home, "..", "..")) is var app &&
            app.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? app : null;
    }

    internal static Place Here(string profile) => new()
    {
        Exe = Winget.Here ? Winget.Exe! : Environment.ProcessPath!,
        // A memory that could not be read has no file.
        Profile = profile.Length > 0 ? profile : Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, Memory.DataFolder, "memory.json"),
    };

    static string Mark(string profile) => profile + ".leaving";

    /// <summary>True while this copy is being removed; the one beside the clock then ends by itself. A mark left by a removal that broke off counts no more.</summary>
    internal static bool Leaving(string profile)
    {
        try { return profile.Length > 0 && File.Exists(Mark(profile)) && DateTime.UtcNow - File.GetLastWriteTimeUtc(Mark(profile)) < TimeSpan.FromMinutes(2); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static void Stay(string profile)
    {
        if (profile.Length > 0) Erase(Mark(profile), []);
    }

    /// <summary>
    /// Asks the other running copies of this very program to end, and waits. None is killed: one of them may be
    /// writing a file. Null when they are gone, otherwise what to tell the user; nothing has been deleted then.
    /// </summary>
    internal static string? CloseOthers(Place at, int seconds = 20)
    {
#if MAC || LINUX
        if (Unix.Root) return L.T("Kaldırmak için RomRedux’u sudo olmadan aç. Hiçbir şey silinmedi.");
        try
        {
            // A cut-off run's only record of where the user's file is.
            if (new FileInfo(Unix.Journal.Log) is { Exists: true, Length: > 0 })
                return L.T("Yarım kalmış bir işlemin kurtarma kaydı var. RomRedux’u yeniden açıp kurtarma sonucuna bak. Hiçbir şey silinmedi.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
#endif
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(at.Profile)!);
            File.WriteAllText(Mark(at.Profile), "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // then only the windows can be asked
        var until = Stopwatch.StartNew();
        // A window that closes may leave a copy beside the clock, so one quiet moment is not enough.
        for (int quiet = 0; quiet < 3;)
        {
            quiet = AskOthers(at.Exe) ? 0 : quiet + 1;
            if (until.Elapsed.TotalSeconds > seconds)
            {
                Stay(at.Profile);
                return L.T("RomRedux başka bir pencerede ya da arka planda hâlâ çalışıyor. İşi bitince onu kapatıp yeniden dene. Hiçbir şey silinmedi.");
            }
            Thread.Sleep(300);
        }
        return null;
    }

    static bool AskOthers(string exe)
    {
        bool any = false;
        foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (p)
            {
                if (p.Id == Environment.ProcessId) continue;
                try
                {
                    if (!string.Equals(p.MainModule?.FileName, exe, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) continue;
                    any = true;
                    if (OperatingSystem.IsWindows()) p.CloseMainWindow();
                }
                catch (InvalidOperationException) { } // it has just ended
                // One with administrator rights does not say which copy it is.
                catch (System.ComponentModel.Win32Exception) { any = true; }
            }
        }
        return any;
    }

    /// <summary>Whether Windows asks for an administrator before this copy can go. Its schedule is removed here when that is allowed.</summary>
    internal static bool NeedsAdmin(Place at, bool elevated) =>
        OperatingSystem.IsWindows() && !elevated && (!at.ByWinget && !CanWrite(at.Home) || at.Repeat() != null);

    internal static bool CanWrite(string folder)
    {
        try
        {
            using var test = new FileStream(Path.Combine(folder, $".romredux~probe-{Guid.NewGuid():N}"), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Everything but the program itself, which is still running. Returns what could not be removed.</summary>
    internal static List<string> Remove(Place at)
    {
        var left = new List<string>();
        if (at.Repeat() is { } repeat) left.Add(L.T("Yeniden sıkıştır") + ": " + repeat);
        if (at.SignIn() is { } start) left.Add(Background.Option + ": " + start);
        if (at.Menu() is { } entry) left.Add(ShellMenu.Title + ": " + entry);
        if (at.Listed(at.Home) is { } listed) left.Add(L.T("Windows’un uygulama listesi") + ": " + listed);

        if (OperatingSystem.IsWindows())
        {
            foreach (string link in Links(at)) Erase(link, left);
            EraseBeside(at, left);
        }
        else
        {
            Erase(Path.Combine(at.User, ".net", "RomRedux"), left);
            if (OperatingSystem.IsMacOS())
            {
                const string id = "app.romredux.RomRedux";
                string library = Path.Combine(at.User, "Library");
                Quietly("defaults", "delete", id);
                Quietly("tccutil", "reset", "All", id);
                Erase(Path.Combine(library, "Preferences", id + ".plist"), left);
                Erase(Path.Combine(library, "Saved Application State", id + ".savedState"), left);
                Erase(Path.Combine(library, "Caches", id), left);
            }
            else
            {
                // The menu entry the package's instructions have the user copy.
                string menu = Path.Combine(Path.GetDirectoryName(at.Local)!, "applications", "romredux.desktop");
                try { if (File.Exists(menu) && File.ReadAllText(menu).Contains(at.Exe, StringComparison.Ordinal)) Erase(menu, left); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { left.Add(menu); }
            }
        }
        foreach (string file in Matching(at.Temp, @"^romredux-[0-9a-f]{32}-RomRedux-")) Erase(file, left);
        Erase(at.Local, left);
        return left;
    }

    /// <summary>What lies beside the program on Windows: its records, what updates left and the uninstall file.</summary>
    internal static void EraseBeside(Place at, List<string> left)
    {
        Erase(Path.Combine(at.Home, Memory.DataFolder), left);
        // The records of 0.2 and older, where they could not be moved.
        if (string.Equals(Path.GetDirectoryName(at.Profile), at.Home, StringComparison.OrdinalIgnoreCase))
        {
            foreach (string file in Matching(at.Home, "^memory\\.json")) Erase(file, left);
            Erase(Path.Combine(at.Home, "reports"), left);
        }
        foreach (string file in Matching(at.Home, @"^(\.romredux~update-|\.romredux[~-]probe-|RomRedux\.exe\.setup$|" + Regex.Escape(Path.GetFileName(at.Exe)) + @"\.([0-9a-f]{32}\.update-new|old)$)"))
            Erase(file, left);
        if (!at.ByWinget) Erase(Path.Combine(at.Home, WindowsFile), left);
    }

    /// <summary>The files of the program itself; empty when the package's own list cannot be read.</summary>
    internal static List<string> Program(Place at)
    {
        if (OperatingSystem.IsWindows())
        {
            var files = new List<string> { at.Exe };
            foreach (string part in new[] { "RomRedux.dll", "RomRedux.deps.json", "RomRedux.runtimeconfig.json", "RomRedux.pdb" })
                if (File.Exists(Path.Combine(at.Home, part))) files.Add(Path.Combine(at.Home, part));
            return files;
        }
        if (at.Bundle != null) return [at.Bundle];
        string list = Path.Combine(at.Home, "RomRedux.files.json");
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(list));
            var files = json.RootElement.GetProperty("Files").EnumerateObject().Select(f => Path.GetFullPath(Path.Combine(at.Home, f.Name))).ToList();
            if (files.Any(f => !f.StartsWith(at.Home + "/", StringComparison.Ordinal))) return [];
            files.Add(list);
            return files;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or
            KeyNotFoundException or InvalidOperationException) { return []; }
    }

    /// <summary>
    /// Leaves a small command of the system waiting for this process to end; it then deletes the program. A folder
    /// goes only when it is empty and carries RomRedux's name. False when the program has to be deleted by hand.
    /// <paramref name="unpacked"/>: also what Windows' copy unpacked into the temporary folder.
    /// </summary>
    internal static bool Finish(Place at, bool unpacked = true)
    {
        if (at.ByWinget) return true; // winget deletes what it brought
        List<string> files = Program(at);
        if (files.Count == 0 || !CanWrite(at.Bundle is { } app ? Path.GetDirectoryName(app)! : at.Home)) return false;
        try
        {
            using Process? waiting = Process.Start(OperatingSystem.IsWindows() ? WindowsCommand(at, files, unpacked) : UnixCommand(at, files));
            return waiting != null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { return false; }
    }

    // The paths travel in environment variables, so no character in them can become part of the command.
    static ProcessStartInfo WindowsCommand(Place at, List<string> files, bool withUnpacked)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
        };
        var steps = new List<string> { "for /l %n in (1,1,60) do if exist \"%RR_0%\" (del /f /q \"%RR_0%\" & if exist \"%RR_0%\" ping -n 2 127.0.0.1 >nul)" };
        void Step(string command, string path)
        {
            string name = "RR_" + info.Environment.Count;
            info.Environment[name] = path;
            steps.Add($"{command} \"%{name}%\"");
        }
        info.Environment["RR_0"] = files[0];
        foreach (string file in files.Skip(1)) Step("del /f /q", file);
        string unpacked = Path.Combine(at.Temp, ".net", Path.GetFileNameWithoutExtension(at.Exe));
        if (withUnpacked && Directory.Exists(unpacked))
        {
            Step("rd /s /q", unpacked);
            Step("rd", Path.GetDirectoryName(unpacked)!);
        }
        if (Named(at.Home))
        {
            Step("rd", at.Home);
            if (Path.GetDirectoryName(at.Home) is { } outer && Named(outer)) Step("rd", outer);
        }
        info.Arguments = "/d /v:off /s /c \"" + string.Join(" & ", steps) + "\"";
        return info;
    }

    static ProcessStartInfo UnixCommand(Place at, List<string> files)
    {
        const string script = "pid=$1; home=$2; shift 2; n=0; while kill -0 \"$pid\" 2>/dev/null && [ $n -lt 60 ]; do sleep 1; n=$((n+1)); done; " +
            "rm -rf -- \"$@\"; if [ -n \"$home\" ]; then rmdir -- \"$home\"; fi";
        var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = "/" };
        foreach (string part in new[] { "-c", script, "sh", Environment.ProcessId.ToString(), at.Bundle == null && Named(at.Home) ? at.Home : "" }.Concat(files))
            info.ArgumentList.Add(part);
        return info;
    }

    static bool Named(string folder) => Path.GetFileName(folder).StartsWith("RomRedux", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Puts the uninstall file beside the program when the package that brought it had none: 0.6.3 and older, or an update,
    /// which replaces only the program. A developer's build gets none.
    /// </summary>
    internal static void PutFile()
    {
        if (!OperatingSystem.IsWindows() || Winget.Here || Environment.ProcessPath is not { } exe) return;
        string home = Path.GetDirectoryName(exe)!, file = Path.Combine(home, WindowsFile);
        if (Path.GetFileName(exe) != "RomRedux.exe" || File.Exists(Path.Combine(home, "RomRedux.dll")) || File.Exists(file)) return;
        try
        {
            using Stream? text = typeof(Uninstall).Assembly.GetManifestResourceStream("uninstall.cmd");
            if (text == null) return;
            using var target = new FileStream(file, FileMode.CreateNew);
            text.CopyTo(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static List<string> Matching(string folder, string pattern)
    {
        try { return Directory.EnumerateFileSystemEntries(folder).Where(f => Regex.IsMatch(Path.GetFileName(f), pattern, RegexOptions.IgnoreCase)).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Deletes a file or a folder with all it holds; of a link only the link.</summary>
    internal static void Erase(string path, List<string> left)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                FileAttributes kind = File.GetAttributes(path);
                bool link = kind.HasFlag(FileAttributes.ReparsePoint) && new FileInfo(path).LinkTarget != null;
                if (kind.HasFlag(FileAttributes.Directory))
                {
                    if (!link && OperatingSystem.IsWindows())
                        foreach (string file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                            if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(file, FileAttributes.Normal);
                    Directory.Delete(path, recursive: !link);
                }
                else
                {
                    if (!link && kind.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
                return;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A virus scanner may hold a file for a moment.
                if (attempt == 5) { left.Add(path); return; }
                Thread.Sleep(200);
            }
        }
    }

    static string[] ShortcutFolders()
    {
        if (!OperatingSystem.IsWindows()) return [];
        static string Of(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        return new[]
        {
            Of(Environment.SpecialFolder.DesktopDirectory), Of(Environment.SpecialFolder.CommonDesktopDirectory),
            Of(Environment.SpecialFolder.StartMenu), Of(Environment.SpecialFolder.CommonStartMenu),
            Path.Combine(Of(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch"),
        }.Where(Directory.Exists).ToArray();
    }

    /// <summary>The shortcuts that open this copy or its uninstall file, whatever their names.</summary>
    internal static List<string> Links(Place at)
    {
        var found = new List<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string folder in at.Shortcuts)
            try
            {
                foreach (string link in Directory.EnumerateFiles(folder, "*.lnk", options))
                    if (Target(link) is { } target && (target.Equals(at.Exe, StringComparison.OrdinalIgnoreCase) ||
                        target.Equals(Path.Combine(at.Home, WindowsFile), StringComparison.OrdinalIgnoreCase))) found.Add(link);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return found;
    }

    internal static string? Target(string link)
    {
        try
        {
            var shell = (IShellLink)new ShellLink();
            ((IPersistFile)shell).Load(link, 0);
            var path = new StringBuilder(4096);
            shell.GetPath(path, path.Capacity, 0, 0);
            return path.Length > 0 ? path.ToString() : null;
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException or InvalidCastException) { return null; }
    }

    /// <summary>Makes the shortcut, or lets one that is there open another program and keeps the rest of it.</summary>
    internal static void Aim(string link, string target, string folder)
    {
        var shell = (IShellLink)new ShellLink();
        if (File.Exists(link)) ((IPersistFile)shell).Load(link, 2); // to be read and written
        var icon = new StringBuilder(4096);
        shell.GetIconLocation(icon, icon.Capacity, out int number);
        shell.SetPath(target);
        shell.SetWorkingDirectory(folder);
        if (icon.Length > 0 && Path.GetFileName(icon.ToString()).Equals(Path.GetFileName(target), StringComparison.OrdinalIgnoreCase))
            shell.SetIconLocation(target, number);
        ((IPersistFile)shell).Save(link, true);
    }

    // The system's own interface: the script one (WScript.Shell) fails on letters outside the computer's code page.
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    internal class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint data, uint flags);
        // Unused, but they hold their places in the table.
        void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int number);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int number);
        void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    static void Quietly(string file, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            using Process? p = Process.Start(info);
            p?.WaitForExit(5000);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { }
    }
}
