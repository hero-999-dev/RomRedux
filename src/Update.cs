using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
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
/// The package must match the SHA-256 GitHub lists for it, or nothing is changed. Windows swaps the single exe
/// (the running one is renamed aside, Windows allows that); macOS and Linux write every file of the package beside
/// its old one first and only then rename each over the old (a running program keeps its old file open).
/// The new copy starts with "--after-update PID", waits for this one to close, then deletes what was set aside.
/// ROMREDUX_UPDATE_URL points the look somewhere else, for tests.
/// </summary>
static class Updater
{
    public const string Repo = "hero-999-dev/RomRedux";
    public static string ReleasesPage => $"https://github.com/{Repo}/releases/latest";
    const string OldSuffix = ".old", NewSuffix = ".update-new";

    public static Version Current { get; } = ReadCurrent();

    public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";

    static Version ReadCurrent()
    {
        string? text = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return Parse(text?.Split('+')[0]) ?? new Version(0, 0, 0);
    }

    static Version? Parse(string? text)
    {
        if (text == null) return null;
        text = text.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(text, out Version? v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>This system's package name in a release; null where no package is made.</summary>
    public static string? AssetName
    {
        get
        {
            Architecture arch = RuntimeInformation.OSArchitecture;
            if (OperatingSystem.IsWindows()) return "RomRedux-Windows.zip";
            if (OperatingSystem.IsMacOS()) return arch == Architecture.Arm64 ? "RomRedux-macOS-AppleSilicon.tar.gz" : "RomRedux-macOS-Intel.tar.gz";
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
    public static async Task<Release?> Latest(CancellationToken cancel = default)
    {
        string url = Environment.GetEnvironmentVariable("ROMREDUX_UPDATE_URL") is { Length: > 0 } test
            ? test
            : $"https://api.github.com/repos/{Repo}/releases/latest";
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
        string page = root.TryGetProperty("html_url", out JsonElement p) && p.GetString() is { } s ? s : ReleasesPage;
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
        if (r.Sha256 == null) return L.T("GitHub bu paketin özetini (SHA-256) vermiyor; doğrulanamayan paket kurulmaz.");
        if (Place() is not { } place) return L.T("Bu kopya sürüm paketinden çalışmıyor (geliştirici derlemesi).");
        string probe = Path.Combine(OperatingSystem.IsMacOS() ? Path.Combine(place.Root, "Contents", "MacOS") : place.Root, ".romredux-write-test");
        try
        {
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return L.T("Uygulamanın klasörüne yazılamıyor") + (OperatingSystem.IsWindows() ? L.T(" (yönetici olarak açmak gerekebilir).") : L.T(" (sudo ile açmak gerekebilir)."));
        }
        return null;
    }

    /// <summary>Downloads, checks and puts the new version in place. Throws, with nothing changed, on any failure before the swap.</summary>
    public static async Task Install(Release r, IProgress<double>? progress, CancellationToken cancel = default)
    {
        if (CannotInstall(r) is { } why) throw new InvalidOperationException(why);
        (string root, string prefix) = Place()!.Value;
        // The app's own start work (LZX on its exe) holds the file; the swap waits for it instead of retrying against it.
        await SelfWork.WaitAsync(cancel);
        string package = Path.Combine(Path.GetTempPath(), $"romredux-{r.Tag}-{Environment.ProcessId}-{r.Asset}");
        try
        {
            await Download(r, package, progress, cancel);
            LoadWhatTheRestartNeeds();
            await Task.Run(() =>
            {
                if (OperatingSystem.IsWindows()) SwapWindows(package, root, prefix);
                else SwapUnix(package, root, prefix);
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

    static async Task Download(Release r, string file, IProgress<double>? progress, CancellationToken cancel)
    {
        using HttpClient client = Client(TimeSpan.FromMinutes(30));
        using HttpResponseMessage response = await client.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? r.Size;
        using (Stream from = await response.Content.ReadAsStreamAsync(cancel))
        using (FileStream to = File.Create(file))
        {
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await from.ReadAsync(buffer, cancel)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        string sha;
        using (FileStream check = File.OpenRead(file)) sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, cancel));
        if (sha != r.Sha256) throw new InvalidDataException(L.T("İndirilen paket GitHub'daki özetle tutmuyor; hiçbir şey değiştirilmedi."));
    }

    static void SwapWindows(string zip, string dir, string prefix)
    {
        string exe = Environment.ProcessPath!;
        string fresh = exe + NewSuffix, old = exe + OldSuffix;
        using (ZipArchive archive = ZipFile.OpenRead(zip))
        {
            ZipArchiveEntry entry = archive.GetEntry(prefix + "RomRedux.exe")
                ?? throw new InvalidDataException(L.T("Pakette RomRedux.exe yok; hiçbir şey değiştirilmedi."));
            entry.ExtractToFile(fresh, overwrite: true);
        }
        // The new exe gets its compression here, before the swap: a rename keeps it, so the next start has nothing to hold.
        try { Prepare?.Invoke(fresh); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // At start the app gives its own exe LZX, which holds the file for a while; an antivirus may too.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(exe, old, overwrite: true);
                break;
            }
            catch (IOException) when (attempt < 180)
            {
                Thread.Sleep(500);
            }
            catch
            {
                TryDelete(fresh);
                throw;
            }
        }
        try
        {
            File.Move(fresh, exe);
        }
        catch
        {
            File.Move(old, exe);
            throw;
        }
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    static void SwapUnix(string tgz, string root, string prefix)
    {
        var staged = new List<(string Fresh, string Target)>();
        try
        {
            using (FileStream file = File.OpenRead(tgz))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new TarReader(gzip))
            {
                while (reader.GetNextEntry() is { } entry)
                {
                    string name = entry.Name.Replace('\\', '/');
                    if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length) continue;
                    string rel = name[prefix.Length..].TrimEnd('/');
                    string target = Path.GetFullPath(Path.Combine(root, rel));
                    // A name in the package may never lead out of the app's own folder.
                    if (!target.StartsWith(Path.GetFullPath(root).TrimEnd('/') + "/", StringComparison.Ordinal)) continue;
                    if (entry.EntryType == TarEntryType.Directory)
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    string fresh = target + NewSuffix;
                    entry.ExtractToFile(fresh, overwrite: true);
                    File.SetUnixFileMode(fresh, entry.Mode);
                    staged.Add((fresh, target));
                }
            }
            if (!staged.Any(s => Path.GetFileName(s.Target) == "RomRedux"))
                throw new InvalidDataException(L.T("Pakette RomRedux programı yok; hiçbir şey değiştirilmedi."));
        }
        catch
        {
            foreach (var (fresh, _) in staged) TryDelete(fresh);
            throw;
        }
        // Every new file is beside its old one; now each takes the old one's place in one step.
        foreach (var (fresh, target) in staged) File.Move(fresh, target, overwrite: true);
    }

    /// <summary>Work the app does on its own files at start; an update waits for it before it swaps them.</summary>
    public static Task SelfWork { get; set; } = Task.CompletedTask;

    /// <summary>What the app does to a freshly unpacked exe before it takes the old one's place (Windows: LZX).</summary>
    public static Action<string>? Prepare { get; set; }

    /// <summary>
    /// Starts a new copy, which waits for this one to close: the updated one ("--after-update"), or the same one
    /// again after a change that needs a new start, such as the language ("--restart").
    /// </summary>
    public static void Restart(bool updated = true)
    {
        string exe = Environment.ProcessPath!;
        string pid = Environment.ProcessId.ToString();
        string flag = updated ? "--after-update" : "--restart";
        if (OperatingSystem.IsMacOS() && Place() is { } place)
            Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-n", place.Root, "--args", flag, pid } });
        else
            Process.Start(new ProcessStartInfo(exe) { ArgumentList = { flag, pid }, UseShellExecute = false });
    }

    /// <summary>
    /// At start: with "--after-update PID", waits (up to 15 s) for the old copy to close so its last save is in;
    /// then removes what an update left beside the app. Returns the arguments without the update pair.
    /// </summary>
    public static string[] AfterStart(string[] args)
    {
        int at = Array.IndexOf(args, "--after-update");
        bool updated = at >= 0;
        if (!updated) at = Array.IndexOf(args, "--restart");
        if (at >= 0)
        {
            if (at + 1 < args.Length && int.TryParse(args[at + 1], out int pid))
            {
                try { using Process old = Process.GetProcessById(pid); old.WaitForExit(15000); }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            args = args.Where((_, i) => i != at && i != at + 1).ToArray();
            JustUpdated = updated;
        }
        try
        {
            if (Place() is { } place)
            {
                foreach (string f in Directory.EnumerateFiles(place.Root, "*", OperatingSystem.IsWindows() ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories))
                    if (f.EndsWith(NewSuffix, StringComparison.Ordinal) || (OperatingSystem.IsWindows() && f.EndsWith("RomRedux.exe" + OldSuffix, StringComparison.OrdinalIgnoreCase)))
                        TryDelete(f);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return args;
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
