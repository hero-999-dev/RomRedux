using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Reflection;
using System.Diagnostics;
using RomRedux;
using Mem = RomRedux.Memory;
using P = System.IO.Path;
using F = System.IO.File;
using D = System.IO.Directory;

internal static class ProtectionChecks
{
    static readonly CancellationToken CT = CancellationToken.None;
    static readonly bool Win = OperatingSystem.IsWindows(), Mac = OperatingSystem.IsMacOS(), Linux = OperatingSystem.IsLinux();
    static readonly Algorithm Method = Win ? Algorithm.Lzx : Mac ? Algorithm.Lzfse : Algorithm.Zstd;
    static readonly byte[] Bytes = Enumerable.Range(0, 1048576).Select(i => (byte)(65 + i % 19)).ToArray();
    static readonly string Standard = Convert.ToHexString(SHA256.HashData(Bytes));
    static string work = "";
    static int errors, count;
    static readonly HashSet<string> ids = new();
    static string PathIn(params string[] parts)
    {
        string path = P.GetFullPath(P.Combine(new[] { work }.Concat(parts).ToArray()));
        if (!path.StartsWith(work + P.DirectorySeparatorChar, StringComparison.Ordinal)) throw new Exception("Test folder");
        return path;
    }
    static string Make(params string[] parts) => D.CreateDirectory(PathIn(parts)).FullName;
    static string Sample(string folder, string name = "data.bin", byte[]? contents = null)
    {
        if (!P.GetFullPath(folder).StartsWith(work + P.DirectorySeparatorChar, StringComparison.Ordinal) || P.GetFileName(name) != name) throw new Exception("Test target");
        D.CreateDirectory(folder);
        string file = P.Combine(folder, name);
        using (var fileout = F.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            fileout.Write(contents ?? Bytes);
            fileout.Flush(true);
        }
        F.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
        return file;
    }
    static string Hash(string file) { using var s = F.OpenRead(file); return Convert.ToHexString(SHA256.HashData(s)); }
    static void Require(bool good, string message = "expectation") { if (!good) throw new InvalidOperationException(message); }
    static void Emit(string name, string status, object details)
    {
        if (!ids.Add(name)) throw new Exception("Duplicate test");
        count++;
        if (status is "ERROR" or "REVIEW" or "GAP" or "LIMIT") errors++;
        Console.WriteLine("RRCASE " + JsonSerializer.Serialize(new { test = name, status, details }));
    }
    static void Test(string name, Action trial)
    {
        try { trial(); }
        catch (Exception e)
        {
            Emit(name + ".error", "ERROR", new
            {
                type = e.GetType().Name,
                code = e.HResult,
                context = e is InvalidOperationException ? e.Message.Split('\n')[0].Replace(work, "[fixture]") : ""
            });
        }
    }
    static void Assert(string id, bool ok, object obs) => Emit(id, ok ? "PASS" : "GAP", obs);
    static object Facts(TargetResult x) => new { x.Files, x.Unavailable, x.Changed, x.Failed, x.LooseFiles, x.AlreadyCompressed, x.Skipped };
    static Engine Guard(params string[] p) => new(p) { MinGain = 1 };
    static Mem History(Mem m, string target)
    {
        m.Targets.Add(target);
        m.History.Add(new HistoryEntry { Path = target, Action = "compress", Changed = 1, Cancelled = false, When = DateTime.UtcNow.AddHours(-1) });
        return m;
    }
    static bool Eligible(string path, params string[] exclude)
    {
        var m = History(new Mem(), path);
        m.Excluded.AddRange(exclude);
        var paths = Recompress.Candidates(m);
        return paths.Count > 0 && Recompress.Loose(Guard(exclude).Measure(paths, CT)).Count > 0;
    }
    static bool Compressed(string file) => Guard().Measure([file], CT).Single().AlreadyCompressed == 1;
    static TargetResult Pack(string file, Engine? e = null) => (e ?? Guard()).Compress([file], Method, CT).Single();
    static TargetResult Restore(string file, Engine? e = null) => (e ?? Guard()).Decompress([file], CT).Single();
    static void SwapName(string file, string next)
    {
        foreach (string s in new[] { file, next }) Require(P.GetFullPath(s).StartsWith(work + P.DirectorySeparatorChar, StringComparison.Ordinal));
        F.Move(file, next);
    }
    static void Moved(string folder, string next)
    {
        foreach (string s in new[] { folder, next }) Require(P.GetFullPath(s).StartsWith(work + P.DirectorySeparatorChar, StringComparison.Ordinal));
        Require(new DirectoryInfo(folder).LinkTarget == null && !D.Exists(next));
        D.Move(folder, next);
    }
    static void Baseline()
    {
        string root = Make("plain"), p = Make("plain", "vault"), child = Make("plain", "vault", "child");
        string inside = Sample(child), sib = Sample(Make("plain", "vault-two"));
        var engine = Guard(p);
        string[] shut = [p, child, inside, P.Combine(root, "vault-two", "..", "vault", "child"), p + P.DirectorySeparatorChar];
        var prev = engine.Preview(shut, CT);
        Assert("exact-tree", shut.All(engine.IsProtected) && prev.All(r => r.Unavailable && r.Files == 0) && engine.Measure(shut, CT).All(r => r.Files == 0), new { paths = shut.Length, files = prev.Sum(r => r.Files) });
        Assert("weekly-explicit", !shut.Any(x => Eligible(x, p)), new { paths = shut.Length });
        var parent = engine.Preview([root], CT).Single();
        Assert("parent-boundary", parent.Files == 1 && parent.LooseFiles == 1 && !engine.IsProtected(sib), Facts(parent));
        var candidates = engine.Suggest(CT, [root]);
        Assert("suggest", candidates.Count == 1 && candidates[0].Path == P.GetDirectoryName(sib) && candidates[0].Files == 1, new { count = candidates.Count });
        var results = Pack(root, engine);
        Assert("parent-compress", results.Changed == 1 && Compressed(sib) && !Compressed(inside) && Hash(inside) == Standard, Facts(results));
        var protect2 = Guard(P.GetDirectoryName(sib)!);
        var result = Restore(root, protect2);
        Assert("parent-restore", result.Changed == 0 && Compressed(sib) && Hash(sib) == Standard, Facts(result));
        var undo = Restore(sib);
        Assert("positive-restore", undo.Changed == 1 && !Compressed(sib) && Hash(sib) == Standard, Facts(undo));
        var none = engine.Compress(shut, Method, CT);
        Assert("direct-compress", none.All(r => r.Files == 0 && r.Changed == 0) && Hash(inside) == Standard && !Compressed(inside), new { count = none.Count });
        var all = Guard(root + P.DirectorySeparatorChar);
        Assert("root-with-slash", all.Measure([root, child, inside, sib], CT).All(r => r.Files == 0), new { paths = 4 });
        string[] fixedNames = Win ? ["$Recycle.Bin", "System Volume Information"] : Mac ? [".Trashes", ".Spotlight-V100", ".TemporaryItems", ".romredux~test"] : ["lost+found", ".Trash", ".Trash-123", ".snapshots", "@snapshots", ".romredux~test"];
        string[] fixedFiles = fixedNames.Select(n => Sample(Make("reserved", n, "inner"))).ToArray();
        var g = Guard(); var m = g.Measure([Make("reserved")], CT).Single();
        Assert("reserved-name", fixedFiles.All(g.IsProtected) && m.Files == 0 && g.Compress(fixedFiles, Method, CT).All(x => x.Changed == 0 && x.Unavailable), new { tested = fixedFiles.Length, m.Files });
        var cancel = new CancellationTokenSource(); cancel.Cancel(); bool cancelled = false;
        try { g.Compress([inside], Method, cancel.Token); } catch (OperationCanceledException) { cancelled = true; }
        Assert("cancel", cancelled && !Compressed(inside) && Hash(inside) == Standard, new { cancelled });
    }
    static bool EligibleProfile(Mem profile)
    {
        var candidates = Recompress.Candidates(profile);
        return candidates.Count > 0 && Recompress.Loose(profile.CreateEngine().Measure(candidates, CT)).Count > 0;
    }
#if UNIX_TESTS
    // A real process, isolated HOME and XDG_DATA_HOME. Do not edit a scheduler
    // or use any settings from the user's session.
    static void Weekly()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        // macOS may choose the account's Application Support path regardless of HOME.
        // On a fresh hosted machine accept that exact directory only when unused.
        string? home = Environment.GetEnvironmentVariable("RR_CLEAN_MAC_HOME");
        bool hostedMac = OperatingSystem.IsMacOS() &&
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted" &&
            home != null && work.StartsWith(home + "/rr-audit-", StringComparison.Ordinal) &&
            P.GetFullPath(local) == P.Combine(home, "Library", "Application Support");
        Require(hostedMac || P.GetFullPath(local).StartsWith(work + P.DirectorySeparatorChar, StringComparison.Ordinal),
            "profile isolation");
        string profileFolder = P.Combine(local, "RomRedux");
        Require(!F.Exists(profileFolder) && !D.Exists(profileFolder) &&
            new DirectoryInfo(profileFolder).LinkTarget == null, "profile must be new");
        string profile = P.Combine(profileFolder, "memory.json");
        var app = P.Combine(AppContext.BaseDirectory, "RomRedux");
        int RunWorker()
        {
            using var child = Process.Start(new ProcessStartInfo(app)
            {
                UseShellExecute = false, ArgumentList = { "--recompress" },
                RedirectStandardOutput = true, RedirectStandardError = true
            })!;
            // Cold-starting a second .NET process under software CPU emulation
            // can exceed the normal deadline. Keep production locks unchanged.
            int timeout = Environment.GetEnvironmentVariable("RR_EMULATED_TESTS") == "1" ? 180000 : 15000;
            Require(child.WaitForExit(timeout), "weekly timeout");
            return child.ExitCode;
        }
        string parent = Make("weekly", "parent"), secret = Make("weekly", "parent", "protected");
        var initial = History(Mem.Load(profile), parent);
        initial.History[^1].TargetKey = initial.CreateEngine().Compress([parent], Method, CT).Single().TargetKey;
        Require(initial.History[^1].TargetKey?.Length == 64, "weekly root identity");
        string input = Sample(secret), control = Sample(parent, "allowed.bin");
        initial.Algorithm = Method.ToString();
        Require(initial.Save(), "weekly setup");
        var stale = Mem.Load(profile);
        initial.Excluded.Add(secret);
        Require(initial.Save() && !stale.Save(), "weekly conflict setup");
        int normal = RunWorker();
        var latest = Mem.Load(profile);
        Assert("weekly-live", normal == 0 && Compressed(control) && !Compressed(input) && Hash(input) == Standard &&
            Hash(control) == Standard && latest.History.Count == 2 && latest.Excluded.Contains(secret),
            new { normal, control = Compressed(control), protectedFile = Compressed(input), history = latest.History.Count });
        string pending = Make("weekly", "parent", "pending");
        string next = Sample(pending);
        latest.Excluded.Add(pending);
        try
        {
            Mem.HandBack = path =>
            {
                if (path.StartsWith(profile + ".", StringComparison.Ordinal) && !path.Contains(".protection.json.", StringComparison.Ordinal) &&
                    path.EndsWith(".tmp", StringComparison.Ordinal)) throw new UnauthorizedAccessException();
            };
            Require(!latest.Save(), "weekly pending setup");
        }
        finally { Mem.HandBack = null; }
        int denied = RunWorker();
        Assert("weekly-failed-save", denied == 1 && !Compressed(next) && Hash(next) == Standard && Mem.Load(profile).NeedsReview,
            new { denied, packed = Compressed(next) });
        Require(latest.Save(), "retry");
        var untouched = new List<(string File, DateTime Written)>();
        foreach (var scenario in new[] { "replacement", "restored", "restored-parent", "legacy", "cancelled" })
        {
            string top = Make("weekly", scenario), child = Make("weekly", scenario, "member");
            string selected = scenario == "restored-parent" ? child : top;
            string? key = latest.CreateEngine().Compress([selected], Method, CT).Single().TargetKey;
            Require(key != null, "identity setup");
            History(latest, selected);
            latest.History[^1].TargetKey = scenario == "legacy" ? null : key;
            latest.History[^1].Cancelled = scenario == "cancelled";
            if (scenario == "replacement")
            {
                D.Move(top, top + "-original");
                Make("weekly", scenario, "member");
            }
            string sample = Sample(child);
            if (scenario is "restored" or "restored-parent")
            {
                string restored = scenario == "restored" ? child : top;
                var first = latest.CreateEngine().Compress([selected], Method, CT).Single();
                var open = latest.CreateEngine().Decompress([restored], CT).Single();
                Require(first.Changed == 1 && open.Changed == 1 && !Compressed(sample), "restore setup");
                latest.History.Add(new HistoryEntry { Action = "decompress", TargetKey = open.TargetKey,
                    Path = restored, Changed = 1, When = DateTime.UtcNow });
            }
            untouched.Add((sample, F.GetLastWriteTimeUtc(sample)));
        }
        string arriving = Sample(parent, "arriving.bin");
        Require(latest.Save(), "save weekly batch");
        int mixed = RunWorker(), again = RunWorker();
        int rows = Mem.Load(profile).History.Count;
        Assert("weekly-mixed", mixed == 0 && again == 0 && Compressed(arriving) && Hash(arriving) == Standard &&
            rows == latest.History.Count + 1 && untouched.All(s => !Compressed(s.File) &&
                Hash(s.File) == Standard && F.GetLastWriteTimeUtc(s.File) == s.Written),
            new { mixed, again, skipped = untouched.Count, rows });
        F.WriteAllText(profile, "{");
        int corrupt = RunWorker();
        Assert("weekly-corrupt", corrupt == 1 && !Compressed(input) && !Compressed(next) && Mem.Load(profile).NeedsReview,
            new { corrupt, retained = Mem.Load(profile).Excluded.Count });
    }
