using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace RomRedux;

/// <summary>A release on GitHub: its version, its page, and this system's package in it (null when it has none).</summary>
sealed record Release(Version Version, string Tag, string Page, string? Asset, string? Url, string? Sha256, long Size);

/// <summary>
/// Updates from the public GitHub releases. The only time the app goes on the internet: one look at the latest
/// release (at start and on the button), and the package download when the user presses Güncelle.
/// Verify the GitHub SHA-256, keep the previous package until the new window confirms its version,
/// and roll back a failed launch. Only the test harness passes a loopback URI.
/// </summary>
static class Updater
{
    public const string Repo = "hero-999-dev/RomRedux";
    /// <summary>Where the window's support link leads.</summary>
    public const string SupportPage = "https://buymeacoffee.com/hero999";

    public static string ReleasesPage => $"https://github.com/{Repo}/releases/latest";
    const string OldSuffix = ".old";
    public static bool CheckOnStartup => !JustUpdated &&
        Environment.GetEnvironmentVariable("ROMREDUX_DISABLE_UPDATE_CHECK") != "1";

    public static Version Current { get; } = ReadCurrent();

    public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";

    /// <summary>The licence texts of the components this package carries, kept inside the program file itself.</summary>
    public static string Notices()
    {
        using var stream = typeof(Updater).Assembly.GetManifestResourceStream("NOTICES.txt")!;
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        return reader.ReadToEnd();
    }

