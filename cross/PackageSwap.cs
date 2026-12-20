#if MAC || LINUX
using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace RomRedux;

/// <summary>Stage beside the installation, never inside it. The OS exchanges two complete
/// directory trees. A crash can leave a sibling backup, but cannot leave a mixed install.</summary>
static class PackageSwap
{
    static bool Mac => OperatingSystem.IsMacOS();
    static string Manifest => (Mac ? "Contents/Resources/" : "") + "RomRedux.files.json";
    static string Binary => (Mac ? "Contents/MacOS/" : "") + "RomRedux";
#if MAC
    sealed record Inventory(string Version, string Rid, Dictionary<string, string> Files)
    {
        public int MacSeal { get; init; }
        public Dictionary<string, string>? Managed { get; init; }
    }
#else
    sealed record Inventory(string Version, string Rid, Dictionary<string, string> Files);
#endif

    static InvalidDataException Invalid() => new(L.T("Uygulama dosyaları doğrulanamadı."));

#if MAC
    // Both names must describe app bundles during the exchange and during crash recovery.
    static string AppSibling(string root, Guid id) => UpdateReceipt.Sibling(root, id) + ".app";
#endif

    public static void Install(string archive, string root, string prefix, Version expected, Action openNew)
    {
        if (OperatingSystem.IsWindows() || !Engine.SafePath(root) ||
            Path.GetDirectoryName(root) is not string parent) throw Invalid();
        Guid id = Guid.NewGuid();
#if MAC
        string side = AppSibling(root, id);
#else
        string side = UpdateReceipt.Sibling(root, id);
#endif
        var previous = new Tree(root);
        previous.Verify(root, Updater.Current);
        Directory.CreateDirectory(side, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var next = new Tree(side);
        UpdateReceipt? receipt = null;
        bool installed = false, confirmed = false;
        try
        {
            next.Extract(archive, side, prefix);
            next.Verify(side, expected);
            File.SetUnixFileMode(side, File.GetUnixFileMode(root) & (UnixFileMode)0x1ff);
            receipt = UpdateReceipt.Begin(root, id, previous.Seal(root), next.Seal(side), expected);
            if (!previous.Intact(root) || !next.Intact(side)) throw Invalid();
            if (Native.Exchange(side, root) != 0) throw new IOException(L.F("hata {0}", Unix.Errno));
            installed = true;
            try
            {
                if (!next.Intact(root) || !previous.Intact(side)) throw Invalid();
                openNew();
                confirmed = true;
            }
            catch (Exception ex)
            {
                if (!next.IsAt(root) || !previous.IsAt(side) || Native.Exchange(side, root) != 0)
                    throw new IOException(L.F("Önceki sürüm geri alınamadı.\nYedek · {0}", side), ex);
                installed = false;
                throw;
            }
        }
        finally
        {
            // If rollback failed, both trees must survive. Never sweep siblings from other updates.
            if (confirmed) previous.Clean(side);
            else if (!installed) next.Clean(side);
            if (receipt != null)
            {
                if (!Native.Stat(side, out _) && Unix.Errno == Unix.ENOENT) receipt.Forget();
                receipt.Dispose();
            }
        }
    }

    // Called after a successful, independent startup if an earlier process stopped at the exchange.
    // A user-added file, changed manifest, different inode or active lock keeps both trees intact.
    internal static void CompletePending(string root)
    {
        using var receipt = UpdateReceipt.Resume(root);
        if (receipt == null) return;
        var state = receipt.State;
#if MAC
        string side = AppSibling(root, state.Id);
#else
        string side = UpdateReceipt.Sibling(root, state.Id);
#endif
        var active = new Tree(root);
        active.Verify(root, Updater.Current);
        string seal = active.Seal(root);
        bool installed = seal == state.Next && Updater.CurrentText == state.After;
        if (!installed && (seal != state.Previous || Updater.CurrentText != state.Before)) return;
        if (!Native.Stat(side, out _))
        {
            if (Unix.Errno == Unix.ENOENT) receipt.Forget();
            return;
        }
        var inactive = new Tree(side);
        inactive.Verify(side, Version.Parse(installed ? state.Before : state.After));
        if (inactive.Seal(side) != (installed ? state.Previous : state.Next) || !active.Intact(root)) return;
        inactive.Clean(side);
        if (!Native.Stat(side, out _) && Unix.Errno == Unix.ENOENT) receipt.Forget();
    }

    sealed class Tree
    {
        readonly FileStat directory;
        readonly Dictionary<string, FileStat> files = new(StringComparer.Ordinal);
        readonly Dictionary<string, FileStat> folders = new(StringComparer.Ordinal);

        public Tree(string root)
        {
            if (!Native.Stat(root, out directory) || (directory.Mode & 0xF000) != 0x4000) throw Invalid();
        }

        public bool IsAt(string root) => Native.Stat(root, out var actual) && directory.SameFile(actual);

#if MAC
        string? verifiedSignature;
        bool staged;
        public string Seal(string root) => directory.Identity + ":" + UpdateReceipt.Digest(Path.Combine(root, Manifest))
            + ":" + MacBundle.Fingerprint(root);
#else
        public string Seal(string root) => directory.Identity + ":" + UpdateReceipt.Digest(Path.Combine(root, Manifest));
#endif

        public bool Intact(string root) => IsAt(root)
            && folders.All(p => Native.Stat(Path.Combine(root, p.Key), out var s) && p.Value.SameFile(s))
            && files.All(p => Native.Stat(Path.Combine(root, p.Key), out var s) && p.Value.Untouched(s))
#if MAC
            && (verifiedSignature == null || verifiedSignature == MacBundle.Fingerprint(root))
#endif
            ;

        public void Extract(string archive, string root, string prefix)
        {
#if MAC
            staged = true;
#endif
            if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            using var file = File.OpenRead(archive);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var tar = new TarReader(gzip);
            while (tar.GetNextEntry() is { } entry)
            {
                if (!entry.Name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    if (Mac && entry.Name is "OKU-BENI.txt" or "README.txt") continue;
                    throw Invalid();
                }
                string rel = entry.Name[prefix.Length..];
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) ||
                    rel.Contains('\\') || rel.Split('/').Any(s => s is "" or "." or "..")) throw Invalid();
                string path = Path.Combine(root, rel);
                string? parent = Path.GetDirectoryName(rel);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(Path.Combine(root, parent));
                    while (!string.IsNullOrEmpty(parent) && !folders.ContainsKey(parent))
                    {
                        if (!Native.Stat(Path.Combine(root, parent), out var d) || (d.Mode & 0xF000) != 0x4000) throw Invalid();
                        folders.Add(parent, d);
                        parent = Path.GetDirectoryName(parent);
                    }
                }
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    try
                    {
                        entry.DataStream?.CopyTo(stream);
                        if (stream.Length != entry.Length) throw Invalid();
                        File.SetUnixFileMode(path, entry.Mode & (UnixFileMode)0x1ff);
                        stream.Flush(flushToDisk: true);
                    }
                    finally
                    {
                        if (Native.Stat(path, out var written)) files[rel] = written;
                    }
                }
            }
        }

        public void Verify(string root, Version expected)
        {
            // An installation containing personal files, extra folders or links is never replaced.
#if MAC
            if (staged && !Intact(root)) throw Invalid();
#endif
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out string? parent))
            {
                foreach (string path in Directory.EnumerateFileSystemEntries(parent))
                {
                    string rel = Path.GetRelativePath(root, path);
                    if (!Native.Stat(path, out var item)) throw Invalid();
#if MAC
                    // Never adopt entries added to a staging directory by another process.
                    if (staged)
                    {
                        if ((item.Mode & 0xF000) == 0x4000)
                        {
                            if (!folders.TryGetValue(rel, out var old) || !old.SameFile(item)) throw Invalid();
                            pending.Push(path);
                        }
                        else if (!files.TryGetValue(rel, out var written) || !written.Untouched(item) ||
                            !item.Regular || item.Links != 1) throw Invalid();
                        continue;
                    }
#endif
                    if ((item.Mode & 0xF000) == 0x4000)
                    {
                        folders[rel] = item;
                        pending.Push(path);
                    }
                    else if (item.Regular && item.Links == 1) files[rel] = item;
                    else throw Invalid();
                }
            }

            if (!files.ContainsKey(Manifest) || !files.ContainsKey(Binary) ||
#if !MAC
                !files.ContainsKey(Binary + ".dll") || !files.ContainsKey(Binary + ".deps.json") ||
                !files.ContainsKey(Binary + ".runtimeconfig.json") ||
#endif
                !files.ContainsKey(Mac ? "Contents/Info.plist" : "romredux.desktop") ||
                (files[Binary].Mode & 0x40) == 0) throw Invalid();
            Inventory inv;
            try { inv = JsonSerializer.Deserialize<Inventory>(File.ReadAllText(Path.Combine(root, Manifest))) ?? throw Invalid(); }
            catch (JsonException) { throw Invalid(); }
            string rid = (Mac ? "osx-" : "linux-") + (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64");
#if MAC
            // The executable signs CodeResources, which in turn seals the manifest. These two
            // hashes cannot go in the manifest itself. Verify the entire bundle before trusting them.
            if (inv.MacSeal != 2 || inv.Managed == null || inv.Files == null ||
                !MacBundle.Matches(inv.Files, files.Keys)) throw Invalid();
            verifiedSignature = MacBundle.Verify(root, inv.Files);
#endif
            if (inv.Version != expected.ToString(3) || inv.Rid != rid || inv.Files == null ||
                inv.Files.Count + 1 != files.Count || inv.Files.ContainsKey(Manifest) ||
                folders.Keys.Any(d => !inv.Files.Keys.Any(k => k.StartsWith(d + "/", StringComparison.Ordinal)))) throw Invalid();
            foreach (var (rel, stat) in files)
            {
                if (rel == Manifest) continue;
                if (!inv.Files.TryGetValue(rel, out var digest)) throw Invalid();
                using var input = File.OpenRead(Path.Combine(root, rel));
                if (Convert.ToHexStringLower(SHA256.HashData(input)) != digest) throw Invalid();
            }
#if MAC
            if (!MacPayload.Verify(Path.Combine(root, Binary), rid, expected, inv.Managed)) throw Invalid();
#else
            Version? version = AssemblyName.GetAssemblyName(Path.Combine(root, Binary + ".dll")).Version;
            if (version?.ToString(3) != expected.ToString(3)) throw Invalid();
#endif
        }

        public void Clean(string root)
        {
            try
            {
                if (!Intact(root)) return;
                foreach (var (rel, expected) in files)
                {
                    string path = Path.Combine(root, rel);
                    if (!Native.Stat(path, out var actual) || !expected.Untouched(actual) ||
                        !Unix.Delete(path, expected)) return;
                }
                foreach (var (rel, expected) in folders.OrderByDescending(x => x.Key.Length))
                {
                    string path = Path.Combine(root, rel);
                    if (!Native.Stat(path, out var actual) || !expected.SameFile(actual)) return;
                    Directory.Delete(path);
                }
                if (IsAt(root)) Directory.Delete(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UnixError) { }
        }
    }
}
#endif
