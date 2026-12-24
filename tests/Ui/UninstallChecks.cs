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
        };
        Check(!Uninstall.Leaving(profile), "not leaving yet");
        Check(Uninstall.CloseOthers(place, 5) == null && Uninstall.Leaving(profile), "no other copy, and the mark is there");
        Uninstall.Stay(profile);
        Check(!Uninstall.Leaving(profile), "changed its mind");
        Check(Path.Exists(exe) && Path.Exists(report), "nothing deleted by the question");
        Uninstall.CloseOthers(place, 5);

        var left = Uninstall.Remove(place);
        Check(asked == 2 && left.Count == (withOwnFile ? 1 : 0) && left.All(l => l.EndsWith("refused")), "what stayed is told: " + string.Join(" | ", left));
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

    internal static void Run(string root)
    {
        if (!Path.IsPathFullyQualified(root) || Path.Exists(root)) throw new IOException("Supply a new test folder.");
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
        Check(sections.Count == 17 && sections.All(s => s.Title.Length > 0 && s.Text.Length > 80 && !s.Text.Contains("{0}")), "guide sections filled");
        Directory.Delete(root, true);
        Console.WriteLine($"Uninstall passed. {checks} checks, only made-up copies.");
    }
}
