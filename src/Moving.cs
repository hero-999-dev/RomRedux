using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RomRedux;

/// <summary>
/// Turns a copy from the ZIP into the installed one that RomRedux-Setup.exe makes: same folder, Start menu and line in
/// Windows' list of apps, with the lists, history and reports of this copy. The old program goes only after the new one
/// has opened its window; until then every step can be taken back.
/// </summary>
internal static class Moving
{
    internal const string Argument = "--move-in", DesktopArgument = "--desktop";

    internal static string Option => L.T("Bilgisayara kur");
    internal static string Question(string home) => L.F("RomRedux artık bilgisayara kurulabiliyor. Bu kopya kurulu sürüme geçsin mi?\n\nProgram, ayarlar, listeler ve geçmiş şu klasöre taşınır:\n{0}\n\nRomRedux Başlat menüsüne ve Windows’un yüklü uygulamalar listesine eklenir. Buradaki eski kopya silinir, kendi dosyaların kalır.", home);
    internal static string Later => L.F("Bunu sonra “{0}” sekmesindeki “{1}” düğmesiyle de yapabilirsin.", L.T("Ayarlar"), Option);
    internal static string DesktopQuestion => L.T("Masaüstüne RomRedux kısayolu konsun mu?");
    internal static string Working => L.T("Kuruluyor");
    internal static string Done => L.T("RomRedux bilgisayara kuruldu. Artık Başlat menüsünden açabilirsin.");
    internal static string Failed(string why) => L.F("RomRedux kurulamadı. Bu kopya eskisi gibi çalışıyor.\n\n{0}", why);
    internal static string Refused => L.T("Otomatik tekrarı taşımak için yönetici onayı gerekiyor, onay verilmedi.");
    internal static string Left(List<string> left) => L.F("RomRedux bilgisayara kuruldu, ama eski klasörde şunlar silinemedi. Elle silebilirsin:\n\n{0}", string.Join("\n", left));

    /// <summary>The window was opened again with administrator rights to go on; the questions were answered before.</summary>
    internal static bool Asked { get; private set; }
    internal static bool AskedDesktop { get; private set; }

    internal static void Read(string[] args)
    {
        Asked = args.Contains(Argument) && !Uninstall.Asked;
        AskedDesktop = Asked && args.Contains(DesktopArgument);
    }

