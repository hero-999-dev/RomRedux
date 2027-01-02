using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RomRedux;

/// <summary>
/// The copy that sits beside the clock without a window. It only looks, by the same rules as an open window,
/// and compresses nothing. The window is always a program of its own, with whatever rights the user gives it.
/// </summary>
internal static class Background
{
    internal const string Argument = "--background", ReviewArgument = "--review";

    internal static string Option => L.T("Arka planda çalış");
    internal static string Hint => L.T("Oturum açılınca RomRedux penceresiz başlar, X’e basınca da saatin yanındaki simgede açık kalır. Kendiliğinden sıkıştırmaz. Tamamen kapatmak için simgeye sağ tıklayıp “Çıkış”ı seç.");
    internal static string OpenText => L.T("RomRedux’u aç");
    internal static string QuitText => L.T("Çıkış");
    internal static string Failed => L.T("Arka planda çalışma ayarlanamadı:\n\n");

    /// <summary>
    /// Up to 0.7.5 there were two settings, one for the sign-in and one for closing the window. Either of them now means the
    /// one setting; only a start turned off in Windows' own list stays off. Watching needs the background copy, so without
    /// one it does not stay ticked. True when the memory has to be saved.
    /// </summary>
    internal static bool Unite(Memory memory, Func<bool> current, Func<bool> blocked, Func<string?> turnOn)
    {
        if (!memory.StayOpen && !memory.WatchFolders) return false;
        bool on = current();
        if (memory.StayOpen && !on && !blocked())
        {
            if (turnOn() != null) return false; // tried again at the next start
            on = true;
        }
        if (!memory.StayOpen && on) return false;
        memory.StayOpen = false;
        memory.WatchFolders &= on;
        return true;
    }

    internal static void Unite(Memory memory)
    {
        if (memory.CanProcess && Unite(memory, Autostart.Current, Autostart.Blocked, () => Autostart.Set(true))) memory.Save();
    }

    /// <summary>True in a window opened from the notice, which goes straight to the question.</summary>
    internal static bool Reviewing { get; set; }

    static Process? opening;
    static long openedAt;

    /// <summary>
    /// Opens the window from the icon. A window takes a moment to appear, and every further click until then would
    /// open one more, so for half a minute the one on its way is waited for.
    /// </summary>
    internal static void OpenWindow(string? argument)
    {
        if (OnItsWay(opening, Environment.TickCount64 - openedAt)) return;
        opening?.Dispose();
        opening = Start(argument);
        openedAt = Environment.TickCount64;
    }

    internal static bool OnItsWay(Process? started, long milliseconds) =>
        started != null && milliseconds < 30000 && !started.HasExited;

    static string LockOf(string profile) => profile + ".background";

    /// <summary>Marks this process as the background copy until the result is closed, or null when there already is one.</summary>
    internal static FileStream? Claim(string profile)
    {
        if (profile.Length == 0) return null;
        // Another copy may be asking at this very moment whether there is one, which holds the file for an instant.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
                return new FileStream(LockOf(profile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5) return null;
                Thread.Sleep(50);
            }
        }
    }

    internal static bool Running(string profile)
    {
        try
        {
            using var probe = new FileStream(LockOf(profile), FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }
    }

    /// <summary>How many other copies of this program run, windows and scheduled runs alike.</summary>
    internal static
#if !MAC && !LINUX
        unsafe
#endif
        int Others()
    {
#if !MAC && !LINUX
        // Asked every few seconds for days: this way costs no managed memory.
        string own = Path.GetFileName(Environment.ProcessPath ?? "RomRedux.exe");
        IntPtr list = CreateToolhelp32Snapshot(2, 0);
        if (list != -1)
            try
            {
                int found = 0;
                var entry = new ProcessEntry { Size = sizeof(ProcessEntry) };
                for (bool more = Process32FirstW(list, ref entry); more; more = Process32NextW(list, ref entry))
                    if (MemoryMarshal.CreateReadOnlySpanFromNullTerminated(entry.Name).Equals(own, StringComparison.OrdinalIgnoreCase)) found++;
                return found - 1;
            }
            finally { CloseHandle(list); }
#endif
        Process[] all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "RomRedux"));
        foreach (Process p in all) p.Dispose();
        return all.Length - 1;
    }