    static Version ReadCurrent()
    {
        string? text = typeof(Updater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return Parse(text?.Split('+')[0]) ?? new Version(0, 0, 0);
    }

    static Version? Parse(string? text)
    {
        if (text == null) return null;
        text = text.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(text, out Version? v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

#if MAC
    // A 0.6.1 installer overlays individual files. It must offer the releases
    // page instead of merging the old layout into the sealed application.
    internal static string? MacAsset(Architecture arch) => arch switch
    {
        Architecture.Arm64 => "RomRedux-macOS-AppleSilicon-App.tar.gz",
        Architecture.X64 => "RomRedux-macOS-Intel-App.tar.gz",
        _ => null,
    };
#endif

    /// <summary>This system's package name in a release; null where no package is made.</summary>
    public static string? AssetName
    {
        get
        {
            // Stay on the installed architecture, including an Intel bundle running under Rosetta.
            Architecture arch = RuntimeInformation.ProcessArchitecture;
            if (OperatingSystem.IsWindows()) return "RomRedux-Windows.zip";
#if MAC
            if (OperatingSystem.IsMacOS()) return MacAsset(arch);
#else
            if (OperatingSystem.IsMacOS()) return arch == Architecture.Arm64 ? "RomRedux-macOS-AppleSilicon.tar.gz" : "RomRedux-macOS-Intel.tar.gz";
#endif
            if (OperatingSystem.IsLinux()) return arch switch
            {
                Architecture.X64 => "RomRedux-Linux-x64.tar.gz",
                Architecture.Arm64 => "RomRedux-Linux-arm64.tar.gz",
                _ => null,
            };
            return null;
        }
    }

    static HttpClient Client(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("RomRedux", CurrentText));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>The latest release, or null when there is none. Throws when GitHub cannot be reached.</summary>
    public static Task<Release?> Latest(CancellationToken cancel = default) => ReadRelease(null, cancel);

    internal static async Task<Release?> ReadRelease(Uri? fixture, CancellationToken cancel)
    {
        if (fixture != null && (!fixture.IsLoopback || fixture.Scheme != "http"))
            throw new InvalidDataException(L.T("doğrulanamadı"));
        string url = fixture?.AbsoluteUri ?? $"https://api.github.com/repos/{Repo}/releases/latest";
        using HttpClient client = Client(TimeSpan.FromSeconds(20));
        using HttpResponseMessage response = await client.GetAsync(url, cancel);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        // Without an account GitHub answers 60 questions an hour from one address; past that it says when it answers again.
        if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests
            && response.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.FirstOrDefault() == "0")
        {
            DateTime? again = response.Headers.TryGetValues("X-RateLimit-Reset", out var reset) && long.TryParse(reset.FirstOrDefault(), out long unix)
                ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime
                : null;
            throw new UpdateLimitException(again);
        }
        response.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        JsonElement root = doc.RootElement;
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        Version? version = Parse(tag);
        if (version == null) return null;
        string page = $"https://github.com/{Repo}/releases/tag/{Uri.EscapeDataString(tag)}";
        string? want = AssetName;
        if (want != null && root.TryGetProperty("assets", out JsonElement assets))
        {
            foreach (JsonElement a in assets.EnumerateArray())
            {
                if (a.GetProperty("name").GetString() != want) continue;
                string? digest = a.TryGetProperty("digest", out JsonElement d) ? d.GetString() : null;
                string? sha = digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
                return new Release(version, tag, page, want, a.GetProperty("browser_download_url").GetString(), sha,
                    a.TryGetProperty("size", out JsonElement size) ? size.GetInt64() : 0);
            }
        }
        return new Release(version, tag, page, null, null, null, 0);
    }

    public static bool IsNewer(Release r) => r.Version > Current;

    internal static bool InstallError(Exception e) => e is HttpRequestException or OperationCanceledException or
        IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
        BadImageFormatException or System.ComponentModel.Win32Exception or NotSupportedException or JsonException;

    /// <summary>The folder or bundle the update replaces files in, and the package's folder that maps onto it.</summary>
    static (string Root, string Prefix)? Place()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return null;
        string dir = Path.GetDirectoryName(exe)!;
        if (OperatingSystem.IsWindows())
        {
            // The release is one exe; a build that brings its own RomRedux.dll is a developer's copy.
            if (File.Exists(Path.Combine(dir, "RomRedux.dll"))) return null;
            return (dir, "RomRedux/");
        }
        if (OperatingSystem.IsMacOS())
        {
            // .../RomRedux.app/Contents/MacOS/RomRedux
            string bundle = Path.GetFullPath(Path.Combine(dir, "..", ".."));
            return bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? (bundle, "RomRedux.app/") : null;
        }
        if (OperatingSystem.IsLinux())
            return File.Exists(Path.Combine(dir, "romredux.desktop")) ? (dir, "RomRedux/") : null;
        return null;
    }

    /// <summary>Why this copy cannot update itself (then the release page is opened instead); null when it can.</summary>
    public static string? CannotInstall(Release r)
    {
        if (r.Url == null) return L.T("Bu sürümde bu sistem için paket yok.");
        if (r.Sha256 is not { Length: 64 } || !r.Sha256.All(Uri.IsHexDigit))
            return L.T("GitHub bu paketin özetini (SHA-256) vermiyor; doğrulanamayan paket kurulmaz.");
        if (!IsNewer(r) || !TrustedDownload(r)) return L.T("doğrulanamadı");
        if (Winget.Here) return Winget.Update;
        if (Place() is not { } place) return L.T("Bu kopya sürüm paketinden çalışmıyor (geliştirici derlemesi).");
        string folder = OperatingSystem.IsWindows() ? place.Root : Path.GetDirectoryName(place.Root)!;
        string probe = Path.Combine(folder, $".romredux~probe-{Guid.NewGuid():N}");
        try
        {
            using var test = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return L.T("Uygulamanın klasörüne yazılamıyor") + (OperatingSystem.IsWindows() ? L.T(" (yönetici olarak açmak gerekebilir).") : L.T(" (sudo ile açmak gerekebilir)."));
        }
        return null;
    }

    internal static bool TrustedDownload(Release r, Uri? fixture = null)
    {
        if (r.Asset == null || r.Asset != AssetName || r.Size <= 0 ||
            Parse(r.Tag) != r.Version || !Uri.TryCreate(r.Url, UriKind.Absolute, out Uri? uri)) return false;
        if (fixture != null)
            return fixture.IsLoopback && fixture.Scheme == "http" && uri.IsLoopback &&
                uri.GetLeftPart(UriPartial.Authority) == fixture.GetLeftPart(UriPartial.Authority);
        return r.Url == $"https://github.com/{Repo}/releases/download/{r.Tag}/{r.Asset}";
    }

    /// <summary>Download, verify, install and wait for confirmation from the new window.</summary>
    public static async Task Install(Release r, IProgress<double>? progress, CancellationToken cancel = default)
    {
        if (CannotInstall(r) is { } why) throw new InvalidOperationException(why);
        (string root, string prefix) = Place()!.Value;
        // The app's own start work (LZX on its exe) holds the file; the swap waits for it instead of retrying against it.
        await SelfWork.WaitAsync(cancel);
        string package = Path.Combine(Path.GetTempPath(), $"romredux-{Guid.NewGuid():N}-{r.Asset}");
        try
        {
            await Download(r, package, progress, cancel);
            LoadWhatTheRestartNeeds();
            await Task.Run(() =>
            {
                using var startup = new StartupCheck();
                string executable = Environment.ProcessPath!;
                void OpenNew() => startup.Launch(r.Version, root, executable);
#if MAC || LINUX
                PackageSwap.Install(package, root, prefix, r.Version, OpenNew);
#else
                SwapWindows(package, Environment.ProcessPath!, prefix, r.Version, OpenNew);
#endif
            }, cancel);
        }
        finally
        {
            try { File.Delete(package); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// A single-file app reads a library it has not used yet out of its own exe, by the exe's path. Once the swap
    /// has put the new exe there, that read fails (seen on a 0.4.0 copy with no memory file yet: its first save
    /// threw and it stayed open). So the libraries the steps after the swap use are loaded before it.
    /// </summary>
    static void LoadWhatTheRestartNeeds()
    {
        _ = new ProcessStartInfo(Environment.ProcessPath ?? "RomRedux") { ArgumentList = { "--after-update", "0" }, UseShellExecute = false };
        _ = typeof(System.ComponentModel.Win32Exception).TypeHandle;
        _ = Process.GetCurrentProcess().Id;
    }

    internal static async Task Download(Release r, string file, IProgress<double>? progress, CancellationToken cancel,
        Uri? fixture = null)
    {
        if (!TrustedDownload(r, fixture)) throw new InvalidDataException(L.T("doğrulanamadı"));
        using HttpClient client = Client(TimeSpan.FromMinutes(30));
        using HttpResponseMessage response = await client.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        long total = r.Size;
        if (response.Content.Headers.ContentLength is long length && length != total)
            throw new InvalidDataException(L.T("İndirilen paket GitHub'daki özetle tutmuyor; hiçbir şey değiştirilmedi."));
        using (Stream from = await response.Content.ReadAsStreamAsync(cancel))
        using (FileStream to = new(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await from.ReadAsync(buffer, cancel)) > 0)
            {
                done += read;
                if (done > total)
                    throw new InvalidDataException(L.T("İndirilen paket GitHub'daki özetle tutmuyor; hiçbir şey değiştirilmedi."));
                await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                progress?.Report((double)done / total);
            }
        }
        string sha;
        using (FileStream check = File.OpenRead(file)) sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, cancel));
        if (sha != r.Sha256 || new FileInfo(file).Length != r.Size)
            throw new InvalidDataException(L.T("İndirilen paket GitHub'daki özetle tutmuyor; hiçbir şey değiştirilmedi."));
    }

    internal static void SwapWindows(string zip, string exe, string prefix, Version expected, Action openNew)
    {
        if (!Engine.SafePath(exe)) throw new InvalidDataException(L.T("doğrulanamadı"));
        Guid id = Guid.NewGuid();
        string fresh = exe + $".{id:N}.update-new", old = UpdateReceipt.Sibling(exe, id);
        UpdateReceipt? receipt = null;
        bool installed = false, confirmed = false;
        try
        {
            using (ZipArchive archive = ZipFile.OpenRead(zip))
            {
                // Older clients require RomRedux/RomRedux.exe. Accept a flat archive too, never two executables.
                var entries = archive.Entries.Where(e => e.FullName == prefix + "RomRedux.exe" ||
                    e.FullName == "RomRedux.exe").ToArray();
                if (entries.Length != 1)
                    throw new InvalidDataException(L.T("Pakette RomRedux.exe yok; hiçbir şey değiştirilmedi."));
                entries[0].ExtractToFile(fresh, overwrite: false);
            }
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(fresh);
            if (new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) != expected ||
                info.ProductName != "RomRedux") throw new InvalidDataException(L.T("doğrulanamadı"));
            try { Prepare?.Invoke(fresh); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

            string previous = UpdateReceipt.Digest(exe), next = UpdateReceipt.Digest(fresh);
            receipt = UpdateReceipt.Begin(exe, id, previous, next, expected);
            // ReplaceFile keeps a backup in the same operation. Never leave a gap between two renames.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(old) || !Engine.SafePath(exe) || UpdateReceipt.Digest(exe) != previous)
                        throw new InvalidDataException(L.T("doğrulanamadı"));
                    File.Replace(fresh, exe, old);
                    installed = true;
                    break;
                }
                catch (IOException e) when (attempt < 20 && (e.HResult & 65535) is 32 or 33 or 1224)
                {
                    Thread.Sleep(250);
                }
            }
            try
            {
                if (UpdateReceipt.Digest(exe) != next || UpdateReceipt.Digest(old) != previous)
                    throw new InvalidDataException(L.T("doğrulanamadı"));
                openNew();
                confirmed = true;
            }
            catch (Exception ex)
            {
                if (!Engine.SafePath(exe) || !Engine.SafePath(old) ||
                    UpdateReceipt.Digest(exe) != next || UpdateReceipt.Digest(old) != previous)
                    throw new IOException(L.F("Önceki sürüm geri alınamadı.\nYedek · {0}", old), ex);
                File.Replace(old, exe, fresh);
                installed = false;
                throw;
            }
        }
        finally
        {
            if (!installed) TryDelete(fresh);
            // The old Windows image may still be mapped. Its successor will finish after this process exits.
            if (receipt != null)
            {
                try
                {
                    if (confirmed && Engine.SafePath(old) && UpdateReceipt.Digest(old) == receipt.State.Previous)
                        TryDelete(old);
                    if (!File.Exists(old) && !File.Exists(fresh)) receipt.Forget();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                finally { receipt.Dispose(); }
            }
        }
    }