    /// <summary>Where things are; the tests give folders, keys and a schedule of their own.</summary>
    internal sealed record Plan
    {
        public required Uninstall.Place From { get; init; }
        public string Home { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "RomRedux");
        public string StartMenu { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        public string Desktop { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        public RegistryKey User { get; init; } = Registry.CurrentUser;
        /// <summary>Lets the automatic repeat start the second program instead of the first. Null when it worked or there is none.</summary>
        public Func<string, string, string?> Repeat { get; init; } = Schedule.Move;

        /// <summary>The records go by copying, as they must to another drive.</summary>
        public bool ByCopy { get; init; }

        public string Exe => Path.Combine(Home, "RomRedux.exe");
        public string OldData => Path.Combine(From.Home, Memory.DataFolder);
        public string Data => Path.Combine(Home, Memory.DataFolder);
        public string Profile => Path.Combine(Home, Path.GetRelativePath(From.Home, From.Profile));
        public string StartLink => Path.Combine(StartMenu, "RomRedux.lnk");
        public string DesktopLink => Path.Combine(Desktop, "RomRedux.lnk");
    }

    /// <summary>
    /// A copy from the ZIP on an inner drive, with its records beside it, where nothing is installed yet. One on a stick is
    /// carried on purpose, winget looks after its own, and a developer's build has its libraries beside it.
    /// </summary>
    internal static bool Possible(Plan plan)
    {
        try
        {
            string home = plan.From.Home;
            return !plan.From.ByWinget && Path.GetFileName(plan.From.Exe).Equals("RomRedux.exe", StringComparison.OrdinalIgnoreCase)
                && !File.Exists(Path.Combine(home, "RomRedux.dll"))
                && plan.From.Profile.StartsWith(plan.OldData + "\\", StringComparison.OrdinalIgnoreCase)
                && new DriveInfo(home) is { DriveType: DriveType.Fixed } drive && !Native.IsExternal(drive)
                && !Installed.Somewhere()
                && !home.Equals(plan.Home, StringComparison.OrdinalIgnoreCase)
                && (!Path.Exists(plan.Home) || !Directory.EnumerateFileSystemEntries(plan.Home).Any())
                && Uninstall.CanWrite(home) && SameUser();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>Whether to ask about the Desktop: not when a shortcut there comes along anyway or another copy has its place.</summary>
    internal static bool AsksDesktop(Plan plan) => !File.Exists(plan.DesktopLink) &&
        !Uninstall.Links(plan.From with { Shortcuts = [plan.Desktop] }).Any();

    /// <summary>
    /// Null when the new copy has opened. Otherwise why not; this copy is then as it was. <paramref name="open"/> starts the
    /// new program and throws when its window does not come.
    /// </summary>
    internal static string? Run(Plan plan, string version, bool desktop, Action<string, string> open)
    {
        var undo = new Stack<Action>();
        try
        {
            string old = plan.From.Exe;
            if (Path.Exists(plan.Home) && Directory.EnumerateFileSystemEntries(plan.Home).Any()) return L.F("Bu klasör boş değil: {0}", plan.Home);
            List<string> proven = Memory.Load(plan.From.Profile).ProvenReports();

            undo.Push(() => Uninstall.Erase(plan.Home, []));
            Directory.CreateDirectory(plan.Home);
            Copy(old, plan.Exe);
            using (Stream? text = typeof(Moving).Assembly.GetManifestResourceStream("uninstall.cmd"))
                if (text != null)
                {
                    using var file = new FileStream(Path.Combine(plan.Home, Uninstall.WindowsFile), FileMode.CreateNew);
                    text.CopyTo(file);
                }

            undo.Push(() => Installed.Forget(plan.Home));
            Installed.Write(plan.Home, version, new FileInfo(plan.Exe).Length);

            // Renamed where it can be: the reports then stay the very files the history knows.
            if (!plan.ByCopy && string.Equals(Path.GetPathRoot(plan.OldData), Path.GetPathRoot(plan.Data), StringComparison.OrdinalIgnoreCase))
            {
                Again(() => Directory.Move(plan.OldData, plan.Data));
                undo.Push(() => Again(() => Directory.Move(plan.Data, plan.OldData)));
            }
            else
            {
                foreach (string folder in Directory.EnumerateDirectories(plan.OldData, "*", Everything))
                    Directory.CreateDirectory(Path.Combine(plan.Data, Path.GetRelativePath(plan.OldData, folder)));
                foreach (string file in Directory.EnumerateFiles(plan.OldData, "*", Everything))
                {
                    string copy = Path.Combine(plan.Data, Path.GetRelativePath(plan.OldData, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                    Copy(file, copy);
                }
                if (!Memory.Load(plan.Profile).ProveReports(proven)) throw new IOException(L.T("Kayıtlar taşınamadı."));
            }
            Uninstall.Stay(plan.Profile); // the mark that asked the other copies to end came along

            undo.Push(() => plan.Repeat(plan.Exe, old));
            if (plan.Repeat(old, plan.Exe) is { } repeat) throw new IOException(repeat);
            undo.Push(() => Point(plan.User, plan.Exe, old));
            Point(plan.User, old, plan.Exe);

            foreach (string link in Uninstall.Links(plan.From))
            {
                string target = Uninstall.Target(link)!, moved = Path.Combine(plan.Home, Path.GetFileName(target));
                try { Uninstall.Aim(link, moved, plan.Home); }
                // One for every user of the computer needs an administrator; it is told about by Windows when it is used.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException) { continue; }
                undo.Push(() => Uninstall.Aim(link, target, plan.From.Home));
            }
            foreach (string link in desktop ? new[] { plan.StartLink, plan.DesktopLink } : [plan.StartLink])
            {
                if (File.Exists(link) && Uninstall.Target(link) is { } other && File.Exists(other)) continue; // another copy's, or just aimed
                undo.Push(() => Uninstall.Erase(link, []));
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                Uninstall.Aim(link, plan.Exe, plan.Home);
            }
            open(plan.Home, plan.Exe);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or
            COMException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            string why = e.Message;
            while (undo.TryPop(out Action? step))
                try { step(); }
                catch (Exception again) when (again is IOException or UnauthorizedAccessException or COMException or System.Security.SecurityException)
                {
                    // The records did not come back: the folder that holds them must not be deleted by the last step.
                    if (Directory.Exists(plan.Data) && !Directory.Exists(plan.OldData)) return why + "\n" + again.Message + "\n" + plan.Data;
                    why += "\n" + again.Message;
                }
            return why;
        }
    }

    /// <summary>After the new window opened: what is left here of the old copy. Returns what could not be deleted.</summary>
    internal static List<string> Leave(Plan plan)
    {
        var left = new List<string>();
        Uninstall.EraseBeside(plan.From, left);
        // What the program unpacked into the temporary folder is now in use by the new copy.
        if (!Uninstall.Finish(plan.From, unpacked: false)) left.Add(plan.From.Exe);
        return left;
    }

    static readonly EnumerationOptions Everything = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    static void Copy(string from, string to)
    {
        File.Copy(from, to);
        if (UpdateReceipt.Digest(from) != UpdateReceipt.Digest(to)) throw new IOException(L.T("doğrulanamadı"));
    }

    // A virus scanner or the search index may hold a file for a moment.
    static void Again(Action work)
    {
        for (int attempt = 0; ; attempt++)
            try { work(); return; }
            catch (Exception e) when (attempt < 5 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(100 << attempt); }
    }

    static void Point(RegistryKey user, string from, string to)
    {
        if (ShellMenu.InRegistry(user, from)) ShellMenu.SetRegistry(user, to, on: true);
        if (Autostart.InRegistry(user, from)) Autostart.SetRegistry(user, to, on: true);
        else Autostart.ForgetRegistry(user, from); // turned off in Windows' own list
    }

    // An administrator's password may open the window for another account, whose Start menu this is not.
    internal static bool SameUser()
    {
        if (!WTSQuerySessionInformationW(0, -1, 5, out nint name, out _)) return true;
        try { return Marshal.PtrToStringUni(name) is not { Length: > 0 } user || user.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase); }
        finally { WTSFreeMemory(name); }
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool WTSQuerySessionInformationW(nint server, int session, int what, out nint buffer, out int bytes);
    [DllImport("wtsapi32.dll")]
    static extern void WTSFreeMemory(nint memory);
}