#if !MAC && !LINUX
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    unsafe struct ProcessEntry
    {
        public int Size, Usage, Id;
        public nint Heap;
        public int Module, Threads, Parent, Priority, Flags;
        public fixed char Name[260];
    }

    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, int process);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool Process32FirstW(IntPtr list, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool Process32NextW(IntPtr list, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] static extern bool CloseHandle(IntPtr handle);
#endif

    /// <summary>The started copy, or null when it could not start. The caller disposes it.</summary>
    internal static Process? Start(string? argument)
    {
        try
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            if (argument != null) info.ArgumentList.Add(argument);
            return Process.Start(info);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { return null; }
    }

#if !MAC && !LINUX
    /// <summary>
    /// Starts the background copy. From a window with administrator rights the desktop is asked to do it, so the copy gets
    /// the user's own rights. Where the desktop does not answer, the next sign-in starts it.
    /// </summary>
    internal static void StartCopy(bool elevated)
    {
        if (!elevated) { Start(Argument)?.Dispose(); return; }
        try
        {
            dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!)!; // ShellWindows
            object place = 0, none = Type.Missing;
            int handle;
            dynamic? desktop = windows.FindWindowSW(ref place, ref none, 8, out handle, 1); // SWC_DESKTOP, SWFO_NEEDDISPATCH
            desktop?.Document.Application.ShellExecute(Environment.ProcessPath!, Argument, "", "open", 0);
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException or ArgumentException) { }
    }
#endif
}

/// <summary>Whether the background copy starts when the user signs in. It never gets administrator rights.</summary>
internal static class Autostart
{
    const string Label = "io.github.hero-999-dev.romredux.background";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string ValueName = "RomRedux";

    /// <summary>Under sudo the setting would land in the administrator's session instead of the user's.</summary>
    internal static bool Available =>
#if MAC || LINUX
        !Unix.Root;
#else
        true;
#endif