    internal static void CompleteWindows(string exe)
    {
        // A process exit can precede release of the mapped image. A scanner can also briefly hold
        // the backup. Reopen the receipt and verify both images again on every retry.
        for (int attempt = 0; ; attempt++)
        {
            try { SettleWindows(exe); return; }
            catch (Exception e) when (attempt < 5 && (e is IOException or UnauthorizedAccessException)
                                      && (e.HResult & 65535) is 5 or 32 or 33 or 1224)
            {
                Thread.Sleep(100 << attempt);
            }
        }
    }

    static void SettleWindows(string exe)
    {
        using var receipt = UpdateReceipt.Resume(exe);
        if (receipt == null) return;
        var state = receipt.State;
        string old = UpdateReceipt.Sibling(exe, state.Id), fresh = exe + $".{state.Id:N}.update-new";
        string active = UpdateReceipt.Digest(exe);
        if (File.Exists(old) && File.Exists(fresh)) return;
        bool installed = File.Exists(old);
        if (active != (installed ? state.Next : state.Previous) || CurrentText != (installed ? state.After : state.Before))
        {
            if (!File.Exists(fresh) && !installed && active == state.Next && CurrentText == state.After)
                receipt.Forget();
            return;
        }
        string side = installed ? old : fresh;
        if (File.Exists(side))
        {
            if (!Engine.SafePath(side) || UpdateReceipt.Digest(side) != (installed ? state.Previous : state.Next) ||
                FileVersionInfo.GetVersionInfo(side).ProductName != "RomRedux") return;
            File.Delete(side);
        }
        if (!File.Exists(side)) receipt.Forget();
    }

