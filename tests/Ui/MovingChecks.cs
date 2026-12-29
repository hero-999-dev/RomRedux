#if !UNIX_TESTS
#pragma warning disable CA1416 // the whole file is for Windows
using System.Security.Cryptography;
using Microsoft.Win32;
using RomRedux;

// Moves made-up copies from one folder to another. The registry entries lie under a key of their own, the schedule is a
// stand-in and no program is started, so the RomRedux of this computer is not touched.
static class MovingChecks
{
    static int checks;

    static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException("Moving check failed: " + description);
        checks++;
    }

    static string Put(string folder, string name, string text = "x")
    {
        string file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    static bool Same(string a, string? b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    static string? Entry(RegistryKey user, string path)
    {
        using RegistryKey? key = user.OpenSubKey(path);
        return key?.GetValue(null) as string;
    }

    static void One(string root, bool copy, string? stop)
    {
        string test = @"Software\RomRedux-test-" + Guid.NewGuid().ToString("N"), before = Installed.Key;
        using RegistryKey user = Registry.CurrentUser.CreateSubKey(test);
        Installed.Key = test + @"\List";
        try
        {
            string old = Path.Combine(root, "Down loads", "RomRedux-9", "RomRedux"), home = Path.Combine(root, "Programs", "RomRedux");
            string exe = Put(old, "RomRedux.exe", "program"), links = Path.Combine(root, "links"), start = Path.Combine(root, "start"), desk = Path.Combine(root, "desk");
            foreach (string folder in new[] { links, desk }) Directory.CreateDirectory(folder);
            Put(old, Uninstall.WindowsFile);
            string own = Put(old, "my notes.txt");
            string data = Path.Combine(old, Memory.DataFolder, "PC"), profile = Path.Combine(data, "memory.json");
            Directory.CreateDirectory(data);

            var memory = Memory.Load(profile);
            string spared = Directory.CreateDirectory(Path.Combine(root, "spared")).FullName;
            memory.Excluded.Add(spared);
            Check(memory.Save(), "the memory is written");
            string run = "20261229-120000-compress", report = Put(Path.Combine(data, "reports"), run + ".txt", "report");
            Native.Identity(Path.GetDirectoryName(report)!, false, out var parent, out _, out _);
            Native.Identity(report, false, out var id, out _, out _);
            memory.ReportProofs[run] = new(parent, id, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(report))));
            Check(memory.Save() && Memory.Load(profile).ProvenReports().SequenceEqual([run]), "a report that is proven");

            string mine = Path.Combine(links, "mine.lnk"), other = Path.Combine(links, "other.lnk");
            Uninstall.Aim(mine, exe, old);
            Uninstall.Aim(other, own, old);
            ShellMenu.SetRegistry(user, exe, on: true);
            Autostart.SetRegistry(user, exe, on: true);
            string task = exe;
            var plan = new Moving.Plan
            {
                From = new Uninstall.Place { Exe = exe, Profile = profile, Local = Path.Combine(root, "local"), Temp = Path.Combine(root, "temp"), User = root, Shortcuts = [links, desk], Repeat = () => null, SignIn = () => null, Menu = () => null },
                Home = home, StartMenu = start, Desktop = desk, User = user, ByCopy = copy,
                Repeat = (from, to) =>
                {
                    if (stop == "task" && !Same(from, to)) return "refused";
                    if (Same(task, from)) task = to;
                    return null;
                },
            };
            Check(Moving.Possible(plan) && Moving.AsksDesktop(plan), "a copy from the ZIP may move in");
            Check(!Moving.Possible(plan with { Home = old }), "not into itself");
            string library = Put(old, "RomRedux.dll");
            Check(!Moving.Possible(plan), "a developer's build stays");
            File.Delete(library);
            string busy = Put(home, "something.txt");
            Check(!Moving.Possible(plan) && Moving.Run(plan, "9.9.9", true, (_, _) => { }) != null && File.Exists(busy) && File.Exists(profile), "a folder with something in it is left alone");
            Directory.Delete(home, true);

            string? why = Moving.Run(plan, "9.9.9", desktop: true, (folder, program) =>
            {
                Check(Same(folder, home) && Same(program, plan.Exe) && File.Exists(program) && File.Exists(plan.Profile), "everything is there before the new window opens");
                if (stop == "window") throw new IOException("no window");
            });
            if (stop != null)
            {
                Check(why == (stop == "task" ? "refused" : "no window"), "the reason is told: " + why);
                Check(!Path.Exists(home) && !Installed.Somewhere(), "nothing stays of the new copy");
                Check(File.Exists(exe) && Memory.Load(profile) is { CanProcess: true } kept && kept.Excluded.Contains(spared) && kept.ProvenReports().Count == 1, "the old copy keeps its records");
                Check(Same(task, exe) && ShellMenu.InRegistry(user, exe) && Autostart.InRegistry(user, exe), "and its entries");
                Check(Same(exe, Uninstall.Target(mine)) && !File.Exists(plan.StartLink) && !File.Exists(plan.DesktopLink), "and its shortcuts");
                Check(Moving.Possible(plan), "it can be tried again");
                return;
            }
            Check(why == null, "moved: " + why);
            Check(File.ReadAllText(plan.Exe) == "program" && File.Exists(Path.Combine(home, Uninstall.WindowsFile)), "the program and its uninstall file");
            Check(Memory.Load(plan.Profile) is { CanProcess: true } moved && moved.Excluded.Contains(spared) && moved.ProvenReports().SequenceEqual([run]), "records and reports came along");
            Check(Installed.Owns(home) && Installed.Somewhere(), "it is in the list of apps");
            using (RegistryKey line = Registry.CurrentUser.OpenSubKey(Installed.Key)!)
                Check(line.GetValue("UninstallString") as string == $"\"{plan.Exe}\" --uninstall" && line.GetValue("DisplayVersion") as string == "9.9.9" && line.GetValue("NoModify") is 1, "with the setup's values");
            Check(Same(task, plan.Exe) && ShellMenu.InRegistry(user, plan.Exe) && Autostart.InRegistry(user, plan.Exe) && !Autostart.InRegistry(user, exe), "the entries start the new copy");
            Check(Same(plan.Exe, Uninstall.Target(mine)) && Same(own, Uninstall.Target(other)), "only its own shortcut is aimed anew");
            Check(Same(plan.Exe, Uninstall.Target(plan.StartLink)) && Same(plan.Exe, Uninstall.Target(plan.DesktopLink)), "Start menu and Desktop");
            Check(Moving.Leave(plan).Count == 0, "the old copy is cleared");
            for (int i = 0; i < 300 && File.Exists(exe); i++) Thread.Sleep(100);
            Check(Directory.EnumerateFileSystemEntries(old).Select(Path.GetFileName).SequenceEqual(["my notes.txt"]), "only the user's file stays there");
            Check(File.Exists(plan.Exe) && File.Exists(plan.Profile), "the new copy stays");
        }
        finally
        {
            Installed.Key = before;
            Registry.CurrentUser.DeleteSubKeyTree(test, false);
        }
    }

    public static void Run(string root)
    {
        One(Path.Combine(root, "a"), copy: false, stop: null);
        One(Path.Combine(root, "b"), copy: true, stop: null);
        One(Path.Combine(root, "c"), copy: false, stop: "task");
        One(Path.Combine(root, "d"), copy: false, stop: "window");
        One(Path.Combine(root, "e"), copy: true, stop: "window");
        Console.WriteLine($"Moving: {checks} checks passed");
    }
}
#endif
