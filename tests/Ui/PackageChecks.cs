using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RomRedux;
#if UNIX_TESTS
using System.Formats.Tar;
#endif

/// <summary>Exercise the shipped archive in a new, isolated installation. Never point an updater at the test runner.</summary>
static class PackageChecks
{
    static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        Console.WriteLine($"PASS {label}");
    }

    static string AppFolder(string area) => Path.Combine(area, OperatingSystem.IsMacOS() ? "RomRedux.app" : "RomRedux");

    public static void Interrupt(string archive, string area, string nonce)
    {
        if (!Guid.TryParseExact(nonce, "N", out _) || Path.GetFileName(area) != $"installation-{nonce}" ||
            File.ReadAllText(Path.Combine(area, "interrupt.test")) != nonce) throw new ArgumentException("Only a test installation can be interrupted.");
        string folder = AppFolder(area), prefix = Path.GetFileName(folder) + "/";
        // Bypass managed finally blocks, just after the OS changed the names and before the window opens.
#if UNIX_TESTS
        PackageSwap.Install(archive, folder, prefix, Updater.Current, () => Environment.Exit(73));
#else
        Updater.SwapWindows(archive, Path.Combine(folder, "RomRedux.exe"), prefix, Updater.Current, () => Environment.Exit(73));
#endif
    }

    static void InterruptChild(string archive, string area)
    {
        string nonce = Path.GetFileName(area)["installation-".Length..];
        File.WriteAllText(Path.Combine(area, "interrupt.test"), nonce);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(start.FileName) == "dotnet") start.ArgumentList.Add(typeof(PackageChecks).Assembly.Location);
        foreach (var arg in new[] { "--interrupt-install", archive, area, nonce }) start.ArgumentList.Add(arg);
        using var child = Process.Start(start)!;
        // A software-emulated CPU may take several minutes to hash an entire runtime.
        int watchdog = Environment.GetEnvironmentVariable("RR_EMULATED_TESTS") == "1" ? 300000 : 30000;
        Check(child.WaitForExit(watchdog) && child.ExitCode == 73, "child interrupted after package replacement");
    }

    public static void Run(string archive, string sandbox, string? legacy)
    {
        if (!Directory.Exists(sandbox) || !File.Exists(archive)) throw new IOException("Missing test inputs.");
        string area = Directory.CreateDirectory(Path.Combine(sandbox, $"installation-{Guid.NewGuid():N}")).FullName;
        string folder = AppFolder(area);
        string exe = Path.Combine(folder, OperatingSystem.IsMacOS() ? "Contents/MacOS/RomRedux" :
            OperatingSystem.IsWindows() ? "RomRedux.exe" : "RomRedux");
        string prefix = Path.GetFileName(folder) + "/";
        Check(Path.GetFileName(archive) == Updater.AssetName, "GitHub asset name");
        Check(Updater.CurrentText == "0.6.10", "application version");
        Feed(archive, area).GetAwaiter().GetResult();

        string data = Directory.CreateDirectory(Path.Combine(area, "data")).FullName;
        string memory = Path.Combine(data, "memory.json");
        var saved = Memory.Load(memory);
        saved.Excluded.Add(Path.Combine(area, "protected"));
        saved.Targets.Add(Path.Combine(area, "target"));
        saved.History.Add(new HistoryEntry { Action = "compress", Path = saved.Targets[0], Changed = 1 });
        Check(saved.Save(), "isolated memory");
        string savedHash = Digest(memory);

#if UNIX_TESTS
        if (legacy != null)
        {
            // Exercise the real 0.6.1 updater on a private extraction.
#if MAC_TESTS
            string older = Directory.CreateDirectory(Path.Combine(area, "previous")).FullName;
            Expand(legacy, older);
            string oldLib = Path.Combine(AppFolder(older), "Contents/MacOS/RomRedux.dll");
#else
            Expand(legacy, area);
            string oldLib = exe + ".dll";
#endif
            var context = new AssemblyLoadContext("legacy", isCollectible: true);
            var old = context.LoadFromStream(new MemoryStream(File.ReadAllBytes(oldLib)));
            Check(old.GetName().Version!.ToString(3) == "0.6.1", "legacy updater version");
#if MAC_TESTS
            var updater = old.GetType("RomRedux.Updater")!;
            string? oldName = (string?)updater.GetProperty("AssetName")!.GetValue(null);
            Check(oldName == Path.GetFileName(legacy) && oldName != Updater.AssetName, "no legacy overlay asset");
            var unavailable = Activator.CreateInstance(old.GetType("RomRedux.Release")!,
                Updater.Current, "v0.6.10", Updater.ReleasesPage, null, null, null, 0L);
            Check(updater.GetMethod("CannotInstall")!.Invoke(null, [unavailable]) is string,
                "0.6.1 declines installation when the old asset is absent");
            context.Unload();
            File.WriteAllText(Path.Combine(AppFolder(older), "personal.txt"), "owner");
            var snapshot = Snapshot(older);
            Expand(archive, area);
            Check(snapshot.SequenceEqual(Snapshot(older)) && savedHash == Digest(memory),
                "clean transition keeps the entire previous app and user data");
#else
            var swap = old.GetType("RomRedux.Updater")!.GetMethod("SwapUnix", BindingFlags.NonPublic | BindingFlags.Static)!;
            swap.Invoke(null, [archive, folder, prefix]);
            context.Unload();
            Check(AssemblyName.GetAssemblyName(oldLib).Version!.ToString(3) == Updater.CurrentText, "0.6.1 upgrade");
#endif
        }
        else Expand(archive, area);
        void Apply(string file, Action open) => PackageSwap.Install(file, folder, prefix, Updater.Current, open);
        var original = Snapshot(folder);
#if MAC_TESTS
        // All changes are confined to this test's private extraction.
        string signature = Path.Combine(folder, "Contents", "_CodeSignature", "CodeResources");
        string manifest = Path.Combine(folder, "Contents", "Resources", "RomRedux.files.json");
        void MustKeep(string label)
        {
            var before = Snapshot(folder);
            bool denied = false;
            try { Apply(archive, () => throw new Exception("unexpected launch")); }
            catch (InvalidDataException) { denied = true; }
            Check(denied && before.SequenceEqual(Snapshot(folder)) &&
                !Directory.EnumerateFileSystemEntries(area, ".romredux~update-*").Any(), label);
        }
        string personal = Path.Combine(Path.GetDirectoryName(signature)!, "notes.txt");
        File.WriteAllText(personal, "owner");
        MustKeep("user file in signature directory preserved");
        File.Delete(personal);
        File.CreateSymbolicLink(personal, manifest);
        MustKeep("link in signature directory preserved");
        File.Delete(personal);
        using var description = JsonDocument.Parse(File.ReadAllText(manifest));
        var payload = description.RootElement.GetProperty("Managed").Deserialize<Dictionary<string, string>>()!;
        string rid = description.RootElement.GetProperty("Rid").GetString()!;
        string other = rid == "osx-x64" ? "osx-arm64" : "osx-x64";
        Check(MacPayload.Verify(exe, rid, Updater.Current, payload), "embedded package inventory");
        Check(!MacPayload.Verify(exe, other, Updater.Current, payload), "wrong embedded CPU refused");
        Check(!MacPayload.Verify(exe, rid, new Version(0, 6, 1), payload), "wrong embedded version refused");
        payload["RomRedux.dll"] = new string('0', 64);
        Check(!MacPayload.Verify(exe, rid, Updater.Current, payload), "wrong embedded digest refused");
        payload.Remove("RomRedux.dll");
        Check(!MacPayload.Verify(exe, rid, Updater.Current, payload), "missing assembly digest refused");

        string frameworks = Path.Combine(folder, "Contents", "Frameworks");
        string native = Path.Combine(frameworks, "libAvaloniaNative.dylib");
        Check(MacLibraries.Frameworks(exe) == frameworks && MacLibraries.Frameworks(Path.Combine(area, "RomRedux")) == null,
            "library search is tied to the app location");
        foreach (var extraPath in new[] { exe + ".dll", exe + ".deps.json", Path.Combine(frameworks, "notes.txt") })
        {
            File.WriteAllText(extraPath, "keep");
            MustKeep("unowned " + Path.GetFileName(extraPath) + " blocks replacement");
            File.Delete(extraPath);
        }
        string spare = Path.Combine(area, "library-backup");
        File.Move(native, spare);
        try
        {
            MustKeep("missing framework blocks replacement");
            File.CreateSymbolicLink(native, spare);
            MustKeep("symbolic link cannot replace a framework");
            File.Delete(native);
            using var hard = Process.Start(new ProcessStartInfo("/bin/ln")
                { UseShellExecute = false, ArgumentList = { spare, native } })!;
            Check(hard.WaitForExit(5000) && hard.ExitCode == 0, "test hard link created");
            MustKeep("hard link cannot replace a framework");
            File.Delete(native);
        }
        finally { if (!File.Exists(native)) File.Move(spare, native); }
        foreach (string path in new[] { signature, manifest, exe, native })
        {
            long length = new FileInfo(path).Length;
            int originalByte = -1;
            try
            {
                if (path == exe || path == native)
                {
                    using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
                    stream.Position = 16384;
                    originalByte = stream.ReadByte();
                    stream.Position = 16384;
                    stream.WriteByte((byte)(originalByte ^ 1));
                }
                else File.AppendAllText(path, " "); // Same parsed JSON or plist, different signed bytes.
                MustKeep("modified " + Path.GetFileName(path) + " rejected before exchange");
            }
            finally
            {
                using var stream = File.OpenWrite(path);
                if (originalByte >= 0)
                {
                    stream.Position = 16384;
                    stream.WriteByte((byte)originalByte);
                }
                stream.SetLength(length);
            }
        }
        Check(original.SequenceEqual(Snapshot(folder)), "original Mac installation restored");
#endif
        string extra = Path.Combine(folder, "user.txt");
        File.WriteAllText(extra, "unchanged");
        try { Apply(archive, () => throw new Exception("extra file was not rejected")); throw new Exception("extra accepted"); }
        catch (InvalidDataException) { }
        Check(File.ReadAllText(extra) == "unchanged", "unowned file preserved");
        File.Delete(extra);

        string bad = Path.Combine(area, "short.tar.gz");
        using (var src = File.OpenRead(archive))
        using (var part = File.Create(bad))
        {
            byte[] buf = new byte[128 * 1024];
            src.ReadExactly(buf);
            part.Write(buf);
        }
        bool refused = false;
        try { Apply(bad, () => throw new Exception("broken archive started")); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { refused = true; }
        Check(refused && original.SequenceEqual(Snapshot(folder)), "partial archive leaves every file in place");

        Check(Native.Stat(folder, out var initial), "installation identity");
        bool started = false;
        try
        {
            Apply(archive, () =>
            {
                started = Native.Stat(folder, out var next) && !initial.SameFile(next);
                throw new IOException("simulated launch failure");
            });
        }
        catch (IOException ex) when (ex.Message == "simulated launch failure") { }
        Check(started && Native.Stat(folder, out var current) && initial.SameFile(current)
            && original.SequenceEqual(Snapshot(folder)), "failed startup rolls back entire installation");
        Check(!Directory.EnumerateDirectories(area, ".romredux~update-*").Any(), "failed stage and rollback cleaned");

        bool ready = false;
        Apply(archive, () =>
        {
            Check(Directory.EnumerateDirectories(area, ".romredux~update-*").Count() == 1, "old tree retained until confirmation");
            ready = true;
        });
        Check(ready && Native.Stat(folder, out var changed) && !initial.SameFile(changed) &&
            original.SequenceEqual(Snapshot(folder)), "whole package committed");
        Check(!Directory.EnumerateDirectories(area, ".romredux~update-*").Any(), "confirmed backup removed");
        InterruptChild(archive, area);
        string backup = Directory.EnumerateDirectories(area, ".romredux~update-*").Single();
        Check(original.SequenceEqual(Snapshot(folder)) && original.SequenceEqual(Snapshot(backup)), "two complete trees after interruption");
        string unexpected = Path.Combine(backup, "personal.txt");
        File.WriteAllText(unexpected, "untouched");
        try { PackageSwap.CompletePending(folder); }
        catch (InvalidDataException) { }
        Check(File.ReadAllText(unexpected) == "untouched" && Snapshot(backup).Length == original.Length + 1,
            "modified backup remains untouched on restart");
        File.Delete(unexpected);
        PackageSwap.CompletePending(folder);
        Check(!Directory.EnumerateFileSystemEntries(area, ".romredux~update-*").Any() && original.SequenceEqual(Snapshot(folder)),
            "next launch finalizes the exact interrupted transaction");
        if (Environment.GetEnvironmentVariable("RR_VERIFY_LAUNCH") == "1")
        {
            using var startup = new Updater.StartupCheck();
            Apply(archive, () => startup.Launch(Updater.Current, folder, exe));
            Check(original.SequenceEqual(Snapshot(folder)), "packaged window confirmed the installed version");
        }
#else
        Directory.CreateDirectory(folder);
        using (var zip = ZipFile.OpenRead(archive))
        {
            var entry = zip.GetEntry("RomRedux/RomRedux.exe");
            Check(entry != null && zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal)
                .SequenceEqual(["RomRedux/RomRedux.exe", "RomRedux/" + Uninstall.WindowsFile]), "Windows ZIP contents");
            entry!.ExtractToFile(exe);
        }
        void Apply(Action open) => Updater.SwapWindows(archive, exe, prefix, Updater.Current, open);
        string actual = Digest(exe);
        File.WriteAllText(exe, "old executable");
        string prior = Digest(exe);
        try { Apply(() => throw new IOException("simulated launch failure")); }
        catch (IOException ex) when (ex.Message == "simulated launch failure") { }
        Check(prior == Digest(exe) && !File.Exists(exe + ".old"), "executable rollback");
        string Side() => Directory.EnumerateFiles(folder, ".romredux~update-*").Single(x => !x.EndsWith(".pending"));
        File.WriteAllText(exe + ".old", "unrelated");
        Apply(() => Check(Digest(Side()) == prior, "previous executable retained until new window"));
        Check(actual == Digest(exe), "Windows executable installed intact");
        InterruptChild(archive, area);
        string backup = Side();
        Check(Digest(exe) == actual && Digest(backup) == actual, "two complete executables after interruption");
        File.WriteAllText(backup, "changed by another process");
        Updater.CompleteWindows(exe);
        Check(File.ReadAllText(backup) == "changed by another process", "modified backup survives restart");
        File.Copy(exe, backup, true);
        using (var held = File.OpenRead(backup))
        {
            var settle = Task.Run(() => Updater.CompleteWindows(exe));
            Check(!settle.Wait(260) && File.Exists(backup), "brief lock keeps the old executable");
            held.Dispose();
            Check(settle.Wait(15000), "cleanup retries after release");
        }
        Check(!Directory.EnumerateFileSystemEntries(folder, ".romredux~update-*").Any() && Digest(exe) == actual &&
            File.ReadAllText(exe + ".old") == "unrelated", "next launch finalizes only its own interrupted transaction");
#endif
        var reloaded = Memory.Load(memory);
        Check(savedHash == Digest(memory) && reloaded.History.Single().Changed == 1 &&
            reloaded.Targets.SequenceEqual(saved.Targets) && reloaded.Excluded.SequenceEqual(saved.Excluded),
            "targets, history and protected paths unchanged");
        Console.WriteLine("All package update checks passed.");
    }