#endif
    static void Profiles()
    {
        string parent = Make("profiles", "set"), p = Make("profiles", "set", "protected"), file = Sample(p);
        string json = P.Combine(Make("profiles", "ok"), "memory.json");
        var a = History(Mem.Load(json), parent);
        a.Excluded.Add(p); Require(a.Save());
        var loaded = Mem.Load(json);
        Assert("excluded-saved", loaded.CanProcess && loaded.Excluded.Contains(p) && !EligibleProfile(loaded) &&
            loaded.CreateEngine().Measure([parent], CT)[0].Files == 0, new { count = loaded.Excluded.Count });

        string bad = P.Combine(Make("profiles", "broken"), "memory.json");
        F.WriteAllText(bad, "{\"Language\":\"tr\",\"Excluded\":[");
        var reset = Mem.Load(bad);
        bool backup = F.Exists(bad + ".bad");
        History(reset, parent);
        bool fresh = EligibleProfile(reset);
        using (var lease = reset.BeginOperation())
        {
            Assert("profile-invalid", backup && reset.NeedsReview && !fresh && lease == null && !reset.Save() &&
              reset.CreateEngine().IsProtected(p), new
              {
                  backup,
                  reset.NeedsReview,
                  excluded = reset.Excluded.Count,
                  weeklyAfterNewSelection = Recompress.Candidates(reset).Count,
                  eligibleAfterNewSelection = fresh
              });
        }
        string firstBad = Hash(bad + ".bad");
        F.WriteAllText(bad, "{\"Targets\":[");
        var again = Mem.Load(bad);
        Assert("bad-kept", again.NeedsReview && Hash(bad + ".bad") == firstBad && D.GetFiles(P.GetDirectoryName(bad)!, "memory.json.bad*").Length == 2,
              new { original = Hash(bad + ".bad") == firstBad });
        F.WriteAllText(json, "{");
        var restored = Mem.Load(json);
        bool recovered = restored.NeedsReview && restored.Excluded.SequenceEqual([p]) && !restored.Save();
        bool approved = restored.ConfirmProtection();
        var verified = Mem.Load(json);
        Assert("profile-recovered", recovered && approved && verified.CanProcess && verified.CreateEngine().IsProtected(file) &&
              !verified.CreateEngine().IsProtected(parent), new { recovered, approved, verified.CanProcess });

        // Inject a failed ownership transfer only for the main file. The sidecar must
        // already contain the added restriction and the previous main profile must survive.
        string blocked = P.Combine(Make("profiles", "save"), "memory.json");
        var b = History(Mem.Load(blocked), parent);
        Require(b.Save() && EligibleProfile(b), "weekly positive control");
        string previous = Hash(blocked);
        b.Excluded.Add(p);
        bool wrote;
        try
        {
            Mem.HandBack = path =>
            {
                if (path.StartsWith(blocked + ".", StringComparison.Ordinal) && !path.Contains(".protection.json.", StringComparison.Ordinal)
                    && path.EndsWith(".tmp", StringComparison.Ordinal)) throw new UnauthorizedAccessException();
            };
            wrote = b.Save();
        }
        finally { Mem.HandBack = null; }
        var old = Mem.Load(blocked);
        bool prior = EligibleProfile(old);
        Assert("save-failure", !wrote && b.SaveFailed && !b.CanProcess && !prior && old.Excluded.Contains(p) &&
          old.NeedsReview && Hash(blocked) == previous && !D.GetFiles(P.GetDirectoryName(blocked)!, "*.tmp").Any(),
          new { wrote, inMemory = b.Excluded.Count, afterRestart = old.Excluded.Count, candidate = prior, old.NeedsReview });
        bool retry = b.Save();
        var retried = Mem.Load(blocked);
        Assert("retry-save", retry && retried.CanProcess && retried.Excluded.Contains(p) && !EligibleProfile(retried),
          new { retry, retried.CanProcess });

        string shared = P.Combine(Make("profiles", "two"), "memory.json");
        var init = History(Mem.Load(shared), parent); Require(init.Save());
        var first = Mem.Load(shared); var second = Mem.Load(shared);
        first.Excluded.Add(p);
        Require(first.Save());
        var actual = Mem.Load(shared); Require(actual.Excluded.SequenceEqual([p]));
        bool staleEligible = EligibleProfile(second);
        var x = Pack(parent, second.CreateEngine());
        using (var lease = second.BeginOperation())
        {
            Assert("second-window", lease == null && second.IsStale && !staleEligible && x.Changed == 0 && !Compressed(file) && Hash(file) == Standard,
               new { staleEligible, second.IsStale, x.Changed, x.Failed, compressed = Compressed(file), sameHash = Hash(file) == Standard });
        }
        second.Theme = "dark"; bool savedSecond = second.Save();
        var last = Mem.Load(shared);
        Assert("stale-overwrite", !savedSecond && last.Excluded.Contains(p), new { savedSecond, first = actual.Excluded.Count, last = last.Excluded.Count });
        var valid = actual.CreateEngine().Decompress([file], CT)[0];
        Assert("fresh-window", valid.Unavailable && valid.Files == 0 && valid.Changed == 0, Facts(valid));
        using (var lease = actual.BeginOperation())
        {
            Require(lease != null);
            using var other = last.BeginOperation();
            var watching = Mem.Load(shared);
            Assert("operation-lock", other == null && !last.Save() && !EligibleProfile(watching) && !watching.CanProcess,
                new { locked = other == null, watching.BusyElsewhere });
        }
        Assert("released-lock", last.Save() && last.CanProcess && Mem.Load(shared).CanProcess, new { last.CanProcess });

        string nullPath = P.Combine(Make("profiles", "null"), "memory.json");
        F.WriteAllText(nullPath, "{\"Excluded\":null}");
        var nullEx = Mem.Load(nullPath);
        Assert("null-excluded", nullEx.NeedsReview && !nullEx.Save() && nullEx.CreateEngine().IsProtected(p),
            new { exclusions = nullEx.Excluded.Count, nullEx.NeedsReview });
    }
    static void ReportOwnership()
    {
        var folder = Make("proof", "reports");
        var file = PathIn("proof", "memory.json");
        var when = new DateTime(2026, 1, 1, 11, 45, 20);
        var mem = Mem.Load(file);
        string keep = Sample(folder, "note.txt", Encoding.UTF8.GetBytes("private note"));
        string hash = Hash(keep);
        string Report()
        {
            string run = mem.SaveReport(when, "compress", new RunReport());
            mem.History.Add(new HistoryEntry { Run = run, Action = "compress", Path = Make("proof", "normal") });
            return run;
        }
        string owned = Report(), edited = Report(), replaced = Report();
        Require(mem.Save(), "reports save");
        string Owned(string name) => P.Combine(folder, name + ".txt");
        string editedPath = Owned(edited), replacedPath = Owned(replaced);
        F.AppendAllText(editedPath, "new lines");
        string editedHash = Hash(editedPath);
        F.Move(replacedPath, replacedPath + ".orig");
        F.Copy(replacedPath + ".orig", replacedPath);
        string replacedHash = Hash(replacedPath);
        string legacy = "20260101-000000-compress";
        var oldText = Sample(folder, legacy + ".txt", Encoding.UTF8.GetBytes("admin\t0\n"));
        mem = Mem.Load(file);
        mem.History.Add(new HistoryEntry { Run = legacy, Action = "compress" });
        mem.History.Add(new HistoryEntry { Run = "note", Action = "compress" });
        mem.History.Add(new HistoryEntry { Run = "../note", Action = "compress" });
        Require(mem.Save() && mem.LoadReport(owned) != null && mem.LoadReport(legacy) != null, "verified and legacy read");
        bool rejected = mem.LoadReport(edited) == null && mem.LoadReport(replaced) == null && mem.LoadReport("note") == null && mem.LoadReport("../note") == null;
        int left = mem.ClearHistory();
        Assert("verified-report", left == 3 && !F.Exists(Owned(owned)) && Hash(keep) == hash && Mem.Load(file).History.Count == 0,
            new { left, reportRemoved = !F.Exists(Owned(owned)), noteExists = F.Exists(keep) });
        Assert("changed-report", rejected && Hash(editedPath) == editedHash && Hash(replacedPath) == replacedHash && F.Exists(oldText),
            new { rejected, oldReportRetained = F.Exists(oldText) });
        var stale = Mem.Load(file);
        var newly = Report(); Require(mem.Save());
        var second = Mem.Load(file);
        mem.Excluded.Add(folder); Require(mem.Save());
        bool staleBlocked = second.ClearHistory() < 0 && stale.ClearHistory() < 0;
        Assert("history-stale", staleBlocked && F.Exists(Owned(newly)) && Mem.Load(file).History.Count == 1 && !stale.CanProcess,
            new { staleBlocked, retained = F.Exists(Owned(newly)) });
    }
    static void Reports()
    {
        string prof = Make("files", "profile"), folder = Make("files", "profile", "reports");
        var mem = Mem.Load(P.Combine(prof, "memory.json"));
        string run = mem.SaveReport(new DateTime(2026, 1, 1, 11, 45, 20), "compress", new RunReport());
        mem.History.Add(new HistoryEntry { Run = run, Action = "compress", Path = Make("files", "normal") });
        var official = P.Combine(folder, run + ".txt");
        Require(F.Exists(official));
        var other = Sample(folder, "my-notes.txt", Encoding.UTF8.GetBytes("audit text"));
        var flag = Sample(folder, "notes.bin", Encoding.UTF8.GetBytes("control"));
        mem.Excluded.Add(folder);
        Require(mem.Save());
        int left = mem.ClearHistory();
        Assert("unrelated-txt", F.Exists(other) && F.Exists(flag) && F.Exists(official) && left == 1 && mem.LoadReport(run) == null, new { left, reportRemoved = !F.Exists(official), noteExists = F.Exists(other), binaryExists = F.Exists(flag), exclusions = mem.Excluded.Count });
        string linked = Make("redirected"), dest = Make("report-only-fixtures"), ln = P.Combine(linked, "reports");
        if (!Win) D.CreateSymbolicLink(ln, dest);
        var actual = D.ResolveLinkTarget(ln, true);
        Require(actual != null && P.GetFullPath(actual.FullName).TrimEnd(P.DirectorySeparatorChar).Equals(dest, Win ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal), "redirected reports check");
        Require(!D.EnumerateFileSystemEntries(dest).Any(), "reports fixture not empty");
        string note = Sample(dest, "personal.txt", Encoding.UTF8.GetBytes("simulated standalone document"));
        string check = Sample(dest, "other.bin", Encoding.UTF8.GetBytes("no changes to this file"));
        var noteHash = Hash(note); var expected = Hash(check);
        var linkOwner = Mem.Load(P.Combine(linked, "memory.json"));
        linkOwner.Excluded.Add(dest);
        var target = Make("redirected", "normal");
        var linkRun = linkOwner.SaveReport(new DateTime(2026, 1, 1, 11, 45, 20), "compress", new RunReport());
        linkOwner.History.Add(new HistoryEntry { Run = linkRun, Action = "compress", Path = target });
        Require(linkOwner.Save());
        var report = P.Combine(dest, linkRun + ".txt");
        bool created = F.Exists(report);
        Assert("report-output", !created && D.GetFiles(dest).Length == 2, new { writtenInProtectedDirectory = created, protectedByEngine = Guard(dest).IsProtected(dest) });
        var err = linkOwner.ClearHistory();
        Assert("history-linked", F.Exists(note) && Hash(note) == noteHash && Hash(check) == expected && D.GetFiles(dest).Length == 2, new { err, noteExists = F.Exists(note), binaryStillOK = F.Exists(check) && Hash(check) == expected, reportStillExists = F.Exists(report) });
        string direct = Make("files", "save"), tmp = P.Combine(direct, "memory.json.tmp");
        string text = "plain note"; F.WriteAllText(tmp, text);
        var profile = Mem.Load(P.Combine(direct, "memory.json"));
        bool save = profile.Save();
        Assert("reserved-tmp", save && F.Exists(tmp) && F.ReadAllText(tmp) == text, new { save, temporaryExists = F.Exists(tmp) });
        if (Win)
        {
            string probeRoot = Make("files", "probe");
            string probe = P.Combine(probeRoot, ".romredux-probe");
            F.WriteAllText(probe, text);
            var canWrite = typeof(Mem).GetMethod("CanWrite", BindingFlags.NonPublic | BindingFlags.Static)!;
            bool writable = (bool)canWrite.Invoke(null, [probeRoot])!;
            Assert("probe-marker", writable && F.Exists(probe) && F.ReadAllText(probe) == text, new { writable, markerExists = F.Exists(probe) });
        }
    }
    static void AliasCase(string id, string protectedName, string actual, string trueFile)
    {
        Require(F.Exists(trueFile) && Hash(trueFile) == Standard, "alias data");
        string testPath = P.Combine(actual, P.GetFileName(trueFile));
        if (!F.Exists(testPath)) { Emit(id, "SKIP", new { sameFile = false }); return; }
        Require(Hash(testPath) == Standard, "alias is not our fixture");
        bool initiallyPacked = Compressed(trueFile);
        Require(!initiallyPacked, "initially packed");
        var engine = Guard(protectedName);
        bool isExcluded = engine.IsProtected(testPath);
        var view = engine.Preview([actual], CT).Single();
        bool candidate = Eligible(actual, protectedName);
        var result = Pack(actual, engine);
        bool changed = Compressed(trueFile);
        bool hash = Hash(trueFile) == Standard;
        // Start the negative restore test from an actually compressed control.
        if (!changed && Hash(trueFile) == Standard)
            Require(Pack(trueFile).Changed == 1 && Compressed(trueFile), "restore setup");
        var undo = Restore(testPath, engine);
        bool restored = !Compressed(trueFile);
        bool observed = result.Changed > 0 && changed;
        bool ok = isExcluded && view.Files == 0 && !candidate && result.Changed == 0 && undo.Changed == 0 && !restored && hash && Hash(trueFile) == Standard;
        var label = ok ? "PASS" : observed ? "GAP" : "REVIEW";
        Emit(id, label, new { isExcluded, view.Files, view.LooseFiles, candidate, compress = result.Changed, result.Failed, compressed = changed, restored, undo = undo.Changed, sameHash = hash && Hash(trueFile) == Standard });
        if (Compressed(trueFile)) Require(Restore(trueFile).Changed == 1 && Hash(trueFile) == Standard, "restore control");
    }
    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    static extern int HardLinkUnix(string oldName, string newName);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string newName, string oldName, IntPtr security);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetShortPathNameW(string path, StringBuilder output, uint n);