    static void CompletePending()
    {
        try
        {
            if (Place() is not { } place) return;
#if MAC || LINUX
            PackageSwap.CompletePending(place.Root);
#else
            CompleteWindows(Environment.ProcessPath!);
#endif
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or System.ComponentModel.Win32Exception or ArgumentException or BadImageFormatException)
        {
            // Another updater is active or a file changed. Keep the receipt and backup for inspection.
        }
    }

    // Create the pipe before replacing a single-file bundle: later library loads may use its old offsets.
    internal sealed class StartupCheck : IDisposable
    {
        readonly string token = Guid.NewGuid().ToString("N");
        readonly NamedPipeServerStream server;
        public StartupCheck() => server = new NamedPipeServerStream("RomRedux-" + token, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        public void Dispose() => server.Dispose();

        public void Launch(Version version, string root, string exe)
        {
            var start = OperatingSystem.IsMacOS()
                ? new ProcessStartInfo("open") { ArgumentList = { "-n", root, "--args" } }
                : new ProcessStartInfo(exe) { WorkingDirectory = root };
            start.UseShellExecute = false;
            start.ArgumentList.Add("--after-update");
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            start.ArgumentList.Add("--confirm");
            start.ArgumentList.Add(token);
            try
            {
                using var process = Process.Start(start) ?? throw new InvalidOperationException(L.T("doğrulanamadı"));
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                server.WaitForConnectionAsync(timeout.Token).GetAwaiter().GetResult();
                using var reader = new StreamReader(server, leaveOpen: true);
                if (reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult() != version.ToString(3))
                    throw new InvalidDataException(L.T("doğrulanamadı"));
                server.WriteByte(1);
                server.Flush();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or OperationCanceledException or TimeoutException)
            {
                throw new IOException(L.T("Yeni sürümün açıldığı doğrulanamadı."), e);
            }
        }
    }

