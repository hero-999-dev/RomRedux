using RomRedux;

// Removes made-up copies inside the given folder only. The schedule and the sign-in entry are stand-ins, and the
// program has a name of its own, so a RomRedux that is really open is neither asked to close nor waited for.
static class UninstallChecks
{
    static int checks;

    static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException("Uninstall check failed: " + description);
        checks++;
    }

    static string Put(string folder, string name, string text = "x")
    {
        string file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    static bool Gone(string path, int seconds = 30)
    {
        for (int i = 0; i < seconds * 10 && Path.Exists(path); i++) Thread.Sleep(100);
        return !Path.Exists(path);
    }

    static void Link(string file, string target)
    {
        var link = (Uninstall.IShellLink)new Uninstall.ShellLink();
        link.SetPath(target);
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(file, true);
    }

    static void Copy(string root, bool withOwnFile)
    {
        // Characters that the system's own command could read as something else. The name between the percent signs is
        // one that only the last command knows: Windows would expand any other in the shortcuts made below.
        string area = Path.Combine(root, OperatingSystem.IsWindows() ? "a & b (%RR_0%) ^ş!" : "a & b $(x) 'ş' \"q\"");
        string outer = Path.Combine(area, "RomRedux-1"), home = Path.Combine(outer, "RomRedux");
        string name = "RomRedux-test-" + Guid.NewGuid().ToString("N") + (OperatingSystem.IsWindows() ? ".exe" : "");
        string exe = Put(home, name, "program");
        string temp = Path.Combine(area, "temp"), user = Path.Combine(area, "user"), links = Path.Combine(area, "links");
        foreach (string folder in new[] { temp, user, links }) Directory.CreateDirectory(folder);
        string local = Path.Combine(user, "share", "RomRedux");
        string profile = Put(OperatingSystem.IsWindows() ? Path.Combine(home, Memory.DataFolder, "PC") : local, "memory.json", "{}");
        string report = Put(Path.GetDirectoryName(profile)!, "reports/1.txt");
        File.SetAttributes(report, FileAttributes.ReadOnly);
        Put(local, "sizes.json");
        Put(local, "review.json");
        Put(local, "watching.json");
        Put(local, "offers.json");
        string hash = new('a', 32);
        string download = Put(temp, $"romredux-{hash}-RomRedux-Windows.zip"), other = Put(temp, "romredux-notes.txt");
        string outside = Put(area, "outside/keep.txt");
        string? own = withOwnFile ? Put(home, "my notes.txt") : null;
        if (OperatingSystem.IsWindows())
        {
            Put(home, ".romredux~update-" + hash + ".exe");
            Put(home, name + ".old");
            Put(home, name + "." + hash + ".update-new");
            Put(home, Uninstall.WindowsFile);
            Put(temp, Path.Combine(".net", Path.GetFileNameWithoutExtension(name), "id", "lib.dll"));
            Link(Path.Combine(links, "ours.lnk"), exe);
            Link(Path.Combine(links, "remove.lnk"), Path.Combine(home, Uninstall.WindowsFile));
            Link(Path.Combine(links, "other.lnk"), outside);
        }
        else
        {
            Put(home, "lib.so");
            Put(home, "RomRedux.files.json", $"{{\"Files\":{{\"{name}\":\"\",\"lib.so\":\"\"}}}}");
            Put(user, ".net/RomRedux/id/lib.so");
            Put(user, "share/applications/romredux.desktop", "Exec=" + exe);
            // Of a link only the link goes.
            File.CreateSymbolicLink(Path.Combine(local, "link"), Path.GetDirectoryName(outside)!);
        }

        int asked = 0;
        var place = new Uninstall.Place
        {
            Exe = exe, Profile = profile, Local = local, Temp = temp, User = user, Shortcuts = [links],
            Repeat = () => { asked++; return withOwnFile ? "refused" : null; },
            SignIn = () => { asked++; return null; },
            Menu = () => { asked++; return null; },
        };
        Check(!Uninstall.Leaving(profile), "not leaving yet");
        Check(Uninstall.CloseOthers(place, 5) == null && Uninstall.Leaving(profile), "no other copy, and the mark is there");
        Uninstall.Stay(profile);
        Check(!Uninstall.Leaving(profile), "changed its mind");
        Check(Path.Exists(exe) && Path.Exists(report), "nothing deleted by the question");
        Uninstall.CloseOthers(place, 5);

        var left = Uninstall.Remove(place);
        Check(asked == 3 && left.Count == (withOwnFile ? 1 : 0) && left.All(l => l.EndsWith("refused")), "what stayed is told: " + string.Join(" | ", left));
        Check(!Path.Exists(Path.GetDirectoryName(profile)!) && !Path.Exists(local) && !Path.Exists(download), "records and downloads gone");
        Check(File.Exists(other) && File.Exists(outside), "other files stay");
        Check(File.Exists(exe), "the running program stays until it ends");
        if (OperatingSystem.IsWindows())
        {
            Check(Directory.EnumerateFiles(links).Select(Path.GetFileName).SequenceEqual(["other.lnk"]), "only its own shortcuts");
            Check(Directory.EnumerateFileSystemEntries(home).Count() == (withOwnFile ? 2 : 1), "nothing beside the program");
        }
        else Check(!Path.Exists(Path.Combine(user, ".net", "RomRedux")) && !Directory.EnumerateFiles(Path.Combine(user, "share", "applications")).Any(), "unpacked files and menu entry gone");

        if (OperatingSystem.IsWindows())
        {
            // The program is still open when the command starts, as in life.
            using var open = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
            Check(Uninstall.Finish(place), "the last command starts");
            Thread.Sleep(2500);
            Check(File.Exists(exe), "an open program is waited for");
        }
        else
        {
            // It waits for this very process, so only what it would delete is looked at here.
            Check(Uninstall.Program(place).Select(Path.GetFileName).Order(StringComparer.Ordinal)
                .SequenceEqual(new[] { name, "RomRedux.files.json", "lib.so" }.Order(StringComparer.Ordinal)), "the package's own files");
            Put(home, "RomRedux.files.json", "{\"Files\":{\"../outside/keep.txt\":\"\"}}");
            Check(Uninstall.Program(place).Count == 0, "a list that points outside is refused");
            return;
        }
        Check(Gone(exe), "the program is deleted");
        if (withOwnFile) Check(!Gone(home, 3) && File.Exists(own) && Directory.EnumerateFileSystemEntries(home).Count() == 1, "the user's file keeps the folder");
        else Check(Gone(outer), "no folder left");
        Check(Gone(Path.Combine(temp, ".net")), "unpacked files gone");
        Check(File.Exists(other) && File.Exists(outside) && Directory.Exists(area), "nothing else deleted");
    }

    // winget deletes the program it brought: only the records and shortcuts go.
    static void ByWinget(string root)
    {
        string package = Path.Combine(root, "Microsoft", "WinGet", "Packages", Winget.Id + "_test");
        string home = Path.Combine(package, "RomRedux"), links = Path.Combine(root, "links"), local = Path.Combine(root, "user", "RomRedux");
        string exe = Put(home, "RomRedux-winget-test.exe"), remover = Put(home, Uninstall.WindowsFile), profile = Put(local, "memory.json", "{}");
        Directory.CreateDirectory(links);
        Link(Path.Combine(links, "a.lnk"), exe);
        var place = new Uninstall.Place { Exe = exe, Profile = profile, Local = local, Temp = Path.Combine(root, "temp"), User = root, Shortcuts = [links], Repeat = () => null, SignIn = () => null, Menu = () => null };
        Check(place.ByWinget && Winget.Owns(package) && !Winget.Owns(root) && !Winget.Owns(Path.Combine(root, "WinGet", "Packages", "Other.RomRedux_x")) && !Winget.Here, "a winget copy is known by its folder");
        Check(!Uninstall.NeedsAdmin(place, false), "winget's folder needs no rights here");
        var left = Uninstall.Remove(place);
        Check(left.Count == 0 && !Path.Exists(local) && !Directory.EnumerateFiles(links).Any(), "records and shortcuts gone");
        Check(Uninstall.Finish(place) && Uninstall.Finished(left, place).Contains("winget uninstall --id " + Winget.Id), "the command is told");
        Thread.Sleep(1500);
        Check(File.Exists(exe) && File.Exists(remover), "the program is left to winget");
    }

    // The line of the setup in Windows' list of apps, under a key of its own.
    static void Listed(string root)
    {
        if (!OperatingSystem.IsWindows()) return;
        string before = Installed.Key, home = Path.Combine(root, "listed", "RomRedux"), test = @"Software\RomRedux-test-" + Guid.NewGuid().ToString("N");
        Installed.Key = test;
        try
        {
            Check(!Installed.Owns(home) && Installed.Forget(home) == null, "a copy from the ZIP has no line");
            Installed.Refresh(home, "9.9.9");
            using (var none = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(test)) Check(none == null, "and gets none");
            using (var entry = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(test))
            {
                entry.SetValue("InstallLocation", home + "\\");
                entry.SetValue("DisplayVersion", "0.0.1");
                Installed.Refresh(root, "9.9.9");
                Check(entry.GetValue("DisplayVersion") as string == "0.0.1", "another folder's copy leaves it alone");
                Installed.Refresh(home, "9.9.9");
                Check(entry.GetValue("DisplayVersion") as string == "9.9.9", "an update is shown in the list");
            }
            Check(Installed.Forget(root) == null && Installed.Owns(home), "another copy's removal keeps the line");
            Check(Installed.Forget(home) == null && !Installed.Owns(home), "its own removal takes it away");
        }
        finally
        {
            Installed.Key = before;
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(test, false);
        }
    }

    static void Games(string root)
    {
        string shop = Path.Combine(root, "shop"), fast = Path.Combine(shop, "Fast game", "bin"), safe = Path.Combine(shop, "Kept game");
        Put(fast, "DStorage.dll");
        Put(fast, "dstoragecore.dll");
        Put(safe, "dstorage.dll");
        Put(Path.Combine(shop, "Plain game"), "dstorage.dll.txt");
        Directory.CreateDirectory(Path.Combine(shop, "Odd game", "dstorage.dll"));
        var engine = new Engine([safe]);
        var found = DirectStorage.Find(engine, [shop, Path.Combine(root, "missing"), Path.Combine(fast, "DStorage.dll")], default);
        Check(found.SequenceEqual(OperatingSystem.IsWindows() ? [fast] : []), "games with DirectStorage: " + string.Join(" | ", found));
        Check(DirectStorage.Find(engine, [Path.Combine(shop, "Plain game")], default).Count == 0, "other games are not named");
        Check(!DirectStorage.Question([fast]).Contains("{") && DirectStorage.Question(Enumerable.Range(1, 12).Select(i => "game" + i).ToList()) is var many && many.Contains("game8") && !many.Contains("game9") && many.Contains("4"), "question lists eight");
        if (!OperatingSystem.IsWindows()) return;
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try { DirectStorage.Find(engine, [shop], stop.Token); throw new InvalidOperationException("Uninstall check failed: the look can be stopped"); }
        catch (OperationCanceledException) { checks++; }
    }

    static void Temporary()
    {
        const long GB = 1L << 30;
        string Told(Func<CancellationToken, WindowsCleanup.Answer?> source)
        {
            using var done = new ManualResetEventSlim();
            // The last question may still be closing.
            Check(SpinWait.SpinUntil(() => { TempFiles.Read(done.Set, default, source); return done.Wait(50); }, 10000), "Windows' answer is told");
            return TempFiles.Text;
        }
        // The Settings page of Windows wrote these bytes as 5.72 GB and 19.1 MB.
        string Digits(long bytes) => new(Fmt.WindowsBytes(bytes).Where(char.IsDigit).ToArray());
        Check(Digits(6148037007) == "572" && Digits(20132659) == "191" && Digits(328_000_000) == "312" && Digits(0) == "0", "sizes are cut as Windows cuts them");
        string all = Told(_ => new(6 * GB, 5 * GB, false));
        Check(all.Contains(Fmt.WindowsBytes(6 * GB)) && all.Contains(Fmt.WindowsBytes(5 * GB)) && !all.Contains('≥'), "the total and the Downloads part are told: " + all);
        string part = Told(_ => new(2 * GB, 0, true));
        Check(part.Contains("≥ " + Fmt.WindowsBytes(2 * GB)) && !part.Contains(Fmt.WindowsBytes(0)), "an incomplete answer is marked: " + part);
        string none = Told(_ => throw new InvalidOperationException("no answer"));
        Check(none.Length > 0 && none != part && !none.Contains("GB"), "a failure is told: " + none);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        try { WindowsCleanup.Read(stop.Token); throw new InvalidOperationException("Uninstall check failed: the question can be stopped"); }
        catch (OperationCanceledException) { checks++; }
        TempFiles.Read(() => throw new InvalidOperationException("told after the end"), stop.Token, _ => new(GB, 0, false));
        Thread.Sleep(300);
        Check(TempFiles.Text == none, "a stopped question changes nothing");
    }

    internal static void Run(string root)
    {
        if (!Path.IsPathFullyQualified(root) || Path.Exists(root)) throw new IOException("Supply a new test folder.");
        root = Path.GetFullPath(root);
        Games(Path.Combine(root, "games"));
        if (OperatingSystem.IsWindows()) Temporary();
        Listed(root);
        if (OperatingSystem.IsWindows()) ByWinget(Path.Combine(root, "winget"));
        string stale = Put(Path.Combine(root, "stale"), "memory.json.leaving");
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddMinutes(-3));
        Check(!Uninstall.Leaving(Path.Combine(root, "stale", "memory.json")), "a mark left behind counts no more");
        Uninstall.Read([Uninstall.ConfirmedArgument]);
        Check(!Uninstall.Asked && !Uninstall.Confirmed, "no removal without its own argument");
        // On a Mac the system's settings of the real app would be reset too.
        if (!OperatingSystem.IsMacOS())
        {
            Copy(Path.Combine(root, "whole"), withOwnFile: false);
            Copy(Path.Combine(root, "shared"), withOwnFile: true);
        }
        var sections = Guide.Sections(Path.Combine(root, "memory.json"));
        Check(sections.Count == (OperatingSystem.IsWindows() ? 19 : 17) && sections.All(s => s.Title.Length > 0 && s.Text.Length > 80 && !s.Text.Contains("{0}")), "guide sections filled");
        Directory.Delete(root, true);
        Console.WriteLine($"Uninstall passed. {checks} checks, only made-up copies.");
    }
}
