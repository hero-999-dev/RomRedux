using System.Reflection;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RomRedux;

// No changes to the OS idle timer, the scheduler, the user's profile or folders.
// The real platform signal is read once. Only the test instance uses a fake clock.
static class IdleChecks
{
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    static int checks;
    static void Require(bool expected, string label)
    {
        if (!expected) throw new InvalidOperationException("Idle check failed: " + label);
        checks++;
    }
    static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
    static bool Packed(string path) => Native.Probe(path, new FileInfo(path).Length).Compressed;

    internal static void Run(string root)
    {
        if (!Path.IsPathFullyQualified(root) || Path.Exists(root)) throw new IOException("Supply a new test folder.");
        Directory.CreateDirectory(root);
        Memory.SharedFolder = Path.Combine(root, "profile");
#if UNIX_TESTS
        Unix.Journal.TestFolder = Path.Combine(root, "journal");
#endif
        string profile = Path.Combine(Memory.SharedFolder, "memory.json");
        L.Use("tr");
        var offers = Exercise(root, profile).GetAwaiter().GetResult();
        int scenarios = checks;
        Layout(profile, offers);
        Console.WriteLine($"Idle savings passed. {scenarios} behavior checks, {checks - scenarios} UI checks.");
    }

    static async Task<IReadOnlyList<IdleOffer>> Exercise(string root, string profile)
    {
        TimeSpan? actual = await SessionIdle.ReadAsync();
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            Require(actual is { TotalSeconds: >= 0 }, "native session idle counter");
        Console.WriteLine($"Session idle signal available: {actual.HasValue}");
        var clock = new Clock();
        var active = TimeSpan.Zero;
        TimeSpan? signal = active;
        int probes = 0, started = 0, finished = 0;
        bool busy = false;
        var idle = new IdleSavings(clock, () => { probes++; return Task.FromResult(signal); });
        void SetBusy(bool on)
        {
            Require(busy != on && idle.Checking == on, "balanced session state");
            busy = on;
            if (on) started++; else finished++;
        }
        bool Free() => !busy;
        var memory = Memory.Load(profile);
        Require(memory.SuggestWhenIdle && !memory.MeasureOnStartup, "independent new settings");
        Require(!await idle.CheckAsync(memory, Free, SetBusy) && probes == 0, "empty profile has no probes");
        var method = OperatingSystem.IsLinux() ? Algorithm.Zstd :
            OperatingSystem.IsMacOS() ? Algorithm.Lzfse : Algorithm.Lzx;
        var before = DateTime.UtcNow.AddDays(-2);
        var data = Enumerable.Range(0, 4 << 20).Select(n => (byte)(n % 41 + 32)).ToArray();
        string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        string a = Folder("Games & Tools"), b = Folder("Projects"), c = Folder("Plain");
        string sub = Directory.CreateDirectory(Path.Combine(a, "Nested")).FullName;
        string excluded = Directory.CreateDirectory(Path.Combine(a, "Private")).FullName;
        string New(string parent, string name)
        {
            string path = Path.Combine(parent, name);
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(data);
                stream.Flush(true);
            }
            File.SetLastWriteTimeUtc(path, before);
            return path;
        }
        string one = New(sub, "one.bin"), two = New(b, "two.bin"), other = New(c, "other.bin");
        string secret = New(excluded, "safe.bin"), original = Hash(one), hidden = Hash(secret);
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(Path.Combine(sub, "alias"), excluded);
            File.CreateSymbolicLink(Path.Combine(sub, "alias.bin"), secret);
        }
        memory.Targets.AddRange([a, b, c, excluded]);
        memory.Excluded.Add(excluded);
        Require(memory.Save(), "isolated saved profile");
        using (var lease = memory.BeginOperation() ?? throw new Exception("seed lock"))
        {
            var engine = memory.CreateEngine();
            var seeded = engine.Compress([a, b, c], method, default);
            foreach (var r in seeded)
            {
                Require(!r.Unavailable && r.Changed == 1 && r.Files == 1 && r.Failed == 0,
                    "seed one compressed file per folder " + string.Join(", ", r.Failures.Select(e => e.Reason)));
                memory.History.Add(new HistoryEntry
                {
                    Path = r.Path, When = DateTime.Now.AddMinutes(-1), Action = "compress",
                    Before = r.DiskBefore, After = r.DiskAfter, LogicalBytes = r.Logical,
                    Scope = r.Scope, Files = r.Files, Changed = r.Changed, PackedFiles = r.PackedAfter(true),
                });
            }
            Require(memory.Save() && Packed(one) && Packed(two) && Packed(other) && !Packed(secret), "file protection during seed");
        }
        memory = Memory.Load(profile);
        var baseline = IdleOffer.Baselines(memory);
        Require(baseline.Count == 3 && !baseline.ContainsKey(excluded), "live baselines");
        var saved = Hash(profile);
        var protection = Hash(profile + ".protection.json");
        List<IdleOffer> Inspect()
        {
            using var lease = memory.BeginOperation() ?? throw new Exception("inspection lock");
            return IdleOffer.Find(memory.CreateEngine(), IdleOffer.Baselines(memory), default);
        }
        Require(Inspect().Count == 0 && Hash(one) == original && Packed(one), "read-only check retains compression");
        string added = New(c, "new.bin");
        Require(Inspect().Count == 0, "new data alone is not lost compression");
        File.Move(other, Path.Combine(root, "saved.bin"));
        File.Move(added, Path.Combine(root, "new.bin"));
        Require(Inspect().Count == 0, "deleting a compressed file alone");
        void ReplacePlain(string file)
        {
            string fresh = New(root, Guid.NewGuid().ToString("N") + ".bin");
            File.Move(fresh, file, overwrite: true);
        }
        // The compressed file went elsewhere and one that no method makes smaller took its place.
        string away = Path.Combine(Folder("Elsewhere"), "away.bin");
        File.Move(two, away);
        var noise = new byte[data.Length];
        new Random(7).NextBytes(noise);
        File.WriteAllBytes(two, noise);
        Require(Inspect().Count == 0 && Packed(away), "nothing is offered where nothing can be regained");
        string extra = New(b, "extra.bin");
        var part = Inspect().Single();
        Require(part.Path == b && part.Gain > data.Length / 4 && part.Gain <= data.Length && part.Candidates == 2 &&
            IdleSavings.NoticeOf([part]) == L.F("{0:N0} klasörde sıkıştırma kazancı azaldı. Yeniden sıkıştırınca yaklaşık {1} kazanabilirsin.", 1, Fmt.Bytes(part.Gain!.Value)) &&
            part.Reason.EndsWith(L.F("yeniden sıkıştırınca ≈ {0} kazanılır", Fmt.Bytes(part.Gain.Value))), "only what can be regained is promised");
        File.Move(extra, Path.Combine(root, "extra.bin"));
        File.Delete(two);
        File.Move(away, two);
        Require(Inspect().Count == 0 && Packed(two), "back as it was");
        if (OperatingSystem.IsWindows())
        {
            using (File.Open(one, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            Require(!Packed(one) && Hash(one) == original, "writable WOF open with unchanged content");
        }
        else ReplacePlain(one);
        ReplacePlain(two);
        Require(!Packed(one) && !Packed(two), "plain replacement fixtures");
        var found = Inspect();
        Require(found.Count == 2 && found.All(o => o.Candidates == 1), "only affected folders");
        Require(found.All(o => o.Gain > data.Length / 2), "the regain is measured");
        Require(found.All(o => Native.PerFileSizes ? o.Loss is > 0 : o.Loss == null), "no invented Btrfs byte savings");
        // A game update: one file is written anew while a plain one leaves. The number of plain files stays the same.
        var listedNow = IdleOffer.Baselines(memory);
        var fuller = new Dictionary<string, IdleReference> { [b] = listedNow[b] with
            { Files = 2, Logical = listedNow[b].Logical + data.Length, Disk = listedNow[b].Disk + data.Length } };
        Require(IdleOffer.Find(memory.CreateEngine(), fuller, default).Single().Gain > data.Length / 2, "a plain file that left hides no loss");
        // The right-click menu calls this next to nothing, so it is not offered either.
        string small = Path.Combine(c, "small.bin");
        File.WriteAllBytes(small, data[..(512 << 10)]);
        Require(Inspect().All(o => o.Path != c), "next to nothing is not offered");
        File.Delete(small);
        if (OperatingSystem.IsWindows())
        {
            var unknown = new List<string>();
            using (File.Open(two, FileMode.Open, FileAccess.Read, FileShare.None))
                Require(IdleOffer.Find(memory.CreateEngine(), IdleOffer.Baselines(memory), default, unknown: unknown).All(o => o.Path != b) &&
                    unknown.SequenceEqual([b]), "files in use are looked at later, not offered");
            Require(Inspect().Count == 2, "offered once they can be read");
        }
        var first = found.Single(o => o.Path == a);
        Require(first.Stamp.Files == 1 && first.Stamp.Size == data.Length && !first.Reason.Contains("Private"), "exclude protected child");
        Require(found.All(o => o.Stamp.Files == 1), "links do not introduce candidates");
        Require(IdleOffer.StillListed(memory, [first]) && !IdleOffer.StillListed(memory, [first, first]), "unique current approvals");
        var h = memory.History.Single(e => e.Path == a);
        var invalid = new HistoryEntry { When = h.When, Path = a, Scope = h.Scope, Action = "decompress" };
        memory.History.Add(invalid);
        Require(!IdleOffer.Baselines(memory).ContainsKey(a), "last action was restore");
        invalid.Path = sub;
        Require(!IdleOffer.Baselines(memory).ContainsKey(a), "parent does not undo nested restore");
        memory.History.Remove(invalid);
        h.Cancelled = true;
        Require(!IdleOffer.Baselines(memory).ContainsKey(a), "cancelled baseline");
        h.Cancelled = false;
        h.Failed = 1;
        Require(!IdleOffer.Baselines(memory).ContainsKey(a), "incomplete baseline");
        h.Failed = 0;
        string? scope = h.Scope;
        h.Scope = null;
        Require(!IdleOffer.Baselines(memory).ContainsKey(a), "old unscoped baseline");
        h.Scope = scope;
        memory.Targets.Remove(a);
        Require(!IdleOffer.StillListed(memory, [first]) && Inspect().All(o => o.Path != a), "history-only paths never scanned");
        memory.Targets.Add(a);
        memory.Excluded.Add(sub);
        Require(Inspect().Count == 0, "changed protection scope");
        memory.Excluded.Remove(sub);
        Require(Inspect().Count == 2 && Hash(profile) == saved, "restored scope");

        signal = null;
        Require(!await idle.CheckAsync(memory, Free, SetBusy) && idle.SignalMissing && started == 0, "unknown signal");
        signal = IdleSavings.Quiet - TimeSpan.FromMilliseconds(1);
        clock.Now += TimeSpan.FromSeconds(31);
        Require(!await idle.CheckAsync(memory, Free, SetBusy) && !idle.SignalMissing && started == 0, "too early");
        signal = IdleSavings.Quiet;
        clock.Now += TimeSpan.FromSeconds(31);
        Require(!await idle.CheckAsync(memory, () => false, SetBusy) && started == 0, "busy window");
        memory.SuggestWhenIdle = false;
        Require(!await idle.CheckAsync(memory, Free, SetBusy) && started == 0, "disabled");
        memory.SuggestWhenIdle = true;
        using (var otherWindow = Memory.Load(profile).BeginOperation() ?? throw new Exception("competing lock"))
            Require(!await idle.CheckAsync(memory, Free, SetBusy) && memory.CanProcess && started == 0, "another writer");
        clock.Now += TimeSpan.FromSeconds(31);
        Require(await idle.CheckAsync(memory, Free, SetBusy) && idle.Offers.Count == 2 && started == finished, "automatic offer");
        int sampled = probes;
        Require(!await idle.CheckAsync(memory, Free, SetBusy) && probes == sampled, "cooldown avoids extra I/O");
        signal = active;
        Require(await idle.CheckAsync(memory, Free, SetBusy, review: true) && idle.Offers.Count == 2, "fresh manual review");
        Require(Hash(one) == original && !Packed(one) && !Packed(two) && Hash(secret) == hidden && !Packed(secret) &&
            Hash(profile) == saved && Hash(profile + ".protection.json") == protection &&
            !File.ReadAllText(profile).Contains("one.bin"), "no automatic write or per-file list");
        idle.Reset(postpone: true);
        signal = IdleSavings.Quiet;
        clock.Now += IdleSavings.Interval - TimeSpan.FromSeconds(1);
        Require(!await idle.CheckAsync(memory, Free, SetBusy) && idle.Offers.Count == 0, "postpone");
        clock.Now += TimeSpan.FromSeconds(1);
        Require(await idle.CheckAsync(memory, Free, SetBusy) && idle.Offers.Count == 2, "retry after interval");
        var interrupted = new IdleSavings(clock, () => Task.FromResult<TimeSpan?>(busy ? active : IdleSavings.Quiet));
        void Interrupt(bool on) => busy = on;
        Require(!await interrupted.CheckAsync(memory, Free, Interrupt) && !busy && interrupted.Offers.Count == 0, "activity resumes");
        interrupted.Reset();
        Require(!await interrupted.CheckAsync(memory, Free, on => { if (on) interrupted.Cancel(); }) &&
            !interrupted.Checking && interrupted.Offers.Count == 0, "cancel stays read-only");
        TestNumbers(first, Native.PerFileSizes);

        bool Refused(Memory owner, Engine engine, IReadOnlyList<IdleOffer> selection)
        {
            try { engine.CompressReviewed(owner, selection, method, default); }
            catch (InvalidOperationException e) when (e.Message == IdleOffer.Changed) { return true; }
            return false;
        }
        Require(Refused(memory, memory.CreateEngine(), found) && !Packed(one), "cannot approve without an active lease");
        using (var lease = memory.BeginOperation() ?? throw new Exception("edited list lock"))
        {
            var engine = memory.CreateEngine();
            memory.Targets.Remove(a);
            Require(Refused(memory, engine, found) && !Packed(one) && !Packed(two), "removed target cancels whole approval");
            memory.Targets.Add(a);
        }
        var tampered = Memory.Load(profile);
        using (var lease = tampered.BeginOperation() ?? throw new Exception("changed copy lock"))
        {
            var engine = tampered.CreateEngine();
            var copy = profile + ".protection.json";
            var originalCopy = File.ReadAllBytes(copy);
            try
            {
                File.AppendAllText(copy, " ");
                Require(Refused(tampered, engine, found) && tampered.IsStale && !Packed(one) && !Packed(two),
                    "changed protection copy invalidates the batch after confirmation");
            }
            finally { File.WriteAllBytes(copy, originalCopy); }
        }

        // A replacement with identical bytes and timestamps but a different identity
        // must invalidate the whole selection, before even the first target changes.
        ReplacePlain(two);
        using (var lease = memory.BeginOperation() ?? throw new Exception("stale lock"))
        {
            Require(Refused(memory, memory.CreateEngine(), found) && !Packed(one) && !Packed(two),
                "approval stamped against a fresh protected inventory");
        }
        var latest = Inspect().Single(o => o.Path == a);
        using (var lease = memory.BeginOperation() ?? throw new Exception("fresh lock"))
        {
            var result = memory.CreateEngine().CompressReviewed(memory, [latest], method, default);
            Require(result.Count == 1 && result[0].Changed == 1 && result[0].Failed == 0 &&
                Packed(one) && !Packed(two) && !Packed(secret), "approved folder only");
        }
        Require(Hash(one) == original && Hash(two) == original && Hash(secret) == hidden, "preserve all content");
        Require(Inspect().Single().Path == b, "fixed folder no longer offered");
        var stale = Memory.Load(profile);
        memory.SuggestWhenIdle = false;
        Require(memory.Save() && !Memory.Load(profile).SuggestWhenIdle, "opt-out survives restart");
        idle.Reset();
        Require(!await idle.CheckAsync(stale, Free, SetBusy) && stale.IsStale && !idle.Checking, "changed profile");
        memory.SuggestWhenIdle = true;
        Require(memory.Save(), "restore test preference");
#if !UNIX_TESTS
        await Watching(root, profile, clock, a, b, two, ReplacePlain);
#endif
        await LegacyProfile(root, a, one, excluded, secret, ReplacePlain);
        return found;
    }

#if !UNIX_TESTS
    // Changes of real folders, with a clock that is moved by hand.
    static async Task Watching(string root, string profile, Clock clock, string a, string b, string two, Action<string> replacePlain)
    {
        TimeSpan t = TimeSpan.Zero;
        static void Arrive() => Thread.Sleep(300); // the flag is set by the file system, a moment after the write
        string folder = Directory.CreateDirectory(Path.Combine(root, "Watched", "Deep")).Parent!.FullName;
        string file = Path.Combine(folder, "Deep", "x.bin");
        File.WriteAllText(file, "1");
        Arrive();
        using (var watch = new FolderWatch(() => t))
        {
            KeyValuePair<string, string>[] Key(string key) => [new(folder, key)];
            // One write can reach the flag in two steps; the second is taken in at the same moment here.
            void Settled() { for (int i = 0; i < 3; i++) { Arrive(); watch.Due(); } }
            watch.Use([.. Key("1"), new(Path.Combine(root, "missing"), "1")]);
            Require(watch.Count == 1 && watch.Due().Count == 0, "only a folder that is there is watched");
            _ = File.ReadAllText(file);
            Arrive();
            t += FolderWatch.Rest;
            Require(watch.Due().Count == 0, "reading is no change");
            File.AppendAllText(file, "2");
            Settled();
            Require(watch.Due().Count == 0, "a folder is left alone while it changes");
            t += FolderWatch.Settle - TimeSpan.FromSeconds(1);
            Require(watch.Due().Count == 0, "not yet at rest");
            t += TimeSpan.FromSeconds(1);
            Require(watch.Due().SequenceEqual([folder]) && watch.Due().Count == 1, "a change below is noticed and kept until looked at");
            watch.Done([folder]);
            File.AppendAllText(file, "3");
            Settled();
            Require(watch.Due().Count == 0, "a new change");
            t += FolderWatch.Settle;
            Require(watch.Due().Count == 0, "no folder is looked at twice within the hour");
            t += FolderWatch.Rest;
            Require(watch.Due().Count == 1, "looked at again later");
            watch.Use(Key("1"));
            Require(watch.Due().Count == 1, "the same list keeps what was noticed");
            watch.Done([folder], [folder.ToUpperInvariant()]);
            t += FolderWatch.Rest - TimeSpan.FromSeconds(1);
            Require(watch.Due().Count == 0, "a folder in use is left alone for an hour");
            t += TimeSpan.FromSeconds(1);
            Require(watch.Due().Count == 1, "then it is looked at again without a new change");
            DateTime since = watch.State.Single().SinceUtc;
            watch.Use(Key("2"));
            t += FolderWatch.Rest;
            Require(watch.Count == 1 && watch.Due().Count == 0 && watch.State.Single().SinceUtc == since, "a new compression starts afresh, its watching goes on");
            for (int i = 0; i < 7; i++)
            {
                File.AppendAllText(file, "4");
                Settled();
                Require(watch.Due().Count == (i == 6 ? 1 : 0), "a folder that never rests is looked at after an hour");
                t += TimeSpan.FromMinutes(i == 5 ? 11 : 9.9);
            }
            DateTime? looked = null;
            string? Behind() => watch.Behind(_ => looked, _ => true);
            watch.Done([folder]);
            Require(Behind() == folder && watch.Behind(_ => null, _ => false) == null, "a folder nobody has looked at comes up");
            watch.Looked(folder, read: false);
            Require(Behind() == null && watch.State.Single().Unreadable, "one that cannot be read is left alone for an hour");
            t += FolderWatch.Rest;
            Require(Behind() == folder, "then it is tried again");
            looked = DateTime.UtcNow;
            watch.Looked(folder, read: true);
            Require(Behind() == null && !watch.State.Single().Unreadable, "up to date");
            looked = watch.State.Single().SinceUtc - TimeSpan.FromSeconds(1);
            Require(Behind() == folder, "figures from before the watching began");
            looked = DateTime.UtcNow;
            File.AppendAllText(file, "5");
            Settled();
            Require(Behind() == null, "a fresh change waits until it rests");
            watch.Done([folder]);
            watch.Mark(folder);
            Require(watch.Due().SequenceEqual([folder]), "a marked folder is due at once");
            watch.Done([folder]);
            using (var plugged = new FolderWatch(() => t, _ => true))
            {
                plugged.Use([new(folder, "key")]);
                Require(plugged.Count == 0, "an external drive is not held");
            }
            Require(new uint[] { 4, 7, 12 }.All(Native.IsExternalBus) && !new uint[] { 0, 3, 8, 11, 17 }.Any(Native.IsExternalBus), "which drives are external");
            string moved = folder + " gone";
            Directory.Move(folder, moved); // possible although it is watched
            watch.Use([]);
            Require(watch.Count == 0, "nothing left to watch");
        }

        var memory = Memory.Load(profile);
        (memory.SuggestWhenIdle, memory.WatchFolders) = (false, false);
        Require(memory.Save() && !Memory.Load(profile).WatchFolders, "watching is off until asked for");
        TimeSpan quiet = IdleSavings.ShortQuiet - TimeSpan.FromSeconds(1);
        int probes = 0, found = 0;
        bool window = false;
        using var folders = new FolderWatch(() => t);
        var check = new BackgroundCheck(Memory.Load(profile),
            new IdleSavings(clock, () => { probes++; return Task.FromResult<TimeSpan?>(quiet); }), () => true, () => window, folders);
        check.Found += () => found++;
        async Task Look()
        {
            for (int i = 0; i < 3; i++) { Arrive(); folders.Due(); }
            t += FolderWatch.Rest;
            clock.Now += TimeSpan.FromSeconds(31);
            int before = probes;
            Require(check.Beat(), "the copy stays");
            for (int i = 0; i < 100 && (check.Looking || i < 5); i++) await Task.Delay(100);
            Require(!check.Looking && probes > before == memory.WatchFolders, "looked only when asked to");
        }
        replacePlain(two);
        await Look();
        Require(folders.Count == 0 && found == 0, "switched off, nothing is watched");
        memory.WatchFolders = true;
        Require(memory.Save(), "switch watching on");
        WatchRecord Seen() => WatchRecord.Read(Memory.Load(profile)) ?? throw new Exception("nothing written down");
        LastReview Answer() => new(Memory.Load(profile), memory.Targets);
        // One beat starts at most one look at a folder; this waits for its end.
        async Task Beat(BackgroundCheck copy)
        {
            Require(copy.Beat(), "the copy goes on");
            var took = System.Diagnostics.Stopwatch.StartNew(); // the look gets little time on a busy computer
            while (copy.Looking && took.Elapsed.TotalSeconds < 90) await Task.Delay(20);
            Require(!copy.Looking, "a small folder is read");
        }
        // The copy beside the clock holds this file; here the test plays that copy.
        var held = Background.Claim(profile) ?? throw new Exception("no claim");
        window = true;
        await Beat(check);
        Require(folders.Count == 3 && probes == 0 && Seen().Readings.Length == 0, "a new setting is followed without a restart; an open window goes first");
        Require(Answer() is { Ready: false, Never: 3, Waiting: 3 } none && none.WatchLine.Contains(L.F("İlk tarama: {0:N0} / {1:N0} klasör.", 0, 3)), "the line tells how far the first scan is");
        window = false;
        await Beat(check);
        Require(Seen().Readings.Length == 1 && Answer() is { Ready: true, FullUtc: null, Waiting: 2 } part && part.Review().Rows.Count == 1, "one folder at a time, shown at once");
        Require(check.Beat() && check.Looking, "the next one");
        window = true;
        await Beat(check);
        int done = Seen().Readings.Length;
        await Beat(check);
        Require(done <= 2 && Seen().Readings.Length == done, "a window that opens stops it");
        var before = Seen();
        (before with { Folders = [.. before.Folders.Select(f => f with { SinceUtc = DateTime.UtcNow })] }).Write(Memory.Load(profile));
        Require(Answer() is { Waiting: 3 } half && half.WatchLine.Contains(L.F("İlk tarama: {0:N0} / {1:N0} klasör.", done, 3)) &&
            half.Status.Contains(L.F("{0:N0} klasör henüz kontrol edilmedi.", 3 - done)) && half.Status.Contains(L.F("İzlenmediği süre için {0:N0} klasöre yeniden bakılacak.", done)), "a restart halfway keeps what the first scan has done");
        before.Write(Memory.Load(profile));
        window = false;
        for (int i = 0; i < 4; i++) await Beat(check);
        Require(Seen().Readings.Length == 3 && Answer() is { Waiting: 0, Never: 0, Gaps: 0 } all && all.Review().Rows.Count == 3, "it goes on where it stopped, without a scan by hand");
        Require(folders.Due().SequenceEqual([b]) && found == 0, "what was lost before is due for a check");
        quiet = IdleSavings.ShortQuiet;
        await Look();
        Require(check.Offers.Single().Path == b && found == 1 && !Packed(two), "and reported once the user is away");
        IReadOnlyList<IdleOffer> Waits() => WaitingOffers.Read(Memory.Load(profile));
        Require(Waits().Single() == check.Offers.Single(), "the offer waits for the window");
        WaitingOffers.Postpone(Memory.Load(profile));
        Require(Waits().Count == 0, "put off, it is not shown");
        WaitingOffers.Keep(Memory.Load(profile), check.Offers, [b], []);
        Require(Waits().Count == 0, "the same offer stays put off");
        WaitingOffers.Keep(Memory.Load(profile), [], [b], [b]);
        WaitingOffers.Keep(Memory.Load(profile), [check.Offers.Single() with { Path = a, Baseline = IdleOffer.Baselines(Memory.Load(profile))[a] }], [a], []);
        Require(Waits().Select(o => o.Path).SequenceEqual([a, b]), "a new one brings them back; an unread folder keeps its offer");
        WaitingOffers.Keep(Memory.Load(profile), [], [a], []);
        Require(Waits().Single().Path == b, "a folder without a gain loses its offer");
        WaitingOffers.Keep(Memory.Load(profile), [check.Offers.Single() with { Baseline = check.Offers.Single().Baseline with { Key = new string('0', 64) } }], null, []);
        Require(Waits().Count == 0, "an offer for an older compression does not count");
        WaitingOffers.Keep(Memory.Load(profile), check.Offers, null, []);
        quiet = IdleSavings.ShortQuiet - TimeSpan.FromSeconds(1);
        string harmless = Path.Combine(a, "harmless.txt");
        File.WriteAllText(harmless, "1");
        await Look();
        Require(folders.Due().Count == 1 && found == 1, "the user is still there");
        Require(Seen().Process == Environment.ProcessId && Seen().Folders.Length == 3 &&
            Seen().Folders.Single(f => f.Path == a).NoticedUtc != null, "a change is written down at once");
        quiet = IdleSavings.ShortQuiet;
        await Look();
        Require(folders.Due().Count == 0 && check.Offers.Single().Path == b && found == 1, "a harmless change is no offer");
        replacePlain(two);
        await Look();
        Require(check.Offers.Single().Path == b && found == 1 && !Packed(two), "a changed folder is reported, not compressed");
        Require(Seen().Readings.Single(r => r.Path == b) is { LooseFiles: > 0 } reading && reading.Valid(DateTime.UtcNow), "what was measured is written down");
        Require(!File.ReadAllText(Path.Combine(Path.GetDirectoryName(profile)!, "watching.json")).Contains(Path.GetFileName(two)), "no file name is written down");
        replacePlain(two);
        t += FolderWatch.Rest;
        await Look();
        Require(check.Offers.Count == 1 && found == 1, "the same loss is reported once");
        check.Stop();
        held.Dispose();
        Require(folders.Count == 0, "the end lets go of the folders");
        Require(Waits().Single().Path == b, "the offer outlives the copy that found it");
        Require(Seen() is { Process: 0, Folders.Length: 0, Readings.Length: > 0 } && new LastReview(Memory.Load(profile), memory.Targets).State == RomRedux.Watching.Stopped,
            "afterwards nobody is said to watch");
        // The next start: what changed meanwhile is looked at again, later and without repeating the notice.
        using (Background.Claim(profile))
        using (var again = new FolderWatch(() => t))
        {
            var next = new BackgroundCheck(Memory.Load(profile), new IdleSavings(clock, () => Task.FromResult<TimeSpan?>(quiet)), () => true, () => window, again);
            next.Found += () => found++;
            await Beat(next);
            await Beat(next);
            Require(Answer() is { Waiting: 3, Never: 0, Ready: true } gap && gap.Status.Contains(L.F("İzlenmediği süre için {0:N0} klasöre yeniden bakılacak.", 3)), "not right after the start, and it says so");
            TimeSpan wait = BackgroundCheck.AfterStart;
            BackgroundCheck.AfterStart = TimeSpan.Zero;
            try { for (int i = 0; i < 4; i++) await Beat(next); }
            finally { BackgroundCheck.AfterStart = wait; }
            Require(Answer().Waiting == 0 && again.Due().Count == 0 && found == 1, "the gap closes by itself; an old loss is not reported again");
            next.Stop();
        }
        File.Delete(harmless);
        memory = Memory.Load(profile);
        (memory.SuggestWhenIdle, memory.WatchFolders) = (true, false);
        Require(memory.Save(), "restore the settings");
    }
#endif

    static async Task LegacyProfile(string root, string target, string file, string excluded, string secret,
        Action<string> replacePlain)
    {
        string profile = Path.Combine(root, "legacy", "memory.json");
        var m = Memory.Load(profile);
        m.Targets.Add(target);
        m.Excluded.Add(excluded);
        m.History.Add(new HistoryEntry { When = DateTime.Now.AddDays(-3), Path = target, Action = "compress",
            Before = 9000000, After = 4096, Files = 3, Changed = 1, Run = "legacy" });
        Require(m.Save() && Packed(file) && !Packed(secret), "legacy fixture");
        var idle = new IdleSavings(input: () => Task.FromResult<TimeSpan?>(IdleSavings.Quiet));
        Task<bool> Check() => idle.CheckAsync(m, () => true, _ => { });
        var profileHash = Hash(profile);
        var copyHash = Hash(profile + ".protection.json");
        Require(IdleOffer.Baselines(m).Count == 0, "legacy numbers alone do not prove a loss");
        Require(!await idle.CheckAsync(m, () => true, on => { if (on) idle.Cancel(); }) &&
            Hash(profile) == profileHash && IdleOffer.Baselines(m).Count == 0, "cancel leaves no partial reference");
        idle.Reset();
        Require(await Check() && idle.Offers.Count == 0 && Packed(file) && !Packed(secret), "first idle reading is not an offer");
        m = Memory.Load(profile);
        Require(m.History.Single() is { Scope: null, PackedFiles: null, LogicalBytes: null, Files: 3 } &&
            Hash(profile + ".protection.json") == copyHash && !File.ReadAllText(profile).Contains("one.bin"),
            "legacy report unchanged and no file names stored");
        var reference = IdleOffer.Baselines(m).Single().Value;
        Require(reference.Files == 1 && reference.PackedFiles == 1 && reference.Logical == new FileInfo(file).Length,
            "initial reading retained after relaunch");
        // A repeat that left a file undone is no new starting point: the reading before it stays.
        var undone = new HistoryEntry { Path = m.History[0].Path, Action = "compress", When = DateTime.UtcNow, Repeated = true,
            Failed = 1, Busy = 1, Files = 1, LogicalBytes = reference.Logical, PackedFiles = 0, After = reference.Logical };
        m.History.Add(undone);
        Require(IdleOffer.Baselines(m).Single().Value == reference, "an unfinished repeat is not a new baseline");
        undone.Failed = undone.Busy = 0;
        Require(!IdleOffer.Baselines(m).ContainsValue(reference), "a finished repeat replaces the baseline");
        m.History.Remove(undone);
        var stored = File.ReadAllText(profile);
        var json = System.Text.Json.Nodes.JsonNode.Parse(stored)!;
        json["Measurements"]!["Idle"]![0]!["Disk"] = 17;
        File.WriteAllText(profile, json.ToJsonString());
        var bad = Memory.Load(profile);
        Require(bad.CanProcess && IdleOffer.Baselines(bad).Count == 0 && bad.CreateEngine().IsProtected(secret),
            "corrupt optional idle summary rejected independently");
        File.WriteAllText(profile, stored);
        m = Memory.Load(profile);
        var before = Hash(profile);
        replacePlain(file);
        idle.Reset();
        Require(await Check() && idle.Offers.Single().Path == target && Hash(profile) == before && !Packed(file),
            "loss after legacy reference and no repeated profile writes");
        var offer = idle.Offers.Single();
        m.Excluded.Add(target);
        Require(m.Save() && IdleOffer.Baselines(m).Count == 0, "new protection invalidates passive reference");
        using (var lease = m.BeginOperation() ?? throw new Exception("legacy approval lock"))
        {
            bool blocked = false;
            try { m.CreateEngine().CompressReviewed(m, [offer], Algorithm.Lzx, default); }
            catch (InvalidOperationException e) { blocked = e.Message == IdleOffer.Changed; }
            Require(blocked && !Packed(file) && !Packed(secret), "protection added after offer blocks an old confirmation");
        }
        Require(!File.ReadAllText(profile).Contains(reference.Key), "invalid reference removed from profile");
    }

    static void TestNumbers(IdleOffer sample, bool reportsBytes)
    {
        const long GiB = 1L << 30;
        var h = sample.Baseline with { Logical = 30 * GiB, Disk = 10 * GiB, Files = 5, PackedFiles = 3 };
        var r = new TargetResult { Path = sample.Path, Scope = h.Scope, Files = 5, AlreadyCompressed = 2,
            Logical = 30 * GiB, DiskBefore = 30 * GiB, Loose = 24 * GiB, LooseFiles = 1, ReviewStamp = sample.Stamp };
        var lost = IdleOffer.From(r, h);
        Require(lost != null && (reportsBytes ? lost.Loss == 20 * GiB : lost.Loss == null), "20 GiB loss model");
        string loss = L.F("Sıkıştırma kazancı {0} → {1} ({2} azaldı) · {3:N0} dosya yeniden sıkıştırılabilir", Fmt.Bytes(20 * GiB), Fmt.Bytes(0), Fmt.Bytes(20 * GiB), 1);
        Require(lost!.Reason.EndsWith(loss) == reportsBytes, "the offer says what the saving was and is: " + lost.Reason);
        Require(IdleOffer.From(r, h) is { } a && IdleSavings.NoticeOf([a, a]) == (reportsBytes
            ? L.F("{0:N0} klasörde sıkıştırma kazancı toplam {1} azaldı.", 2, Fmt.Bytes(40 * GiB)) : L.F("{0:N0} klasörde sıkıştırma azalmış olabilir.", 2)) &&
            IdleSavings.NoticeOf([a, a with { Loss = null }]) == L.F("{0:N0} klasörde sıkıştırma azalmış olabilir.", 2), "the notice adds up known figures only");
        r.Files = 6;
        r.AlreadyCompressed = 3;
        r.Logical = 50 * GiB;
        Require(IdleOffer.From(r, h) == null, "20 GiB added with savings unchanged");
        r.Files = 4;
        r.AlreadyCompressed = 2;
        r.Logical = 23 * GiB;
        Require(IdleOffer.From(r, h) == null, "deleted compressed file with unrelated plain candidates");
        r.Activity = new FileActivity(0, 7 * GiB, 7 * GiB, 0);
        Require(IdleOffer.From(r, h) is { } rewritten && rewritten.Matches(new TargetResult { Path = r.Path, Scope = r.Scope, Files = r.Files,
            AlreadyCompressed = r.AlreadyCompressed, Logical = r.Logical, DiskBefore = r.DiskBefore, Loose = r.Loose, LooseFiles = r.LooseFiles,
            ReviewStamp = r.ReviewStamp }), "a rewritten file counts although a plain one left, and compressing it is not refused");
        r.Activity = null;
        r.Files = 5;
        r.ReviewStamp = null;
        Require(IdleOffer.From(r, h) == null, "unreliable inventory");
    }

    // Load the managed assembly taken from a Mac package on a .NET test host.
    // No target, user profile, macOS permission or disk operation is emulated.
    sealed class DialogApp : Application
    {
        public override void Initialize()
        {
            Styles.Add(new Avalonia.Themes.Fluent.FluentTheme { DensityStyle = Avalonia.Themes.Fluent.DensityStyle.Compact });
            ActualThemeVariantChanged += (_, _) => Look.Apply(ActualThemeVariant);
        }
    }

    internal static void MacPolicy()
    {
        const BindingFlags members = BindingFlags.Static | BindingFlags.NonPublic;
        var quartz = typeof(SessionIdle).GetMethod("CGEventSourceSecondsSinceLastEventType", members);
        Require(quartz?.GetCustomAttribute<System.Runtime.InteropServices.DllImportAttribute>()?.Value ==
            "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", "Mac CoreGraphics import");
        var converter = typeof(SessionIdle).GetMethod("FromQuartz", members)!;
        TimeSpan? Seconds(double value) => (TimeSpan?)converter.Invoke(null, [value]);
        Require(Seconds(1800) == IdleSavings.Quiet && Seconds(1799.9) < IdleSavings.Quiet && Seconds(0) == TimeSpan.Zero,
            "Mac idle threshold in seconds");
        foreach (var value in new[] { -1d, double.NaN, double.PositiveInfinity, double.MaxValue })
            Require(Seconds(value) == null, "invalid Mac timing fails closed");
        if (!OperatingSystem.IsMacOS())
            Require(SessionIdle.ReadAsync().GetAwaiter().GetResult() == null, "missing CoreGraphics disables checks");
        var now = DateTime.UtcNow;
        var h = new IdleReference(new string('A', 64), now.AddDays(-2), new string('B', 64), 1000, 100, 4, 3);
        const string folder = "/Example/Projects";
        var stamp = new Measurement(folder, new NodeId(42, 7), 11, now, 4, 1000, 300, 0, new string('C', 64));
        var r = new TargetResult { Path = folder, Scope = h.Scope, Files = 4, AlreadyCompressed = 2,
            Logical = 1000, DiskBefore = 300, Loose = 400, LooseFiles = 2, ReviewStamp = stamp };
        var offer = IdleOffer.From(r, h);
        Require(offer is { Loss: 200, Candidates: 2 } && offer.Matches(r), "Mac byte-based loss");
        // The driver can be running on Btrfs, where Native.PerFileSizes is
        // compiled as false. The package under test must report Mac bytes.
        TestNumbers(offer!, reportsBytes: true);
        r.ReviewStamp = stamp with { Root = new NodeId(42, 8) };
        Require(!offer!.Matches(r), "Mac replaced folder");
        r.ReviewStamp = stamp with { Fingerprint = new string('D', 64) };
        Require(!offer.Matches(r), "Mac changed contents");
        r.ReviewStamp = stamp;
        r.Scope = new string('D', 64);
        Require(IdleOffer.From(r, h) == null, "Mac changed protection");
        r.Scope = h.Scope;
        r.DiskBefore = 100;
        Require(IdleOffer.From(r, h) == null, "Mac unchanged savings");
        r.Unavailable = true;
        r.DiskBefore = 300;
        Require(IdleOffer.From(r, h) == null, "Mac unavailable target");
        int scenarios = checks;
        Layout(null, [offer]);
        Console.WriteLine($"Mac managed idle checks passed. {scenarios} behavior checks, {checks - scenarios} headless dialog checks.");
    }

    static void Layout(string? profile, IReadOnlyList<IdleOffer> offers)
    {
        var app = profile == null ? AppBuilder.Configure<DialogApp>() : AppBuilder.Configure<App>();
        app.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont().SetupWithoutStarting();
        Look.Apply(Application.Current!.ActualThemeVariant);
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var sample = Enumerable.Range(1, 25).Select(n => offers[0] with { Path = "Example " + n + " / " + new string('a', 92) }).ToList();
        foreach (var (language, _) in L.Languages)
        {
            Environment.SetEnvironmentVariable("ROMREDUX_LANG", language);
            L.Use(language);
            MainWindow? main = null;
            if (profile != null)
            {
                main = new MainWindow(profile) { Width = 860, Height = 580 };
                main.Show();
                var option = (CheckBox)typeof(MainWindow).GetField("idleOption", members)!.GetValue(main)!;
                var tabs = (TabControl)typeof(MainWindow).GetField("tabs", members)!.GetValue(main)!;
                tabs.SelectedIndex = 4;
                Dispatcher.UIThread.RunJobs();
                main.UpdateLayout();
                Require(option.IsChecked == true && option.IsEffectivelyVisible && option.Bounds.Width > 50, "history option " + language);
            }
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Application.Current!.RequestedThemeVariant = theme;
                var box = MainWindow.IdleDialog(sample, 430);
                box.Height = 325;
                box.Show();
                Dispatcher.UIThread.RunJobs();
                box.UpdateLayout();
                var checkboxes = box.GetVisualDescendants().OfType<CheckBox>().ToList();
                var buttons = box.GetVisualDescendants().OfType<Button>().ToList();
                var apply = buttons.Single(b => Equals(b.Content, L.T("Yeniden sıkıştır")));
                Require(checkboxes.Count == 25 && checkboxes.All(c => c.IsChecked != true) && !apply.IsEnabled &&
                    !apply.IsDefault && buttons.Any(b => b.IsCancel), "no implicit approval " + language);
                checkboxes[0].IsChecked = true;
                Require(apply.IsEnabled && apply.IsEffectivelyVisible && apply.Bounds.Width > 48, "explicit approval " + language);
                checkboxes[0].IsChecked = false;
                Require(!apply.IsEnabled && box.GetVisualDescendants().OfType<ScrollViewer>().Any(s =>
                    s.Viewport.Height > 65 && s.Extent.Height > s.Viewport.Height && s.Extent.Width <= s.Viewport.Width + 1),
                    "long list remains usable " + language);
                box.Close();
            }
            main?.Close();
        }
    }
}