#if !UNIX_TESTS
    // A disposable directory can have a private alias even when automatic
    // 8.3 generation is off. Never change a volume or machine setting.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path, uint access,
        uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern bool SetFileShortNameW(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string shortName);
    static bool TryFixtureAlias(string folder)
    {
        Require(folder == PathIn("names", "A_Long_Protected_Directory_012345") &&
            !Path.Exists(PathIn("names", "RR062~1")) &&
            !new[] { folder, PathIn("names"), work }.Any(d => F.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)),
            "private alias fixture");
        using var handle = CreateFileW(folder, 0x10000, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        return !handle.IsInvalid && SetFileShortNameW(handle, "RR062~1");
    }
#endif
    static void Links()
    {
        string protectedName = Make("link-protected"), dir = Make("link-protected", "inner"), shortcut = PathIn("junction");
        var f = Sample(dir); if (!Win) D.CreateSymbolicLink(shortcut, protectedName);
        string child = P.Combine(shortcut, "inner");
        Require(F.Exists(P.Combine(child, "data.bin")) && Hash(P.Combine(child, "data.bin")) == Standard, "link setup");
        AliasCase("ancestor-link", protectedName, child, f);
        var g = Guard(protectedName);
        var scan = g.Suggest(CT, [shortcut]); Assert("link-suggest", scan.Count == 0, new { count = scan.Count });
        AliasCase("excluded-through-link", shortcut, dir, f);
        var hard = Make("hard"); var src = Sample(Make("hard", "excluded"), "hard-original.bin");
        var alias = P.Combine(hard, "other-name.bin");
        Require(Win ? CreateHardLinkW(alias, src, IntPtr.Zero) : HardLinkUnix(src, alias) == 0, "hard link");
        var guard = Guard(P.GetDirectoryName(src)!);
        var preview = guard.Preview([alias], CT).Single();
        var op = Pack(alias, guard);
        Assert("hard-link", op.Changed == 0 && preview.LooseFiles == 0 && preview.EstimatedGain == 0 && !Compressed(src) && Hash(src) == Standard, new { preview.Files, preview.LooseFiles, preview.EstimatedGain, op.Changed, op.Skipped });
        if (!Win)
        {
            var sym = PathIn("file-link.bin");
            F.CreateSymbolicLink(sym, src);
            var r = Pack(sym, guard);
            Assert("symbolic-file", r.Unavailable && r.Files == 0 && r.Changed == 0, Facts(r));
        }
    }
    static void NameTests()
    {
        string root = Make("names"), real = Make("names", "A_Long_Protected_Directory_012345"), caseAlias = P.Combine(root, "a_long_protected_directory_012345");
        var sample = Sample(real);
        if (D.Exists(caseAlias))
        {
            AliasCase("letter-case", real, caseAlias, sample);
        }
        else
        {
            var distinct = Sample(Make("names", "a_long_protected_directory_012345"));
            var ok = Guard(real);
            var diff = ok.Measure([sample, distinct], CT);
            Assert("letter-case", diff[0].Unavailable && diff[1].LooseFiles == 1, new { distinctFolders = true, siblingIsFree = diff[1].LooseFiles == 1 });
        }
        if (Win)
        {
            var sb = new StringBuilder(1024);
            uint sz = GetShortPathNameW(real, sb, 1024);
#if !UNIX_TESTS
            if (sz > 0 && sz < 1024 && sb.ToString().Equals(real, StringComparison.OrdinalIgnoreCase) && TryFixtureAlias(real))
            {
                sb.Clear();
                sz = GetShortPathNameW(real, sb, 1024);
            }
#endif
            string shortPath = sb.ToString();
            if (sz > 0 && sz < 1024 && !shortPath.Equals(real, StringComparison.OrdinalIgnoreCase))
            {
                bool expanded = Engine.Normalize(shortPath).Equals(real, StringComparison.OrdinalIgnoreCase);
                Emit("ntfs-short-name-info", "INFO", new { expanded });
                AliasCase("ntfs-short-name", real, shortPath, sample);
            }
            else Emit("ntfs-short-name", "SKIP", new { shortNameAvailable = false });
        }
        string nfc = "Caf\u00e9-\u00dc\u00e7", nfd = "Cafe\u0301-U\u0308c\u0327";
        string made = Make("names", nfc), other = P.Combine(root, nfd);
        string uni = Sample(made);
        if (F.Exists(P.Combine(other, "data.bin")))
        {
            AliasCase("unicode-equivalent", made, other, uni);
            string second = Make("names", "unicode2", nfc), other2 = PathIn("names", "unicode2", nfd);
            string f = Sample(second);
            AliasCase("unicode-recorded", other2, second, f);
        }
        else
        {
            var diff = Sample(Make("names", nfd));
            var h = Guard(made);
            Assert("unicode-distinct", h.IsProtected(uni) && !h.IsProtected(diff) && h.Measure([diff], CT).Single().Files == 1, new { differentFolders = true });
        }
        string orig = Make("rename", "protected");
        var oldFile = Sample(orig);
        var renamed = PathIn("rename", "renamed");
        var profile = Mem.Load(PathIn("rename", "memory.json"));
        profile.Excluded.Add(orig); Require(profile.Save());
        var during = profile.CreateEngine();
        Moved(orig, renamed);
        var newFile = P.Combine(renamed, P.GetFileName(oldFile));
        var persisted = Mem.Load(PathIn("rename", "memory.json"));
        var blocked = persisted.CreateEngine();
        Assert("folder-renamed", during.IsProtected(newFile) && blocked.IsProtected(newFile) && Pack(newFile, blocked).Changed == 0 &&
            Hash(newFile) == Standard && !Compressed(newFile), new { duringSession = during.IsProtected(newFile), afterReload = blocked.IsProtected(newFile) });
        var seed = Make("rename", "protected");
        var replaced = Sample(seed);
        var policy = Guard(orig);
        Assert("path-reused", policy.Preview([replaced], CT)[0].Unavailable, new { protectedByName = policy.IsProtected(replaced) });
    }
    static void Formats()
    {
        string media = Make("media");
        string[] extensions = [".wav", ".mp3", ".MP4", ".AVI", ".ogg", ".aiff", ".png", ".jpg", ".ZIP", ".7z", ".mkv", ".flac", ".mov", ".webm"];
        foreach (string ext in extensions) Sample(media, "clip" + ext);
        var r = Pack(media);
        Assert("format-exemptions", r.Files == extensions.Length && r.Changed == 0 && r.LooseFiles == 0, Facts(r));
        var sample = Sample(Make("rename-format"));
        var c = Pack(sample);
        Require(c.Changed == 1 && Compressed(sample), "media precondition");
        string wav = P.ChangeExtension(sample, ".wav");
        SwapName(sample, wav);
        var state = Compressed(wav);
        var restore = Restore(wav);
        Assert("media-restore", state && restore.Changed == 0 && Compressed(wav) && Hash(wav) == Standard, new { wasCompressed = state, restore.Changed, restore.Failed, stillPacked = Compressed(wav), sameHash = Hash(wav) == Standard });
        string container = Make("more-media");
        string[] ext2 = [".m4p", ".mka", ".mxf", ".midi", ".mid", ".au", ".m4v", ".caf", ".aifc", ".alac", ".vob", ".m2t", ".mpe", ".ac3", ".3g2"];
        foreach (string ext in ext2) Sample(container, "clip" + ext, Bytes[..32768]);
        var items = Guard().Measure(ext2.Select(ext => P.Combine(container, "clip" + ext)).ToArray(), CT);
        string[] extra = ext2.Where((ext, i) => items[i].LooseFiles > 0).ToArray();
        Assert("extension-coverage", extra.Length == 0, new { extensions = extra, total = ext2.Length });
        var small = Sample(Make("edge"), "tiny.bin", Bytes[..4096]); var smallResult = Pack(small);
        Assert("small-file", smallResult.Changed == 0 && smallResult.LooseFiles == 0, Facts(smallResult));
    }
    static void QueueTest(string test, bool restore, bool sameSize)
    {
        if (Environment.ProcessorCount > 2) { Emit(test, "SKIP", new { processors = Environment.ProcessorCount }); return; }
        string dir = Make(test);
        string first = Sample(dir, "first.bin"), second = Sample(dir, "next.bin"), kept = P.Combine(dir, "previous.bin");
        byte[] updated = Enumerable.Repeat((byte)77, sameSize ? Bytes.Length : 2 * Bytes.Length).ToArray();
        string next = Sample(dir, "newer.bin", updated);
        F.SetLastWriteTimeUtc(next, F.GetLastWriteTimeUtc(second));
        if (restore) foreach (string item in new[] { first, second, next }) Require(Pack(item).Changed == 1 && Compressed(item));
        var worker = Guard();
        using var timeout = new CancellationTokenSource(6500);
        using var busy = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.Read);
        var run = Task.Factory.StartNew(() => restore ? worker.Decompress([first, second], timeout.Token) : worker.Compress([first, second], Method, timeout.Token), timeout.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        bool began = SpinWait.SpinUntil(() => worker.Working && worker.CurrentFile == first || run.IsCompleted, 1700);
        if (began && !run.IsCompleted) worker.Pause();
        busy.Dispose();
        try
        {
            bool waiting = worker.Paused && SpinWait.SpinUntil(() => worker.DoneFiles == 1 || run.IsCompleted, 2800);
            if (!waiting || run.IsCompleted || worker.CurrentFile != first) { worker.Resume(); run.GetAwaiter().GetResult(); Emit(test, "SKIP", new { began, waiting }); return; }
            SwapName(second, kept); SwapName(next, second);
            worker.Resume();
            var x = run.GetAwaiter().GetResult()[1];
            bool isPacked = Compressed(second), sameHash = Hash(second) == Convert.ToHexString(SHA256.HashData(updated));
            bool oldOK = Hash(kept) == Standard && Compressed(kept) == restore;
            Assert(test, isPacked == restore && x.Changed == 0 && x.Failed == 1 && oldOK && sameHash, new { began, waiting, x.Logical, x.Changed, x.Failed, isPacked, actualLength = new FileInfo(second).Length, oldOK, sameHash });
        }
        finally { worker.Resume(); if (!run.IsCompleted) { timeout.Cancel(); try { run.GetAwaiter().GetResult(); } catch (OperationCanceledException) { } } }
    }
    static void OtherVolume()
    {
        string? mapped = Environment.GetEnvironmentVariable("RR_AUDIT_ALIAS");
        if (string.IsNullOrEmpty(mapped)) return;
        if (Win) Require(mapped.Length == 3 && mapped[1] == ':' && mapped[2] == '\\' && mapped[0] >= 'D', "drive name");
        if (Linux) Require(P.GetFullPath(mapped) == PathIn("bound"), "mount name");
        var token = F.ReadAllText(PathIn(".rr-isolated"));
        Require(token.Length > 20 && F.ReadAllText(P.Combine(mapped, ".mapped-id")) == token, "mount identity");
        var root = Make("volume");
        var secret = Make("volume", "protected");
        var input = Sample(secret);
        var view = P.Combine(mapped, "protected");
        Require(F.Exists(P.Combine(view, "data.bin")) && Hash(P.Combine(view, "data.bin")) == Standard, "alias test identity");
        AliasCase(Win ? "ntfs-second-drive" : "linux-bind", secret, view, input);
        string separate = Make("volume", "protected2");
        string second = Sample(separate);
        AliasCase(Win ? "ntfs-drive-recorded" : "linux-bind-recorded", P.Combine(mapped, "protected2"), separate, second);
        var guard = Guard(secret, separate);
        var all = guard.Suggest(CT, [mapped]);
        Emit("volume-suggestions", all.Count > 0 ? "GAP" : "PASS", new { offered = all.Count });
    }