    /// <summary>Called from the first real window, before the new process starts any other work.</summary>
    public static bool WindowReady()
    {
        if (confirmation == null)
        {
            Settled = Task.Run(async () => { await SelfWork; CompletePending(); });
            return true;
        }
        try
        {
            using var pipe = new NamedPipeClientStream(".", "RomRedux-" + confirmation, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            writer.WriteLine(CurrentText);
            byte[] answer = new byte[1];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (pipe.ReadAsync(answer.AsMemory(), timeout.Token).AsTask().GetAwaiter().GetResult() != 1 ||
                answer[0] != 1) return false;
            confirmation = null;
            Settled = Task.Run(async () =>
            {
                WaitForPrevious(previousPid);
                await SelfWork;
                CompletePending();
            });
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The end of the last update: the old program has ended and its files are gone.</summary>
    public static Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>Work the app does on its own files at start; an update waits for it before it swaps them.</summary>
    public static Task SelfWork { get; set; } = Task.CompletedTask;

    /// <summary>What the app does to a freshly unpacked exe before it takes the old one's place (Windows: LZX).</summary>
    public static Action<string>? Prepare { get; set; }

    /// <summary>Starts the updated copy, which waits for this one to close.</summary>
    public static void Restart()
    {
        string exe = Environment.ProcessPath!;
        string pid = Environment.ProcessId.ToString();
        const string flag = "--after-update";
        if (OperatingSystem.IsMacOS() && Place() is { } place)
            Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-n", place.Root, "--args", flag, pid } });
        else
            Process.Start(new ProcessStartInfo(exe) { ArgumentList = { flag, pid }, UseShellExecute = false });
    }

    static string? confirmation;
    static int previousPid;

    // 0.6.1 passes just the PID and exits immediately. A newer updater waits for a versioned acknowledgement.
    public static string[] AfterStart(string[] args)
    {
        int at = Array.IndexOf(args, "--after-update");
        if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out previousPid)) return args;
        JustUpdated = true;
        int skip = 2;
        if (at + 3 < args.Length && args[at + 2] == "--confirm" &&
            Guid.TryParseExact(args[at + 3], "N", out _))
        {
            confirmation = args[at + 3];
            skip = 4;
        }
        else WaitForPrevious(previousPid);
        return args.Where((_, i) => i < at || i >= at + skip).ToArray();
    }

    static void WaitForPrevious(int pid)
    {
        try
        {
            using Process old = Process.GetProcessById(pid);
            if (!old.WaitForExit(15000)) return;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { return; }
        // Never sweep unrelated files by suffix, even inside a portable installation.
        if (OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe)
        {
            string backup = exe + OldSuffix;
            try
            {
                if (File.Exists(backup) && Engine.SafePath(backup) &&
                    FileVersionInfo.GetVersionInfo(backup).ProductName == "RomRedux") TryDelete(backup);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        }
    }

    /// <summary>True when this copy was started by an update.</summary>
    public static bool JustUpdated { get; private set; }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Opens a web page in the system's browser.</summary>
    public static void Open(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", url);
            else Process.Start("xdg-open", url);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }
}

/// <summary>GitHub's answer when this address asked too often without an account; <see cref="Again"/> is when it answers again.</summary>
public sealed class UpdateLimitException(DateTime? again) : Exception("GitHub rate limit")
{
    public DateTime? Again { get; } = again;
}