#if UNIX_TESTS
    static void Expand(string archive, string into)
    {
        using var input = File.OpenRead(archive);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        TarFile.ExtractToDirectory(gzip, into, overwriteFiles: false);
    }

    static string[] Snapshot(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(p => Path.GetRelativePath(folder, p) + ":" + Digest(p)).Order(StringComparer.Ordinal).ToArray();
#endif
    static string Digest(string file)
    {
        using var f = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }

    static async Task Feed(string archive, string area)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        string sha = Digest(archive);
        CancellationTokenSource stop = new(TimeSpan.FromSeconds(60));
        var server = Task.Run(async () =>
        {
            for (int i = 0; i < 4; i++)
            {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, leaveOpen: true);
                string request = await reader.ReadLineAsync(stop.Token) ?? "";
                while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
                byte[] body = request.StartsWith("GET /latest ", StringComparison.Ordinal)
                    ? JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        tag_name = "v99.0.0",
                        assets = new[] { new { name = Updater.AssetName, digest = "sha256:" + sha,
                            browser_download_url = url + "download", size = new FileInfo(archive).Length } }
                    })
                    : i == 3 ? [] : await File.ReadAllBytesAsync(archive, stop.Token);
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), stop.Token);
                await stream.WriteAsync(body, stop.Token);
            }
        });
        try
        {
            var fixture = new Uri(url + "latest");
            var release = (await Updater.ReadRelease(fixture, stop.Token))!;
            Check(Updater.IsNewer(release) && !Updater.IsNewer(release with { Version = Updater.Current }), "only newer versions offered");
            Check(release.Asset == Updater.AssetName && release.Sha256 == sha && release.Url == url + "download", "asset and digest from local release metadata");
            var official = release with { Url = $"https://github.com/{Updater.Repo}/releases/download/{release.Tag}/{release.Asset}" };
            Check(Updater.TrustedDownload(official) && !Updater.TrustedDownload(release) &&
                !Updater.TrustedDownload(official with { Url = official.Url.Replace("hero-999-dev", "unrelated") }) &&
                !Updater.TrustedDownload(official with { Size = 0 }) &&
                !Updater.TrustedDownload(official with { Tag = "v0.6.1" }), "only official repository, version, asset and size accepted in production");
            string to = Path.Combine(area, "package.tmp");
            await Updater.Download(release, to, null, stop.Token, fixture);
            Check(Digest(to) == sha, "downloaded bytes match the real package");
            File.Delete(to);
            bool rejected = false;
            try { await Updater.Download(release with { Sha256 = new string('0', 64) }, to, null, stop.Token, fixture); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "mismatched SHA-256 rejected before install");
            File.Delete(to);
            rejected = false;
            try { await Updater.Download(release, to, null, stop.Token, fixture); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && !File.Exists(to), "wrong download length rejected before writing a package");
            await server;
        }
        finally
        {
            stop.Cancel();
            stop.Dispose();
        }
    }
}