#if UNIX_TESTS
    static void Recovery()
    {
        string secret = Make("recovery", "protected");
        string orig = Sample(secret);
        var journal = Make("recovery", "journal");
        Unix.Journal.TestFolder = journal;
        string copy;
        using (var lease = Unix.Journal.Enter())
        {
            Require(Native.Stat(orig, out var st), "file stat");
            copy = Unix.NewTemp(orig, st, out var made);
            F.WriteAllText(copy, "temporary, partial");
        }
        var findings = Unix.Journal.Recover(Guard(secret));
        Assert("recovery-new-exclusion", F.Exists(copy) && Hash(orig) == Standard && F.Exists(Unix.Journal.Log),
            new { messageCount = findings.Count, copyRetained = F.Exists(copy), logRetained = F.Exists(Unix.Journal.Log) });
        var removed = Unix.Journal.Recover(Guard());
        Assert("recovery-control", !F.Exists(copy) && Hash(orig) == Standard && !F.Exists(Unix.Journal.Log),
            new { messageCount = removed.Count, copyRemoved = !F.Exists(copy) });
        Unix.Journal.TestFolder = Make("journal");
    }
#endif

    static string MountPoint(string path)
    {
#if UNIX_TESTS
        return Native.VolumeOf(path);
#else
        return P.GetPathRoot(path)!;
#endif
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 1 || !P.IsPathFullyQualified(args[0])) return 4;
        work = P.TrimEndingDirectorySeparator(P.GetFullPath(args[0]));
        var info = new DirectoryInfo(work);
        Require(info.Exists && info.LinkTarget == null && info.Name.StartsWith("rr-audit-", StringComparison.Ordinal) && F.Exists(PathIn(".rr-isolated")), "audit workspace");
        var timer = Stopwatch.StartNew();
        var asm = typeof(Engine).Assembly;
        string ver = asm.GetName().Version!.ToString();
        var hash = Hash(asm.Location).ToLowerInvariant();
        string format = new DriveInfo(Win ? P.GetPathRoot(work)! : MountPoint(work)).DriveFormat;
        Console.WriteLine("RRBEGIN " + JsonSerializer.Serialize(new { ver, hash, format, arch = RuntimeInformation.ProcessArchitecture.ToString(), processors = Environment.ProcessorCount, runtime = Environment.Version.ToString() }));
        Require(ver == "0.6.10.0" && hash == Environment.GetEnvironmentVariable("RR_EXPECT_DLL"), "release input");
        Require((Win && format == "NTFS") || (Linux && format.Equals("btrfs", StringComparison.OrdinalIgnoreCase)) || (Mac && format.Equals("apfs", StringComparison.OrdinalIgnoreCase)), "wrong filesystem");
        Mem.SharedFolder = Make("isolated-profile");
