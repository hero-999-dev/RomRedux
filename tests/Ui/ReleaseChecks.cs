using System.Security.Cryptography;
using System.Text;
using RomRedux;

// Only private, newly created fixtures. The crontab is an in-memory delegate.
// ManagedMac is also run against each delivered Mac assembly on a non-Mac host.
static class ReleaseChecks
{
    static int checks;
    static readonly CancellationToken CT = CancellationToken.None;

    static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException("Release check failed: " + description);
        checks++;
    }

    // Never the real entries: a folder and a registry key made for this check alone, and removed after it.
    static void BackgroundStart(string area)
    {
        string root = Path.Combine(area, "background");
        Directory.CreateDirectory(root);
        try
        {
            string mac = Autostart.Plist("/Applications/A & B/RomRedux");
            Check(System.Xml.Linq.XDocument.Parse(mac).Descendants("string").Select(s => s.Value)
                .SequenceEqual(["io.github.hero-999-dev.romredux.background", "/Applications/A & B/RomRedux", Background.Argument]), "background LaunchAgent");
            Check(Autostart.Desktop("/opt/My Games/RomRedux").Contains("\nExec=\"/opt/My Games/RomRedux\" --background\n"), "background autostart entry");
            foreach (string bad in new[] { "relative", "/opt/a\"b", "/opt/a`b", "/opt/$HOME", "/opt/a\\b", "/opt/%f", "/opt/a\nb" })
            {
                bool refused = false;
                try { Autostart.Desktop(bad); } catch (IOException) { refused = true; }
                Check(refused, "unsafe background path");
            }
            string entry = Path.Combine(root, "autostart", "romredux.desktop");
            Autostart.SetFile(entry, "/opt/RomRedux", true);
            Check(File.Exists(entry), "background entry written");
            Autostart.SetFile(entry, "/opt/RomRedux", false);
            Autostart.SetFile(entry, "/opt/RomRedux", false);
            Check(!File.Exists(entry), "background entry removed");

            if (OperatingSystem.IsWindows())
            {
                const string exe = @"C:\A b\RomRedux.exe", approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
                string name = @"Software\RomRedux-Test-" + Guid.NewGuid().ToString("N");
                try
                {
                    using var user = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(name);
                    Check(!Autostart.InRegistry(user, exe), "background off by default");
                    Autostart.SetRegistry(user, exe, true);
                    using (var run = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                        Check(Autostart.InRegistry(user, exe) && !Autostart.InRegistry(user, @"C:\other.exe") &&
                            (string?)run!.GetValue("RomRedux") == "\"C:\\A b\\RomRedux.exe\" --background", "background registered for this copy");
                    using (var list = user.CreateSubKey(approved)) list.SetValue("RomRedux", new byte[] { 3, 0, 0, 0 });
                    Check(!Autostart.InRegistry(user, exe) && Autostart.BlockedIn(user, exe) && !Autostart.BlockedIn(user, @"C:\other.exe"), "turned off in Windows' own list");
                    Autostart.SetRegistry(user, exe, true);
                    Check(Autostart.InRegistry(user, exe), "turned on again");
                    Autostart.ForgetRegistry(user, @"C:\other\RomRedux.exe");
                    Check(Autostart.InRegistry(user, exe), "removing another copy keeps this one's entry");
                    Autostart.ForgetRegistry(user, exe);
                    Autostart.ForgetRegistry(user, exe);
                    Check(!Autostart.InRegistry(user, exe), "removal takes its own entry");
                    Autostart.SetRegistry(user, exe, true);
                    Autostart.SetRegistry(user, exe, false);
                    Check(!Autostart.InRegistry(user, exe), "background unregistered");

                    const string item = @"Software\Classes\Directory\shell\RomRedux";
                    Check(!ShellMenu.InRegistry(user, exe), "right-click menu off by default");
                    ShellMenu.RefreshRegistry(user, exe);
                    Check(!ShellMenu.InRegistry(user, exe), "a refresh adds nothing");
                    ShellMenu.SetRegistry(user, exe, true);
                    using (var shown = user.OpenSubKey(item))
                    using (var command = user.OpenSubKey(item + @"\command"))
                        Check(ShellMenu.InRegistry(user, exe) && !ShellMenu.InRegistry(user, @"C:\other.exe") &&
                            (string?)command!.GetValue(null) == "\"C:\\A b\\RomRedux.exe\" --folder \"%1\"" &&
                            (string?)shown!.GetValue("MUIVerb") == ShellMenu.Label, "right-click entry starts this copy");
                    string here = Environment.ProcessPath!;
                    ShellMenu.RefreshRegistry(user, here);
                    Check(ShellMenu.InRegistry(user, here), "an entry of a program that is gone moves to this one");
                    ShellMenu.RefreshRegistry(user, exe);
                    Check(ShellMenu.InRegistry(user, here), "an entry of a program that is there stays");
                    ShellMenu.SetRegistry(user, here, false);
                    ShellMenu.SetRegistry(user, here, false);
                    using (var shown = user.OpenSubKey(item)) Check(shown == null, "right-click entry gone");
                }
                finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(name, false); }
            }

            Check(ShellMenu.Read(["--folder", @"C:\A b"]) == @"C:\A b" && ShellMenu.Read(["--folder"]) == null && ShellMenu.Read([]) == null, "folder argument");
            TargetResult Folder(int packed, int loose, long gain) => new()
                { Path = "x", Logical = 10L << 30, DiskBefore = 5L << 30, AlreadyCompressed = packed, LooseFiles = loose, Loose = 3L << 30, EstimatedGain = gain };
            Algorithm method = GainEstimates.Methods[0];
            (string Text, bool Ask) Said(int packed, int loose, long gain, bool chosen = true, bool before = false) =>
                ShellMenu.Answer(Folder(packed, loose, gain), method, chosen, before);
            Check(Said(9, 0, 0) is { Ask: false } done && done.Text.Contains(L.F("Bu klasör zaten sıkıştırılmış. Tekrar yapmaya gerek yok.\n\nBoyutu {0}, diskte {1} yer kaplıyor.", Fmt.Bytes(10L << 30), Fmt.Bytes(5L << 30))), "already compressed");
            Check(!Said(9, 3, 4096, before: true).Ask, "a few files that never shrink are no reason to repeat");
            Check(Said(9, 3, 1L << 30, before: true) is { Ask: true } partly && partly.Text.Contains(Fmt.Bytes(3L << 30)) && partly.Text.Contains(Fmt.Bytes(1L << 30)) &&
                partly.Text.Contains(L.F("Bu klasör önceden sıkıştırılmış, ama şu an {0} kadarı sıkıştırılmamış ({1:N0} dosya). Bunlar yeni eklenmiş, değişmiş ya da önceki sıkıştırmada atlanmış olabilir.", Fmt.Bytes(3L << 30), 3)), "partly not compressed, without a claim why");
            Check(Said(9, 3, 1L << 30, chosen: false).Ask && Said(0, 3, 1L << 30).Ask, "compressing is offered");
            Check(!Said(0, 3, 1L << 30, chosen: false).Ask && !Said(0, 0, 0).Ask && !Said(0, 3, 10).Ask, "no method picked, or nothing to gain");
            // Some files are compressed, the rest would free nothing: that is not a compressed folder.
            Check(Said(9, 3, 4096) is { Ask: false } mixed && mixed.Text.Contains(Fmt.Bytes(3L << 30)) &&
                !mixed.Text.Contains(L.F("Bu klasör zaten sıkıştırılmış. Tekrar yapmaya gerek yok.\n\nBoyutu {0}, diskte {1} yer kaplıyor.", Fmt.Bytes(10L << 30), Fmt.Bytes(5L << 30))), "loose files are named");
            // The picked method frees nothing, another one does: that one is named, and nothing starts by itself.
            var figures = new long[GainEstimates.Methods.Length];
            string Weak(int packed)
            {
                var folder = Folder(packed, 3, 0);
                folder.Estimate(GainEstimates.From(figures));
                var (text, ask) = ShellMenu.Answer(folder, GainEstimates.Methods[^1], true, false);
                Check(!ask, "another method is only named");
                return text;
            }
            string none = L.T("Bu klasörü sıkıştırmak neredeyse hiç yer açmaz."), finest = GainEstimates.Methods[0].ToString().ToUpperInvariant();
            Check(Weak(0).Contains(none), "no method frees anything");
            figures[0] = 2L << 30;
            foreach (int packed in new[] { 0, 9 })
                Check(Weak(packed) is var better && better.Contains(finest) && better.Contains(Fmt.Bytes(2L << 30)) && !better.Contains(none), "a better method is named");

            string profile = Path.Combine(root, "memory.json");
            Check(!Background.Running(profile), "no background copy yet");
            using (FileStream? first = Background.Claim(profile))
                Check(first != null && Background.Running(profile) && Background.Claim(profile) == null, "one background copy only");
            Check(!Background.Running(profile), "background copy gone");
            using (var self = System.Diagnostics.Process.GetCurrentProcess())
                Check(Background.OnItsWay(self, 0) && !Background.OnItsWay(self, 30000) && !Background.OnItsWay(null, 0), "one window for a double click");

            bool wanted = true, others = true;
            var check = new BackgroundCheck(Memory.Load(profile), null, () => wanted, () => others);
            Check(check.Beat() && !check.Looking && check.Offers.Count == 0, "background copy gives way to a window");
            wanted = false;
            Check(!check.Beat(), "background copy ends with its setting");
            Memory kept = Memory.Load(profile);
            Check(!kept.StayOpen, "closing ends the program by default");
            // The two settings of 0.7.5 become one: either of them turns it on, a start blocked in Windows' list stays off.
            (bool Save, bool Stay, bool Watch, bool On) United(bool stay, bool watch, bool start, bool blocked = false, string? error = null)
            {
                (kept.StayOpen, kept.WatchFolders) = (stay, watch);
                bool save = Background.Unite(kept, () => start, () => blocked, () => { if (error == null) start = true; return error; });
                return (save, kept.StayOpen, kept.WatchFolders, start);
            }
            Check(United(false, false, false) == (false, false, false, false), "nothing was on");
            Check(United(false, true, true) == (false, false, true, true), "already on: nothing to do");
            Check(United(true, true, false) == (true, false, true, true) && United(true, false, true) == (true, false, false, true), "either setting turns the one on");
            Check(United(true, true, false, blocked: true) == (true, false, false, false), "off in Windows' list stays off");
            Check(United(true, true, false, error: "no") == (false, true, true, false), "a failure is tried again");
            Check(United(false, true, false) == (true, false, false, false), "no watching without the background copy");
        }
        finally { Directory.Delete(root, true); }
    }

    static void Cron()
    {
        const string exe = "/opt/Game's disk/RomRedux";
        const string line = "0 12 * * 0 '/opt/Game'\\''s disk/RomRedux' --recompress # RomRedux recompress\n";
        const string existing = "\uFEFF# keep\r\n\nPATH=/bin\n# RomRedux recompress\n" +
            "1 2 * * * /other # RomRedux recompress\n" +
            "0 12 * * 0 '/other/RomRedux' --recompress # RomRedux recompress\n# İçi boş değil\n";
        var missing = new Schedule.CronResult(1, "", "no crontab for " + Environment.UserName + "\n");
        var table = new Schedule.CronResult(0, existing, "");
        int reads = 0, writes = 0;
        Schedule.CronResult Execute(string? input)
        {
            if (input == null) { reads++; return table; }
            writes++;
            table = new(0, input, "");
            return new(0, "", "");
        }
        foreach (var bad in new Schedule.CronResult[] {
            new(1, existing, "Permission denied\n"), new(2, "", ""), new(0, existing, "warning\n"),
            new(1, "", "no crontab for another-account-\n"), new(1, "partial\n", missing.Error),
            new(0, existing + "truncated", ""), new(0, existing + "\0\n", ""), new(127, "", "unavailable")
        })
        {
            table = bad;
            Check(Schedule.SetCron(Schedule.Repeat.Weekly, exe, Execute) != null && Schedule.SetCron(Schedule.Repeat.Off, exe, Execute) != null &&
                writes == 0 && table == bad, "read failure never writes");
        }
        foreach (string unsafePath in new[] { "relative", "/opt/one\ntwo", "/opt/name%percent", "/opt/a\rb" })
            Check(Schedule.SetCron(Schedule.Repeat.Weekly, unsafePath, Execute) != null && writes == 0, "unsafe schedule path");
        table = new(0, existing, "");
        Check(Schedule.SetCron(Schedule.Repeat.Off, exe, Execute) == null && writes == 0, "marker alone is not ownership");
        reads = 0;
        Check(Schedule.SetCron(Schedule.Repeat.Weekly, exe, Execute) == null && writes == 1 && reads == 3 &&
            table.Output == existing + line, "preserve exact original, quote executable, reread and verify");
        Check(Schedule.SetCron(Schedule.Repeat.Weekly, exe, Execute) == null && writes == 1, "enable is idempotent");
        table = new(0, line + existing + line, "");
        Check(Schedule.SetCron(Schedule.Repeat.Off, exe, Execute) == null && writes == 2 && table.Output == existing,
            "only exact owned rows removed");
        table = missing;
        Check(Schedule.SetCron(Schedule.Repeat.Off, exe, Execute) == null && writes == 2, "absent table stays absent");
        Check(Schedule.SetCron(Schedule.Repeat.Weekly, exe, Execute) == null && writes == 3 && table.Output == line, "explicit absence");
        // Daily and weekly replace each other; a line of another copy stays whichever is chosen.
        string daily = line.Replace("0 12 * * 0 ", "0 12 * * * ");
        table = new(0, existing + line, "");
        Check(Schedule.InCron(table.Output, exe) == Schedule.Repeat.Weekly && Schedule.InCron(existing, exe) == Schedule.Repeat.Off,
            "weekly line read back");
        Check(Schedule.SetCron(Schedule.Repeat.Daily, exe, Execute) == null && table.Output == existing + daily &&
            Schedule.InCron(table.Output, exe) == Schedule.Repeat.Daily, "daily replaces weekly");
        int before = writes;
        Check(Schedule.SetCron(Schedule.Repeat.Daily, exe, Execute) == null && writes == before, "daily is idempotent");
        Check(Schedule.SetCron(Schedule.Repeat.Weekly, exe, Execute) == null && table.Output == existing + line, "weekly replaces daily");
        table = new(0, daily + existing + line, "");
        Check(Schedule.SetCron(Schedule.Repeat.Off, exe, Execute) == null && table.Output == existing, "off removes both");
        foreach (var repeat in new[] { Schedule.Repeat.Weekly, Schedule.Repeat.Daily })
        {
            string plist = Schedule.Plist(repeat, "/Applications/A & B/RomRedux");
            Check(Schedule.InPlist(plist) == repeat && System.Xml.Linq.XDocument.Parse(plist).Descendants("string")
                .Any(s => s.Value == "/Applications/A & B/RomRedux"), "LaunchAgent " + repeat);
            string[] task = Schedule.TaskArguments(repeat, @"C:\A b\RomRedux.exe", elevated: true);
            Check(task.Contains(repeat == Schedule.Repeat.Daily ? "DAILY" : "WEEKLY") && task.Contains("SUN") == (repeat == Schedule.Repeat.Weekly) &&
                task[^2..].SequenceEqual(["/RL", "HIGHEST"]) && task[4] == "\"C:\\A b\\RomRedux.exe\" --recompress", "task " + repeat);
            Check(Schedule.InTask($"<CalendarTrigger><ScheduleBy{(repeat == Schedule.Repeat.Daily ? "Day" : "Week")}>") == repeat, "task read " + repeat);
        }
        table = new(0, line, "");
        reads = writes = 0;
        Check(Schedule.SetCron(Schedule.Repeat.Off, exe, input =>
            input == null && reads == 1 ? new(0, existing, "") : Execute(input)) != null &&
            writes == 0, "another editor changed the table");
        Check(Schedule.SetCron(Schedule.Repeat.Off, exe, input => input == null ? table : new(2, "", "disk full")) != null,
            "write failure reported");
        Check(Schedule.SetCron(Schedule.Repeat.Off, exe, input => input == null ? table : new(0, "", "")) != null,
            "read-back conflict reported");
    }

    // Never put a mock in PATH. Only this test process can select this exact
    // private binary and its files. The mock records input without scheduling.
    static void CronProcess(string root)
    {
        if (!OperatingSystem.IsLinux()) return;
        var mock = Path.Combine(root, "mock-cron");
        var table = mock + ".table";
        File.WriteAllText(mock, """
            #!/bin/sh
            test "$LC_ALL" = C && test "$LANG" = C || exit 12
            if [ "$1" = -l ]; then
                cat "$0.table"
                if [ -e "$0.fail" ]; then echo "read error" >&2; exit 1; fi
                exit 0
            fi
            test "$1" = - || exit 13
            echo written >>"$0.log"
            cat >"$0.table"
            """.Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
        File.SetUnixFileMode(mock, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        Schedule.CronResult Call(string? input) => Schedule.RunCron(mock, input);
        const string exe = "/folder/RomRedux";
        var bytes = Encoding.UTF8.GetBytes("\uFEFF# yorum · ğ\n\n# RomRedux recompress\n0 0 * * * /other\n");
        File.WriteAllBytes(table, bytes);
        File.WriteAllText(mock + ".fail", "");
        var read = Call(null);
        Check(read.Code == 1 && read.Output == Encoding.UTF8.GetString(bytes) && read.Error.Trim() == "read error",
            "stdout and stderr kept separate");
        Check(Schedule.SetCron(Schedule.Repeat.Weekly, exe, Call) != null && !File.Exists(mock + ".log"), "failed listing refused");
        File.Delete(mock + ".fail");
        File.WriteAllBytes(table, [0xff, 0x0a]);
        bool invalid = false;
        try { Schedule.SetCron(Schedule.Repeat.Weekly, exe, Call); } catch (DecoderFallbackException) { invalid = true; }
        Check(invalid && !File.Exists(mock + ".log"), "invalid UTF-8 refused");
        File.WriteAllBytes(table, bytes);
        Check(Schedule.SetCron(Schedule.Repeat.Weekly, exe, Call) == null && Schedule.SetCron(Schedule.Repeat.Off, exe, Call) == null &&
            File.ReadAllBytes(table).SequenceEqual(bytes) && File.ReadAllLines(mock + ".log").Length == 2,
            "unchanged original bytes through the real process adapter");
    }

    static void History(string folder)
    {
        var time = DateTime.UtcNow.AddMinutes(-3);
        var key = RepeatTarget.Key(new NodeId(9, 123), true, 4321, 0);
        Check(key is { Length: 64 } && key != RepeatTarget.Key(new NodeId(9, 124), true, 4321, 0) &&
            key != RepeatTarget.Key(new NodeId(9, 123), true, 4322, 0) &&
            key != RepeatTarget.Key(new NodeId(9, 123), false, 4321, 0) &&
            RepeatTarget.Key(default, true, 4321, 0) == null &&
            RepeatTarget.Key(new NodeId(9, 123), true, 0, 0) == null, "stable nonempty root key");
        var m = new Memory { Targets = [folder] };
        HistoryEntry Entry(string p, string action) => new() { Path = p, Action = action, When = time };
        var first = Entry(folder, "compress");
        m.History.Add(first);
        Check(RepeatTarget.Bound(m).Count == 0, "unbound history");
        first.TargetKey = key;
        Check(RepeatTarget.Bound(m).Count == 1, "bound target");
        first.Cancelled = true;
        Check(RepeatTarget.Bound(m).Count == 0, "cancelled compression");
        first.Cancelled = false;
        first.Failed = 1;
        Check(RepeatTarget.Bound(m).Count == 0, "no successful compression");
        first.Busy = 1;
        Check(RepeatTarget.Bound(m).Count == 1, "a file in use does not revoke the target");
        first.Failed = 2;
        Check(RepeatTarget.Bound(m).Count == 0, "a refusal beside a busy file still revokes");
        first.Failed = first.Busy = 0;
        (first.LogicalBytes, first.PackedFiles, first.Files, first.After, first.Scope) = (1000, 1, 1, 500, new string('C', 64));
        var again = new HistoryEntry { Path = folder, Action = "compress", When = time, TargetKey = key, Repeated = true,
            Failed = 1, Busy = 1, LogicalBytes = 1000, PackedFiles = 0, Files = 1, Before = 1000, After = 1000 };
        m.History.Add(again);
        Check(again.UnfinishedRepeat && RepeatTarget.Bound(m).Count == 1, "an unfinished repeat keeps the target");
        again.Busy = 0;
        Check(RepeatTarget.Bound(m).Count == 0, "a refused repeat revokes the target");
        m.History.Remove(again);
        var version = new FileVersion(new NodeId(9, 77), 4096, 1, 2, 3, 1, 0);
        m.RememberNoGain(version, Algorithm.Lzx);
        Check(m.KnownNoGain(version, Algorithm.Lzx) && !m.KnownNoGain(version, Algorithm.Xpress4K) &&
            !m.KnownNoGain(version with { Written = 9 }, Algorithm.Lzx), "no-gain memory is per version and method");
        string? packedKeys = m.NoGain;
        m.NoGain = "!";
        Check(m.NoGain == null && !m.KnownNoGain(version, Algorithm.Lzx), "a damaged no-gain list is empty");
        m.NoGain = packedKeys;
        Check(m.KnownNoGain(version, Algorithm.Lzx), "no-gain memory round trip");
        m.NoGain = null;
        var sibling = Entry(folder + "2", "decompress");
        m.History.Add(sibling);
        Check(RepeatTarget.Bound(m).Count == 1, "sibling prefix is independent");
        sibling.TargetKey = key;
        Check(RepeatTarget.Bound(m).Count == 0, "alias of same object");
        sibling.TargetKey = null;
        string child = Path.Combine(folder, "member");
        var restore = Entry(child, "decompress");
        restore.Cancelled = true;
        m.History.Add(restore);
        Check(RepeatTarget.Bound(m).Count == 0, "interrupted child restore");
        var newer = Entry(child, "compress");
        newer.TargetKey = new string('B', 64);
        m.History.Add(newer);
        Check(RepeatTarget.Bound(m).Count == 0, "child cannot rebind the parent");
        m.Targets.Add(child);
        Check(RepeatTarget.Bound(m).Keys.SequenceEqual([child]), "explicit child can return alone");
        m.History.Add(Entry(folder, "decompress"));
        Check(RepeatTarget.Bound(m).Count == 0, "later parent restore");
        var exact = Entry(folder, "compress");
        exact.TargetKey = key;
        m.History.Add(exact);
        Check(RepeatTarget.Bound(m).Keys.SequenceEqual([folder]), "explicit parent can return");
        var stamp = new Measurement(folder, new NodeId(9, 123), 9, time, 2, 12345, 12288, 0, new string('D', 64));
        var target = RepeatTarget.Bound(m)[folder];
        var approval = new RepeatApproval(target, stamp, "scope", 1, 10000);
        var result = new TargetResult { Path = folder, Scope = "scope", TargetKey = key, ReviewStamp = stamp,
            Loose = 10000, LooseFiles = 1 };
        Check(approval.Matches(result), "identical confirmation");
        result.ReviewStamp = stamp with { Fingerprint = "changed" };
        Check(!approval.Matches(result), "changed inventory");
        result.ReviewStamp = stamp;
        result.TargetKey = null;
        Check(!approval.Matches(result), "unverified root");
        result.TargetKey = key;
        result.Scope = null;
        Check(!approval.Matches(result), "unverified protection");
        var moved = new NodeId(9, 628);
        m.History[^1] = exact.AfterRemoval(false, [moved]);
        var blocked = new RestoreFilter(m).Filter(folder);
        Check(blocked != null && blocked(moved) && !blocked(new NodeId(9, 630)) &&
            RepeatTarget.Bound(m).ContainsKey(folder), "a carried veto only excludes the restored object");
        var copy = exact.AfterRemoval(true, []);
        Check(copy.Scope == "" && copy.TargetKey == null && exact.TargetKey == key && exact.RestoreVetoes == null,
            "removal cannot change rollback data or trigger a legacy comparison");
        m.History.Add(exact);
        Check(new RestoreFilter(m).Filter(folder) == null, "selection after a carried veto");
    }

    internal static void ManagedMac()
    {
        History("/Example/Projects");
        Check(GainEstimates.Methods.ToArray().SequenceEqual([Algorithm.Lzfse, Algorithm.Zlib, Algorithm.Lzvn]), "three Mac methods");
        var gains = GainEstimates.From([12, 11, 10]);
        Check(gains.Valid(18) && !gains.Valid(11) && gains.For(Algorithm.Lzfse) == 12 && gains.For(Algorithm.Zlib) == 11 &&
            gains.For(Algorithm.Lzvn) == 10 && gains.For(Algorithm.Zstd) == null, "Mac gain mapping");
        var older = System.Text.Json.JsonSerializer.Deserialize<GainEstimates>("{\"Lzfse\":12}")!;
        Check(!older.Valid(18) && older.For(Algorithm.Lzfse) == 12, "an LZFSE-only estimate from an older release is measured again");
        Check(typeof(Native).GetMethod("Encode", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Static) != null, "Mac in-memory encoder");
        Console.WriteLine($"Mac managed release checks passed. {checks} checks.");
    }

    internal static void Run(string root)
    {
        if (!Path.IsPathFullyQualified(root) || Path.Exists(root)) throw new IOException("Supply a new test folder.");
        Directory.CreateDirectory(root);
        Memory.SharedFolder = Path.Combine(root, "profile");
#if UNIX_TESTS
        Unix.Journal.TestFolder = Path.Combine(root, "journal");
#endif
        string profile = Path.Combine(Memory.SharedFolder, "memory.json");
        var m = Memory.Load(profile);
        string Make(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        string folder = Make("weekly"), child = Make("weekly/member");
        Cron();
        BackgroundStart(root);
        UninstallChecks.Run(Path.Combine(root, "uninstall"));
#if !UNIX_TESTS
        MovingChecks.Run(Path.Combine(root, "moving"));
        // Windows' own drive always has the filter: ready with rights, a clear refusal without, never a crash.
        Check(Native.AttachWof(Native.VolumeOf(Environment.SystemDirectory)) ==
            (Environment.IsPrivilegedProcess ? Native.WofAttach.Ready : Native.WofAttach.NeedsAdmin), "compression filter");
        // Off again afterwards: the second one finds it off and has to switch it on too.
        for (int i = 0; i < 2; i++)
            using (var load = new Native.DriverLoad()) Check(load.Changed == Environment.IsPrivilegedProcess, "driver privilege is put back");
#endif
        CronProcess(root);
        Console.WriteLine($"Crontab safeguards passed. {checks} checks, no live scheduler.");
        History(folder);
        var method = GainEstimates.Methods[0];
        var bytes = new byte[1 << 20];
        new Random(575).NextBytes(bytes.AsSpan(0, 8192));
        for (int i = 8192; i < bytes.Length; i += 8192) Buffer.BlockCopy(bytes, 0, bytes, i, 8192);
        static void Save(string file, byte[] bytes)
        {
            using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes);
                f.Flush(true);
            }
            // These represent stable files. Exercise recent-file refusal separately.
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
        }
        static string Facts(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) +
            File.GetLastWriteTimeUtc(path).Ticks;
        static bool Packed(string path) => Native.Probe(path, new FileInfo(path).Length).Compressed;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            string fresh = Path.Combine(root, "recent.bin");
            Save(fresh, bytes);
            var packedRecent = m.CreateEngine().Compress([fresh], method, CT).Single();
            Check(packedRecent.Changed == 1 && Packed(fresh), "recent-file control");
            File.SetLastWriteTimeUtc(fresh, DateTime.UtcNow);
            string recentFacts = Facts(fresh);
            var refused = m.CreateEngine().Decompress([fresh], CT).Single();
            Check(refused.Changed == 0 && refused.Failed == 1 && Packed(fresh) && recentFacts == Facts(fresh) &&
                refused.Failures.Any(f => f.Reason == L.N("yeni değişti, sonra yeniden dene")), "recent restore refused");
        }
        var sample = Path.Combine(child, "periodic.bin");
        Save(sample, bytes);
        string before = Facts(sample);
        m.Targets.Add(folder);
        Check(m.Save(), "isolated profile");
        TargetResult Read()
        {
            using var lease = m.BeginOperation() ?? throw new IOException("profile busy");
            var list = m.CreateEngine().PreviewSelection([folder], CT, m.PreviousReadings);
            if (m.RememberReadings(list) && !m.Save()) throw new IOException("preview write failed");
            return list.Single();
        }
        var preview = Read();
        var gains = preview.Gains ?? throw new InvalidOperationException("No estimates");
        Check(gains.Valid(bytes.Length) && preview.Reading != null && !Packed(sample) && before == Facts(sample),
            "estimates are read-only");
        Console.WriteLine("Method estimates: " + System.Text.Json.JsonSerializer.Serialize(gains));
        if (OperatingSystem.IsWindows())
            Check(gains.For(Algorithm.Xpress4K) == 0 && gains.For(Algorithm.Xpress8K) == 0 &&
                gains.For(Algorithm.Xpress16K) > 400000 && gains.For(Algorithm.Lzx) > gains.For(Algorithm.Xpress16K),
                "NTFS window sizes");
        if (OperatingSystem.IsLinux())
        {
            Check(gains.For(Algorithm.Lzo) == 0 && gains.For(Algorithm.Zstd) > 700000 &&
                gains.For(Algorithm.Zlib) > 700000, "Btrfs methods");
            // Each 128 KiB extent of the 8 KiB periodic fixture occupies 12 KiB.
            const long saved = 8 * (128 - 12) * 1024;
            Check(gains.For(Algorithm.Zstd) == saved && gains.For(Algorithm.Zlib) == saved,
                "Btrfs rounds each extent independently");
#if UNIX_TESTS && !MAC_TESTS
            bool takesLevel = Native.LevelSupported;
            try
            {
                Native.LevelSupported = true;
                Native.ZstdLevel = 9;
                Check(Native.ZstdLevel == 9 && gains.For(Algorithm.Zstd) == null && !gains.Valid(bytes.Length) &&
                    gains.For(Algorithm.Zlib) == saved, "a ZSTD estimate from another level reads as missing");
                var atNine = GainEstimates.From([5, 4, 3]);
                Check(atNine.ZstdLevel == 9 && atNine.For(Algorithm.Zstd) == 5, "an estimate records its ZSTD level");
                Native.LevelSupported = false;
                Check(Native.ZstdLevel == Native.DefaultZstdLevel && atNine.For(Algorithm.Zstd) == null &&
                    gains.For(Algorithm.Zstd) == saved, "a kernel without levels uses and estimates the default");
                Native.LevelSupported = true;
                Native.ZstdLevel = 99;
                Check(Native.ZstdLevel == Native.DefaultZstdLevel, "an impossible level falls back to the default");
            }
            finally
            {
                Native.ZstdLevel = Native.DefaultZstdLevel;
                Native.LevelSupported = takesLevel;
            }
#endif
            var tail = new byte[(128 + 4) * 1024];
            using var encoder = new GainEncoder();
            encoder.Include(tail, tail.Length, tail.Length, 1, CT);
            var partial = encoder.Finish(tail.Length)!;
            Check(GainEstimates.Methods.ToArray().All(alg =>
                partial.For(alg) is long gain && Math.Abs(gain - 124 * 1024) <= 1),
                "Btrfs last short extent still occupies a sector");
        }
        m = Memory.Load(profile);
        var again = Read();
        Check(again.ReusedEstimate && again.Gains == gains && again.Reading == preview.Reading, "method cache round trip");
        Check(!(preview.Reading! with { Gains = null }).Valid(DateTime.UtcNow) &&
            !(preview.Reading with { Gain = -1 }).Valid(DateTime.UtcNow), "legacy or inconsistent cache");
        var a = new SelectionPreview();
        var b = new SelectionPreview();
        var c = new SelectionPreview();
        a.Remember(preview, "measure", false);
        b.Restore(folder, preview.Reading!);
        var suggestion = new Suggestion { Path = folder, Logical = bytes.Length, OnDisk = bytes.Length, Compressible = bytes.Length, Gains = gains };
        c.Remember(suggestion);
        foreach (var algorithm in GainEstimates.Methods)
        {
            suggestion.SelectMethod(algorithm);
            long expected = gains.For(algorithm)!.Value;
            Check(expected == suggestion.EstimatedGain && !suggestion.NeedsEstimate, "suggestion " + algorithm);
            foreach (var view in new[] { a, b, c })
            {
                view.Method = algorithm;
                Check(view.Summary([folder, child], 2, false).Gain == $"≈ {Fmt.Bytes(expected)}", "selection " + algorithm);
                // The method list shows every method's figure, whichever one is selected.
                foreach (var each in GainEstimates.Methods)
                {
                    long saving = gains.For(each)!.Value;
                    var (left, saved) = view.Estimate([folder, child], false, each);
                    Check(saved.StartsWith($"≈ {Fmt.Bytes(saving)} (") && left.StartsWith("≈ "), "method list " + each);
                }
            }
            Check(c.ScanRows().Single().Status == SelectionPreview.ScanStatus(expected), "transferred " + algorithm);
        }
        suggestion.Gains = null;
        suggestion.SelectMethod(method);
        c.Remember(suggestion);
        Check(suggestion.NeedsEstimate && !c.Summary([folder], 1, false).Gain.StartsWith('≈'), "legacy scan");
        Check(c.Estimate([folder], false, method) == ("–", "–") && c.Estimate([folder], true, method).Saving == L.T("ölçülüyor…") &&
            a.Estimate([folder, folder + "-unmeasured"], false, method) == ("–", "–") && a.Estimate([], true, method) == ("–", "–"),
            "no partial figures in the method list");
        Check(before == Facts(sample) && !Packed(sample), "method changes did not write files");

        // Establish an explicit compression and restore a child. A scheduled
        // parent must not re-compress the restored data, even after forgetting.
        HistoryEntry Entry(TargetResult r, string action) => new() { Path = r.Path, When = DateTime.UtcNow.AddSeconds(-1),
            Action = action, TargetKey = r.TargetKey, RestoredObject = r.RestoredObject, Changed = r.Changed, Failed = r.Failed };
        var first = m.CreateEngine().Compress([folder], method, CT).Single();
        Check(first.Changed == 1 && first.TargetKey != null && Packed(sample), "bind compressed parent");
        m.History.Add(Entry(first, "compress"));
        var opened = m.CreateEngine().Decompress([child], CT, preview: true).Single();
        Check(opened.Changed == 1, "restore outcome " + string.Join(", ", opened.Failures.Select(f => f.Reason)));
        Check(!Packed(sample) && Facts(sample) == before, "restored bytes and time");
        Check(opened.Gains == gains, "restore re-estimates each method");
        var restore = Entry(opened, "decompress");
        m.History.Add(restore);
        Check(m.Save(), "save restore");
        List<RepeatApproval> Prepare()
        {
            using var lease = m.BeginOperation() ?? throw new IOException("review lease");
            return Recompress.Prepare(m, m.CreateEngine(), CT);
        }
        Check(Prepare().Count == 0, "restored descendant");
        Check(m.Forget([restore]) >= 0 && Prepare().Count == 0, "forget does not renew permission");
        m = Memory.Load(profile);
        Check(Prepare().Count == 0 && !Packed(sample), "binding stays revoked after restart");
        var rebound = m.CreateEngine().Compress([folder], method, CT).Single();
        m.History.Add(Entry(rebound, "compress"));
        var plain = Path.Combine(folder, "new.bin");
        Array.Fill<byte>(bytes, 65);
        Save(plain, bytes);
        Check(m.Save(), "new explicit binding");
        var offered = Prepare();
        Check(offered.Count == 1 && offered[0].Files == 1, "new plain file");
        bool Refused(List<RepeatApproval> approval)
        {
            using var lease = m.BeginOperation() ?? throw new IOException("commit lease");
            try { m.CreateEngine().CompressRepeated(m, approval, method, CT); }
            catch (InvalidOperationException e) when (e.Message == IdleOffer.Changed) { return true; }
            return false;
        }
        var other = Path.Combine(folder, "newer.bin");
        Save(other, bytes);
        Check(Refused(offered) && !Packed(plain) && !Packed(other), "contents changed while awaiting confirmation");
        offered = Prepare();
        Check(offered.Single().Files == 2, "fresh batch");
        m.Excluded.Add(other);
        Check(m.Save() && Refused(offered) && !Packed(plain) && !Packed(other), "changed protection invalidates entire batch");
        offered = Prepare();
        Check(offered.Count == 1 && offered[0].Files == 1, "protected sibling excluded");
        using (var lease = m.BeginOperation() ?? throw new IOException("compression lease"))
            Check(m.CreateEngine().CompressRepeated(m, offered, method, CT).Single().Changed == 1 &&
                Packed(plain) && !Packed(other), "only approved work was executed");
        Save(Path.Combine(folder, "arrival.bin"), bytes);
        offered = Prepare();
        Check(offered.Count == 1, "new arrival approved");
        Directory.Move(folder, Path.Combine(root, "original"));
        Make("weekly");
        string replacement = Path.Combine(folder, "arrival.bin");
        Save(replacement, bytes);
        string original = Facts(replacement);
        Check(Refused(offered) && Prepare().Count == 0 && !Packed(replacement) && Facts(replacement) == original,
            "same name, different folder before and after confirmation");
        string direct = Path.Combine(root, "direct.bin");
        Save(direct, bytes);
        var packed = m.CreateEngine().Compress([direct], method, CT).Single();
        Check(packed.Changed == 1 && packed.TargetKey != null && packed.TargetKey == Native.TargetKey(direct),
            "direct file binds to the installed object");
        m.Targets.Add(direct);
        m.History.Add(Entry(packed, "compress"));
        Check(m.Save(), "save file binding");
        File.Move(direct, direct + ".old");
        Save(direct, bytes);
        Check(Prepare().Count == 0 && !Packed(direct), "same name, different file");
        var receiving = Make("receiver");
        m.Targets.Add(receiving);
        m.History.Add(Entry(m.CreateEngine().Compress([receiving], method, CT).Single(), "compress"));
        var renamed = Make("other-selection");
        var inner = Path.Combine(renamed, "inner.bin");
        Save(inner, bytes);
        Check(m.CreateEngine().Compress([renamed], method, CT).Single().Changed == 1, "moved child setup");
        var unpacked = m.CreateEngine().Decompress([renamed], CT).Single();
        Check(unpacked.Changed == 1 && !Packed(inner), "moved child restore");
        m.History.Add(Entry(unpacked, "decompress"));
        var nested = Path.Combine(receiving, "renamed");
        Directory.Move(renamed, nested);
        Check(m.Save(), "persist restored folder");
        m = Memory.Load(profile);
        Check(Prepare().Count == 0, "a moved restored folder must not re-enter weekly work");
        var permitted = Path.Combine(receiving, "fresh.bin");
        Save(permitted, bytes);
        var permittedBatch = Prepare();
        Check(permittedBatch.Count == 1 && permittedBatch[0].Files == 1, "other work stays available");
        using (var lease = m.BeginOperation() ?? throw new IOException("commit lease"))
        {
            var run = m.CreateEngine().CompressRepeated(m, permittedBatch, method, CT).Single();
            var line = Entry(run, "compress");
            line.Repeated = true;
            m.History.Add(line);
            Check(run.Changed == 1 && m.Save(), "repeat retained exclusion");
        }
        m = Memory.Load(profile);
        Check(Prepare().Count == 0 && !Packed(Path.Combine(nested, "inner.bin")) && Packed(permitted),
            "a weekly entry cannot reset the original selection");
        string standalone = Path.Combine(root, "independent.bin");
        Save(standalone, bytes);
        Check(m.CreateEngine().Compress([standalone], method, CT).Single().Changed == 1, "direct restore setup");
        var plainAgain = m.CreateEngine().Decompress([standalone], CT).Single();
        Check(plainAgain.Changed == 1, "direct restore");
        m.History.Add(Entry(plainAgain, "decompress"));
        string movedFile = Path.Combine(receiving, "independent.bin");
        File.Move(standalone, movedFile);
        Check(m.Save() && Prepare().Count == 0 && !Packed(movedFile), "a moved restored file stays plain");
        var references = new Dictionary<string, IdleReference> {
            [receiving] = new("test", DateTime.UtcNow, null, 0, 0, 0, 0) };
        var idle = m.CreateEngine().ReviewIdle(references, CT, new RestoreFilter(m)).Single();
        Check(idle.Files == 1 && idle.AlreadyCompressed == 1 && idle.LooseFiles == 0,
            "idle review excludes moved restores too");
        var forgotten = m.History.Where(h => h.Action == "decompress").ToList();
        Check(forgotten.Count == 2 && m.Forget(forgotten) >= 0, "forget moved restores");
        m = Memory.Load(profile);
        Check(!m.History.Any(h => h.Action == "decompress") && Prepare().Count == 0,
            "forgetting moved restores cannot opt them in");
        var ordinary = Path.Combine(receiving, "normal.bin");
        Save(ordinary, bytes);
        Check(Prepare() is [{ Files: 1 }], "independent work survives forgetting a moved restore");
        var repeated = m.History.Single(h => h.Path == receiving && h.Repeated);
        Check(m.Forget([repeated]) >= 0, "forget a repeat after a restore");
        m = Memory.Load(profile);
        idle = m.CreateEngine().ReviewIdle(references, CT, new RestoreFilter(m)).Single();
        Check(Prepare().Count == 0 && idle.LooseFiles == 1 && !Packed(movedFile) && !Packed(Path.Combine(nested, "inner.bin")),
            "deleting adjacent history rows cannot drop a restore veto");
        var selected = m.CreateEngine().Compress([receiving], method, CT).Single();
        m.History.Add(Entry(selected, "compress"));
        Check(selected.Changed == 3 && m.Save() && Packed(movedFile) && Packed(Path.Combine(nested, "inner.bin")),
            "explicit compression opts restored objects in again");
        Check(m.ClearHistory() >= 0 && Memory.Load(profile).History.Count == 0, "clear all permissions");
        Console.WriteLine($"Release safeguards passed. {checks} checks.");
    }
}