    static string File
    {
        get
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "LaunchAgents", Label + ".plist");
            string? config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            return Path.Combine(Path.IsPathFullyQualified(config ?? "") ? config! : Path.Combine(home, ".config"), "autostart", "romredux.desktop");
        }
    }

    internal static bool Current()
    {
        try
        {
            string exe = Environment.ProcessPath!;
            if (OperatingSystem.IsWindows()) return InRegistry(Registry.CurrentUser, exe);
            return System.IO.File.Exists(File) && System.IO.File.ReadAllText(File) == Entry(exe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    /// <summary>Whether the user turned the start off in Windows' own list. Such a choice is not undone unasked.</summary>
    internal static bool Blocked()
    {
        try { return OperatingSystem.IsWindows() && BlockedIn(Registry.CurrentUser, Environment.ProcessPath!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static bool BlockedIn(RegistryKey user, string exe)
    {
        using RegistryKey? run = user.OpenSubKey(RunKey);
        return Command(exe).Equals(run?.GetValue(ValueName) as string, StringComparison.OrdinalIgnoreCase) && !InRegistry(user, exe);
    }

    /// <summary>Null when it worked, otherwise why not.</summary>
    internal static string? Set(bool on)
    {
        try
        {
            string exe = Environment.ProcessPath!;
            if (OperatingSystem.IsWindows()) SetRegistry(Registry.CurrentUser, exe, on);
            else SetFile(File, exe, on);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return e.Message; }
    }

    /// <summary>Removes the entry if it starts this very program; another copy's stays. Null when nothing of it is left.</summary>
    internal static string? Forget()
    {
        try
        {
            string exe = Environment.ProcessPath!;
            if (OperatingSystem.IsWindows()) ForgetRegistry(Registry.CurrentUser, exe);
            else if (System.IO.File.Exists(File) && System.IO.File.ReadAllText(File) == Entry(exe)) System.IO.File.Delete(File);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return e.Message; }
    }

    // Also an entry turned off in Windows' own list, which counts as off elsewhere.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void ForgetRegistry(RegistryKey user, string exe)
    {
        using RegistryKey? run = user.OpenSubKey(RunKey);
        if (Command(exe).Equals(run?.GetValue(ValueName) as string, StringComparison.OrdinalIgnoreCase)) SetRegistry(user, exe, on: false);
    }

    static string Entry(string exe) => OperatingSystem.IsMacOS() ? Plist(exe) : Desktop(exe);

    internal static void SetFile(string file, string exe, bool on)
    {
        if (!on)
        {
            if (System.IO.File.Exists(file)) System.IO.File.Delete(file);
            return;
        }
        string entry = Entry(exe);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllText(file, entry);
    }

    static string Command(string exe) => $"\"{exe}\" {Background.Argument}";

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static bool InRegistry(RegistryKey user, string exe)
    {
        using RegistryKey? run = user.OpenSubKey(RunKey);
        if (!Command(exe).Equals(run?.GetValue(ValueName) as string, StringComparison.OrdinalIgnoreCase)) return false;
        // Turned off in Windows' own list of startup apps, the entry stays and an odd first byte says so.
        using RegistryKey? approved = user.OpenSubKey(ApprovedKey);
        return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void SetRegistry(RegistryKey user, string exe, bool on)
    {
        using RegistryKey run = user.CreateSubKey(RunKey);
        if (on) run.SetValue(ValueName, Command(exe));
        else run.DeleteValue(ValueName, throwOnMissingValue: false);
        using RegistryKey? approved = user.OpenSubKey(ApprovedKey, writable: true);
        approved?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    internal static string Plist(string exe) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>{Label}</string>
          <key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(exe)}</string><string>{Background.Argument}</string></array>
          <key>RunAtLoad</key><true/>
        </dict>
        </plist>
        """;

    // Exec has two layers of escaping. A path that would need them is refused instead of being guessed at.
    internal static string Desktop(string exe) => exe.StartsWith('/') && !exe.Any(c => char.IsControl(c) || "\"`$\\%".Contains(c))
        ? $"[Desktop Entry]\nType=Application\nName=RomRedux\nExec=\"{exe}\" {Background.Argument}\nTerminal=false\n"
        : throw new IOException("autostart: invalid executable path");
}

/// <summary>What the background copy does at every beat of its clock. All of it runs on the thread of that clock.</summary>
internal sealed class BackgroundCheck
{
    readonly string profile;
    readonly IdleSavings idle;
    readonly Func<bool> wanted, others;
#if !MAC && !LINUX
    readonly FolderWatch watch;
    // Folders the user was told about, each with the compression it was about: once is enough.
    readonly HashSet<string> told = new(StringComparer.OrdinalIgnoreCase);
    bool watched;
    static readonly TimeSpan WriteInterval = TimeSpan.FromSeconds(30);
    readonly Dictionary<string, ReviewEntry> readings = new(StringComparer.OrdinalIgnoreCase);
    WatchedFolder[] written = [];
    long writtenAt, retryAt;
    /// <summary>Signing in is busy enough: a look at what changed meanwhile waits until this copy has run this long.</summary>
    internal static TimeSpan AfterStart { get; set; } = TimeSpan.FromMinutes(5);
    // The folders "what filled up again" compares, each with the key of its last compression.
    Dictionary<string, string> listed = new(StringComparer.OrdinalIgnoreCase);
    string? protection;
    CancellationTokenSource? survey;
    readonly long startedAt = Environment.TickCount64;
    bool reviewed = true; // a window may have looked at folders itself
#endif
    readonly (DateTime, long) image = Stamp(Environment.ProcessPath!);
    (DateTime, long) read;
    Memory memory;

    internal BackgroundCheck(Memory memory, IdleSavings? idle = null, Func<bool>? wanted = null, Func<bool>? others = null
#if !MAC && !LINUX
        , FolderWatch? watch = null
#endif
        )
    {
#if !MAC && !LINUX
        this.watch = watch ?? new FolderWatch();
#endif
        this.memory = memory;
        profile = memory.ProfileFile;
        read = Stamp(profile);
#if !MAC && !LINUX
        protection = memory.ProtectionStamp;
        foreach (ReviewEntry e in WatchRecord.Read(memory)?.Measured(memory) ?? []) readings[e.Path] = e;
#endif
        this.idle = idle ?? new IdleSavings();
        this.wanted = wanted ?? Autostart.Current;
        this.others = others ?? (() => Background.Others() > 0);
    }

    internal event Action? Found;
    internal IReadOnlyList<IdleOffer> Offers => idle.Offers;
    internal string Notice => idle.Notice;

    static (DateTime, long) Stamp(string file)
    {
        try { var f = new FileInfo(file); return f.Exists ? (f.LastWriteTimeUtc, f.Length) : default; }
        // A memory that could not be read has no file.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return default; }
    }

    int looking;
    internal bool Looking => idle.Checking || looking > 0;
    internal void Stop()
    {
        idle.Reset();
#if !MAC && !LINUX
        survey?.Cancel();
        watch.Dispose();
        // Nobody watches from here on. What was measured stays true for its time.
        if (written.Length > 0 && !Uninstall.Leaving(profile)) Record(0);
#endif
    }

    /// <summary>False when this copy has to end: its setting was turned off, an update put another program in its place, or RomRedux is being removed.</summary>
    internal bool Beat()
    {
        if (!wanted() || Stamp(Environment.ProcessPath!) != image || Uninstall.Leaving(profile))
        {
            idle.Reset();
#if !MAC && !LINUX
            survey?.Cancel();
#endif
            return false;
        }
        // A window or a scheduled run goes first; the memory file is theirs meanwhile.
        if (others())
        {
            idle.Cancel();
#if !MAC && !LINUX
            survey?.Cancel();
            reviewed = true;
            // Noticing changes costs nothing and goes on. Its list follows what the window has saved.
            if (!idle.Checking && survey == null) Follow();
#endif
            return true;
        }
        if (idle.Checking) return true;
#if !MAC && !LINUX
        if (survey != null)
        {
            watch.Notice();
            return true;
        }
#endif
        var now = Stamp(profile);
        if (now != read)
        {
            read = now;
            memory = Memory.Load(profile);
            L.Use(memory.Language);
            idle.Reset();
#if !MAC && !LINUX
            watched = false;
#endif
        }
#if !MAC && !LINUX
        Watch();
        if (watch.Due() is { Count: > 0 } due)
        {
            _ = CheckChanged(due); // the check below then waits for this one, or goes on while this one may not start
        }
#endif
        Task check = Check();
#if !MAC && !LINUX
        if (looking == 0 && check.IsCompleted) _ = Survey();
#endif
        return true;
    }

#if !MAC && !LINUX
    void Follow()
    {
        var now = Stamp(profile);
        if (now != read && Environment.TickCount64 >= retryAt)
        {
            // During a run the memory is locked. What was known until now stays until it can be read.
            var fresh = Memory.Load(profile);
            if (fresh.CanProcess)
            {
                read = now;
                memory = fresh;
                L.Use(memory.Language);
                idle.Reset();
                watched = false;
            }
            else retryAt = Environment.TickCount64 + (long)WriteInterval.TotalMilliseconds;
        }
        Watch();
    }

    /// <summary>Watches what the memory asks for and writes down what was seen.</summary>
    void Watch()
    {
        bool news = false;
        // A memory that cannot be read right now says nothing about the folders: they stay watched.
        if (!watched && (memory.CanProcess || !memory.WatchFolders))
        {
            watched = news = true;
            listed = memory.WatchFolders ? SpaceReview.Keys(memory) : [];
            var folders = new Dictionary<string, string>(listed, StringComparer.OrdinalIgnoreCase);
            if (memory.WatchFolders)
                foreach (var (path, b) in IdleOffer.Baselines(memory, includeUnmeasured: true)) folders[path] = b.Key;
            watch.Use(folders);
            // Figures from before a folder was protected or released count other files.
            if (memory.ProtectionStamp != protection) readings.Clear();
            protection = memory.ProtectionStamp;
            foreach (string path in readings.Keys.Where(p => !folders.TryGetValue(p, out var key) || key != readings[p].Key).ToArray())
                readings.Remove(path);
        }
        watch.Notice();
        WatchedFolder[] state = watch.State;
        // The first change in a folder is told at once; later ones only move its time.
        news |= state.Length != written.Length || state.Count(f => f.Unreadable) != written.Count(f => f.Unreadable) || state.Count(f => f.NoticedUtc != null) != written.Count(f => f.NoticedUtc != null);
        if (!news && Environment.TickCount64 - writtenAt < WriteInterval.TotalMilliseconds) return;
        if (!news && state.SequenceEqual(written)) return;
        if (watch.Count > 0 || written.Length > 0 || WatchRecord.Read(memory) is { Process: not 0 } or { Readings.Length: > 0 })
            Record(Environment.ProcessId);
    }

    void Record(int process)
    {
        written = process == 0 ? [] : watch.State;
        writtenAt = Environment.TickCount64;
        new WatchRecord(memory.ProtectionStamp, process, written, [.. readings.Values]).Write(memory);
    }

    async Task CheckChanged(List<string> due)
    {
        looking++; // until the result is written down and told, not only until it is measured
        try
        {
            if (!await idle.CheckAsync(memory, () => !others(), _ => { }, changed: due)) return;
            read = Stamp(profile);
            watch.Done(due, idle.Unknown);
            var baselines = IdleOffer.Baselines(memory);
            foreach (TargetResult r in idle.Measured.Folders)
                if (baselines.TryGetValue(r.Path, out var compared)) readings[r.Path] = ReviewEntry.From(r, compared.Key, idle.Measured.StartedUtc);
            Record(Environment.ProcessId);
            WaitingOffers.Keep(memory, idle.Offers, due, idle.Unknown);
            bool news = false;
            foreach (IdleOffer offer in idle.Offers.Where(o => due.Contains(o.Path, StringComparer.OrdinalIgnoreCase)))
                news |= told.Add(offer.Baseline.Key);
            if (news) Found?.Invoke();
        }
        finally { looking--; }
    }

    /// <summary>
    /// Looks at one folder that has no figures yet, or whose figures are older than its watching: the first time, and after
    /// every start for what changed while nobody watched. Each folder is written down at once, so the next start goes on there.
    /// </summary>
    async Task Survey()
    {
        if (watch.Count == 0 || !memory.CanProcess) return;
        if (reviewed)
        {
            reviewed = false;
            foreach (ReviewEntry e in SavedReview.Read(memory)?.Entries ?? [])
                if (listed.TryGetValue(e.Path, out string? key) && key == e.Key &&
                    !(readings.TryGetValue(e.Path, out var known) && known.WhenUtc >= e.WhenUtc)) readings[e.Path] = e;
        }
        if (watch.Behind(p => readings.TryGetValue(p, out var r) ? r.WhenUtc : null, listed.ContainsKey) is not { } folder) return;
        if (readings.ContainsKey(folder) && Environment.TickCount64 - startedAt < AfterStart.TotalMilliseconds) return;
        using var source = new CancellationTokenSource();
        survey = source;
        looking++;
        try
        {
            SpaceReview.Row? row = null;
            try
            {
                Engine engine = memory.CreateEngine();
                engine.Quiet = true;
                if (!memory.CanProcess) return;
                DateTime started = DateTime.UtcNow;
                row = (await Task.Run(() => FolderWatch.Unhurried(() => SpaceReview.Look(memory, engine, [folder], source.Token).Rows))).SingleOrDefault();
                // Only now: with little time from the processor the look can take long, and a window that opens must not wait for it.
                using var lease = memory.BeginIdleCheck();
                if (source.IsCancellationRequested || lease == null || !memory.CheckCurrentProfile()) return;
                if (row != null)
                {
                    var old = readings.GetValueOrDefault(folder);
                    readings[folder] = ReviewEntry.From(row.Current, listed[folder], started);
                    // Lost since the last look: the check for offers finds out whether there is a gain and tells it, once.
                    long? saved = old != null ? old.Logical - old.Disk : row.Previous.LogicalBytes - row.Previous.After;
                    if (row.Comparable && row.Current.LooseFiles > 0 && row.Current.Logical - row.Current.DiskBefore < saved &&
                        IdleOffer.Baselines(memory).ContainsKey(folder)) watch.Mark(folder);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or
                ArgumentException or InvalidOperationException or NotSupportedException or System.Security.SecurityException)
            {
                if (source.IsCancellationRequested) return;
            }
            watch.Looked(folder, read: row != null);
            Record(Environment.ProcessId);
        }
        finally { looking--; survey = null; }
    }
#endif

    async Task Check()
    {
        if (!await idle.CheckAsync(memory, () => !others(), _ => { })) return;
        read = Stamp(profile); // a first reading may just have been written by this check itself
        WaitingOffers.Keep(memory, idle.Offers, null, idle.Unknown);
        if (idle.Offers.Count > 0) Found?.Invoke();
    }
}