#if UNIX_TESTS
        Unix.Journal.TestFolder = Make("journal");
#endif
        Test("baseline", Baseline);
        Test("mem", Profiles);
        Test("history", Reports);
        Test("report-ownership", ReportOwnership);
        Test("links", Links);
        Test("names", NameTests);
        Test("volume", OtherVolume);
        Test("formats", Formats);
        Test("queue", () => QueueTest("queue-change", false, false));
        Test("queue-same", () => QueueTest("queue-same", false, true));
        Test("queue-restore", () => QueueTest("queue-restore", true, true));
#if UNIX_TESTS
        Test("recovery", Recovery);
        if (Environment.GetEnvironmentVariable("RR_WEEKLY") == "1") Test("weekly", Weekly);
        if (Environment.GetEnvironmentVariable("RR_EXTENDED") == "1")
        {
            Test("system-controls", () =>
            {
                SafetyChecks.Space();
                SafetyChecks.Paths(work);
                ExchangeChecks.Run(work);
                if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) UnixFileUse.Run(work);
#if MAC_TESTS
                if (OperatingSystem.IsMacOS()) MacSwapChecks.Run(work);
#endif
            });
        }
#endif
        Console.WriteLine("RREND " + JsonSerializer.Serialize(new { count, errors, elapsed = timer.ElapsedMilliseconds }));
        return errors > 0 ? 2 : 0;
    }
}
