#if MAC
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace RomRedux;

// macOS's own transparent compression (decmpfs on APFS), the one Apple uses for the system's files.
// macOS has no call that compresses a file: the compressed form is written by the program and only read back by
// the kernel. So RomRedux never changes a file in place. It writes the compressed form into a new file beside it,
// has the kernel read that back and compares it byte for byte with the original, and only then lets the two
// change places in one step. See MAC.md.
static partial class Native
{
    // ---------------------------------------------------------------- what the engine asks

    public const int ClusterSize = 4096;

    /// <summary>decmpfs compresses a file in independent blocks of this size.</summary>
    public const int ChunkSize = 64 * 1024;

    public const bool PerFileSizes = true;

    // APFS as macOS installs it does not tell capitals from small letters.
    public const StringComparison PathComparison = StringComparison.OrdinalIgnoreCase;

    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static readonly string[] BuiltInProtected =
    [
        "/System", "/Library/Apple", "/private/var/vm", "/private/var/db", "/Volumes", "/dev", "/cores",
        "/bin", "/sbin", "/usr/bin", "/usr/sbin", "/usr/lib", "/usr/libexec", "/usr/share",
        Path.Combine(Home, ".Trash"),
        Path.Combine(Home, "Library", "Mobile Documents"),
        Path.Combine(Home, "Library", "CloudStorage"),
    ];

    static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".Trashes", ".Spotlight-V100", ".fseventsd", ".DocumentRevisions-V100", ".TemporaryItems", ".MobileBackups",
    };

    public static bool IsProtectedName(string name) =>
        ProtectedNames.Contains(name) || name.StartsWith(Unix.TempPrefix, StringComparison.Ordinal);

    // Folders that only hold other programs' or people's folders: the scan looks at their children one by one.
    static readonly Regex Container = new(
        @"^/(Applications|Users|Users/[^/]+|Users/[^/]+/Library|Users/[^/]+/Library/Application Support|Library|Library/Application Support|opt|opt/homebrew|opt/homebrew/Cellar|usr/local|usr/local/Cellar)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // macOS's own working folders and mail, messages and photos: never offered, though the user may add them by hand.
    static readonly Regex NeverSuggested = new(
        @"/Library/(Caches|Containers|Group Containers|Daemon Containers|Mail|Messages|Metadata|Logs|Saved Application State|Biome|Trial|HomeKit|Safari|Photos|Calendars|Accounts|Cookies|Keychains)$" +
        @"|^/Library/(Caches|Logs|Updates)$|^/Users/Shared$|/Pictures/[^/]*\.photoslibrary$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsContainer(string normalizedPath) => Container.IsMatch(normalizedPath);

    public static bool IsNeverSuggested(string path) => NeverSuggested.IsMatch(path);

    /// <summary>Where a scan of the whole computer starts. /System/Volumes/Data is the same files again.</summary>
    public static IEnumerable<string> ScanRoots() =>
        new[] { "/Applications", "/Users", "/Library", "/opt", "/usr/local" }.Where(Directory.Exists);

    /// <summary>The mounted disk a path is on: the longest mount point it starts with.</summary>
    public static string VolumeOf(string path) => Mounts.Of(path, PathComparison);

    public static void Flush(string volume) { }

    public static (long OnDisk, bool Compressed, bool Blocked) Probe(string path, long length) =>
        Inspect(path, length, out _);

    public static (long OnDisk, bool Compressed, bool Blocked) Inspect(string path, long length, out FileVersion version) =>
        InspectMeasured(path, length, out version, out _);

    internal static (long OnDisk, bool Compressed, bool Blocked) InspectMeasured(string path, long length,
        out FileVersion version, out bool reliable)
    {
        reliable = false;
        version = default;
        if (!Stat(path, out FileStat st) || st.Size != length) return (length, false, true);
        version = st.Version;
        var (allocated, ext) = Attributes(path);
        reliable = allocated >= 0;
        bool compressed = (st.Flags & UF_COMPRESSED) != 0;
        return (allocated >= 0 ? allocated : st.Blocks * 512, compressed, Untouchable(st, ext) != null);
    }

    /// <summary>Why a file must be left as it is, or null. Reads nothing of its content.</summary>
    static string? Untouchable(FileStat st, ulong ext)
    {
        if (!st.Regular) return L.N("dosya değil");
        if (st.Links > 1) return L.N("sabit bağlantılı");
        if ((st.Flags & SF_DATALESS) != 0) return L.N("iCloud'da, diskte değil");
        if ((st.Flags & Locked) != 0) return L.N("kilitli");
        if ((ext & EF_MAY_SHARE_BLOCKS) != 0) return L.N("klon, blokları paylaşılıyor");
        if ((ext & (EF_IS_PURGEABLE | EF_IS_SPARSE)) != 0) return L.N("silinebilir ya da seyrek");
        if (st.Size > MaxSize) return L.N("2 GB'tan büyük");
        return null;
    }

    internal static (Outcome, string?) CompressFile(string path, Algorithm algorithm, CancellationToken ct = default,
        FileVersion? expected = null, Protection? protection = null, Action<string?>? installed = null)
    {
        try
        {
            if (!Stat(path, out FileStat st)) return Unix.Outcome(Unix.Errno);
            if (expected is { } queued && st.Version != queued)
                return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
            var (_, ext) = Attributes(path);
            if ((st.Flags & UF_COMPRESSED) != 0 || Untouchable(st, ext) != null || st.Size <= ClusterSize) return (Outcome.Skipped, null);
            if (st.Owner != Unix.User && !Unix.Root) return (Outcome.Denied, Engine.DeniedReason);
            if (DateTime.UtcNow - st.Modified < Unix.Settle) return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
            if (HasAttribute(path, ResourceForkName)) return (Outcome.Skipped, null);
            return Rewrite(path, st, compress: true, ct, protection, installed, algorithm);
        }
        catch (Exception e) when (e is UnixError or IOException or UnauthorizedAccessException)
        {
            return Unix.Outcome(e);
        }
    }

    internal static (Outcome, string?) DecompressFile(string path, CancellationToken ct = default,
        FileVersion? expected = null, Protection? protection = null)
    {
        try
        {
            if (!Stat(path, out FileStat st)) return Unix.Outcome(Unix.Errno);
            if (expected is { } queued && st.Version != queued)
                return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
            var (_, ext) = Attributes(path);
            if ((st.Flags & UF_COMPRESSED) == 0 || Untouchable(st, ext) != null) return (Outcome.Skipped, null);
            if (st.Owner != Unix.User && !Unix.Root) return (Outcome.Denied, Engine.DeniedReason);
            if (DateTime.UtcNow - st.Modified < Unix.Settle) return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
            return Rewrite(path, st, compress: false, ct, protection);
        }
        catch (Exception e) when (e is UnixError or IOException or UnauthorizedAccessException)
        {
            return Unix.Outcome(e);
        }
    }

    /// <summary>Everything RomRedux has to say after a crash: what it cleaned away.</summary>
    public static List<string> Recover(Engine? protection = null) => Unix.Journal.Recover(protection);

    internal static int Exchange(string a, string b) => renamex_np(Unix.Z(a), Unix.Z(b), RENAME_SWAP);

    public static long SizeOnDisk(string path, long fallback) => Probe(path, fallback).OnDisk;

    // ---------------------------------------------------------------- the rewrite

    /// <summary>
    /// Writes the file's other form beside it, checks it, and lets the two change places.
    /// The original is never written to; until the change it stays exactly as it was.
    /// </summary>
    static (Outcome, string?) Rewrite(string path, FileStat st, bool compress, CancellationToken ct,
        Protection? protection, Action<string?>? installed = null, Algorithm method = Algorithm.Lzfse)
    {
        using var lease = Unix.Journal.Enter();
        if (!compress) Unix.CheckRoom(path, st.Size);
        string temp = Unix.NewTemp(path, st, out FileStat cleanup);
        bool exchanged = false;
        try
        {
            CopyAttributes(path, temp);
            CopyAcl(path, temp);
            if (compress)
            {
                if (!WriteCompressed(path, temp, st.Size, method)) return (Outcome.NoGain, null);
            }
            else
            {
                using var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.SequentialScan);
                using var to = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.None, 1 << 20);
                from.CopyTo(to, 1 << 20);
            }
            if (!Stat(temp, out FileStat made)) throw new UnixError(Unix.Errno, "lstat");
            if (!cleanup.SameFile(made)) return (Outcome.Failed, L.N("kullanımda"));
            Unix.SetOwner(temp, made, st);
            Unix.SetMode(temp, st.Mode);
            // Flags last but the times: once UF_COMPRESSED is set the kernel reads the file from its decmpfs form.
            uint flags = compress ? st.Flags | UF_COMPRESSED : st.Flags & ~UF_COMPRESSED;
            Unix.Check(chflags(Unix.Z(temp), flags), "chflags");
            SetTimes(temp, st);
            Unix.Sync(temp);

            if (!Stat(temp, out made) || !cleanup.SameFile(made) || ((made.Flags & UF_COMPRESSED) != 0) != compress)
                return (Outcome.Failed, L.N("doğrulanamadı"));
            if (!Unix.SameContent(path, temp, out string digest, ct)) return (Outcome.Failed, L.N("doğrulanamadı"));
            // From here RomRedux opens neither file again: every write the kernel reports is another program's.
            using var watch = Watcher.On(path, temp);
            // This records intent, not completion. Recovery distinguishes the two by inode.
            // A reader can arrive while we wait for the journal lock or flush it to disk.
            ct.ThrowIfCancellationRequested();
            Unix.Journal.Swapping(temp, path, made, st, digest);
            var retry = new BusyRetry();
            if (!ReadyToSwap(path, st, temp, made, watch, ref retry, ct)) return (Outcome.Failed, L.N("kullanımda"));
            ct.ThrowIfCancellationRequested();
            watch.Poll();
            if (protection?.Denies(path) ?? !Engine.SafePath(path)) return (Outcome.Failed, L.N("doğrulanamadı"));
            if (watch.Original || watch.Copy ||
                !Stat(path, out FileStat source) || !st.Untouched(source) ||
                !Stat(temp, out FileStat ready) || !made.Untouched(ready)) return (Outcome.Failed, L.N("kullanımda"));
            Unix.Check(Exchange(temp, path), "renamex_np");
            exchanged = true;
            var result = Unix.CompleteSwap(path, st, temp, made, watch, ref retry, ct);
            if (result.Item1 == Outcome.Changed) installed?.Invoke(TargetKey(made));
            return result;
        }
        finally
        {
            if (!exchanged) Unix.Delete(temp, cleanup);
        }
    }

    // Spotlight can acquire the original between the last reader check and the exchange.
    // Wait only on a known holder, with both unchanged files present and watched. No second rewrite.
    internal static bool ReleasedAfterSwap(string path, FileStat current, string temp, FileStat old, Watcher watch,
        ref BusyRetry retry, CancellationToken ct)
    {
        while (true)
        {
            int holders = HolderBytes(temp);
            if (holders <= 0) return holders == 0;
            watch.Poll();
            if (watch.Original || watch.Copy || !Engine.SafePath(path) || !Stat(path, out var visible) ||
                !current.Untouched(visible) || !Stat(temp, out var prior) || !old.Untouched(prior)) return false;
            // Cancellation ends the wait, never the checks needed to restore the original safely.
            try { if (!retry.Wait(ct)) return false; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
        }
    }

    /// <summary>A short-lived reader (for example Spotlight) can finish while both files stay under watch.
    /// A write, a replacement, a metadata change or a failed check always ends the attempt.</summary>
    static bool ReadyToSwap(string path, FileStat original, string temp, FileStat copy, Watcher watch,
        ref BusyRetry retry, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (!Engine.SafePath(path) || !StillSame(path, original) || !StillSame(temp, copy)) return false;
            int copyHolders = HolderBytes(temp);
            int holders = HolderBytes(path);
            if (copyHolders < 0 || holders < 0 || !Engine.SafePath(path) ||
                !StillSame(path, original) || !StillSame(temp, copy)) return false;
            watch.Poll();
            if (watch.Original || watch.Copy) return false;
            if (holders == 0 && copyHolders == 0) return true;
            if (!retry.Wait(ct)) return false;
        }

        static bool StillSame(string name, FileStat before) =>
            Stat(name, out FileStat now) && before.Untouched(now);
    }

    // decmpfs types: the data sits beside the header in the attribute, or in the resource fork.
    const uint ZlibInline = 3, ZlibResource = 4, LzvnInline = 7, LzvnResource = 8, LzfseInline = 11, LzfseResource = 12;
    // ZLIB's fork is an old-style resource file: a 256-byte header, the block list from 0x104, and this map at the end.
    const int ZlibHeader = 0x100, ZlibBlocksAt = 0x104;
    static ReadOnlySpan<byte> ZlibTrailer =>
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0x00, 0x1C, 0x00, 0x32, 0x00, 0x00, 0x63, 0x6D, 0x70, 0x66, 0x00, 0x00, 0x00, 0x0A,
        0x00, 0x01, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
    ];
    const int InlineLimit = 3802 - 16;
    const long MaxSize = int.MaxValue;
    const string DecmpfsName = "com.apple.decmpfs", ResourceForkName = "com.apple.ResourceFork";

    /// <summary>
    /// Writes the decmpfs form of the original into the empty copy: a 16-byte header in com.apple.decmpfs and,
    /// unless the whole file fits beside the header, 64 KB blocks in the resource fork after a table of where
    /// each starts. ZLIB keeps its own older fork layout: a start and a length per block, counted from 0x104.
    /// Returns false when the compressed form would not be smaller.
    /// </summary>
    static bool WriteCompressed(string path, string temp, long size, Algorithm method)
    {
        bool zlib = method == Algorithm.Zlib;
        (uint inline, uint resource) = method switch
        {
            Algorithm.Zlib => (ZlibInline, ZlibResource),
            Algorithm.Lzvn => (LzvnInline, LzvnResource),
            _ => (LzfseInline, LzfseResource),
        };
        int blocks = (int)((size + ChunkSize - 1) / ChunkSize);
        var input = new byte[ChunkSize];
        var output = new byte[ChunkSize + 4096];
        using var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.SequentialScan);

        var header = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x636D7066);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(8), (ulong)size);

        if (blocks == 1)
        {
            int n = from.ReadAtLeast(input, (int)size, throwOnEndOfStream: true);
            int packed = Encode(input.AsSpan(0, n), output, method);
            if (packed == 0 || packed >= size) return false;
            if (packed <= InlineLimit)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), inline);
                SetAttribute(temp, DecmpfsName, [.. header, .. output.AsSpan(0, packed)]);
                return true;
            }
            from.Position = 0;
        }

        // The table holds one start per block and the end of the last; Mac's own byte order, little-endian on both chips.
        var table = new byte[zlib ? ZlibBlocksAt + 4 + blocks * 8 : (blocks + 1) * 4];
        long at = table.Length;
        using (var fork = new FileStream(temp + "/..namedfork/rsrc", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1 << 16))
        {
            fork.Position = table.Length;
            for (int i = 0; i < blocks; i++)
            {
                int want = (int)Math.Min(ChunkSize, size - (long)i * ChunkSize);
                int n = from.ReadAtLeast(input, want, throwOnEndOfStream: true);
                if (n != want) throw new IOException(L.N("dosya okunurken kısaldı"));
                int packed = Encode(input.AsSpan(0, n), output, method);
                if (packed == 0) throw new IOException(L.N("sıkıştırma kütüphanesi bir bloğu yazamadı"));
                if (zlib)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(ZlibBlocksAt + 4 + i * 8), (uint)(at - ZlibBlocksAt));
                    BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(ZlibBlocksAt + 8 + i * 8), (uint)packed);
                }
                else BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(i * 4), (uint)at);
                fork.Write(output, 0, packed);
                at += packed;
                if (at >= size) return false;
            }
            if (zlib)
            {
                // Big-endian, as resource files are; only the block list is little-endian.
                fork.Write(ZlibTrailer);
                BinaryPrimitives.WriteUInt32BigEndian(table, ZlibHeader);
                BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(4), (uint)at);
                BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(8), (uint)(at - ZlibHeader));
                BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(12), (uint)ZlibTrailer.Length);
                BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(ZlibHeader), (uint)(at - ZlibBlocksAt));
                BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(ZlibBlocksAt), (uint)blocks);
                at += ZlibTrailer.Length;
            }
            else BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(blocks * 4), (uint)at);
            fork.Position = 0;
            fork.Write(table);
            fork.Flush(flushToDisk: true);
        }
        if (at + 16 >= size) return false;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), resource);
        SetAttribute(temp, DecmpfsName, header);
        return true;
    }

    // A block LZFSE cannot shrink comes out as its own stored form, a few bytes longer: the output has room for that.
    // ZLIB and LZVN have no stored form of their own: a block they cannot shrink is written as it is after one
    // marker byte, 0xFF for ZLIB and 0x06 for LZVN. The kernel reads the result back before any file changes place.
    internal static unsafe int Encode(ReadOnlySpan<byte> input, byte[] output, Algorithm method = Algorithm.Lzfse)
    {
        if (method == Algorithm.Zlib)
        {
            int n = 0;
            try
            {
                using var to = new MemoryStream(output, 0, output.Length, writable: true);
                using (var z = new System.IO.Compression.ZLibStream(to,
                    new System.IO.Compression.ZLibCompressionOptions { CompressionLevel = 5 }, leaveOpen: true)) z.Write(input);
                n = (int)to.Position;
            }
            catch (NotSupportedException) { }
            return n > 0 && n <= input.Length ? n : Stored(input, output, 0xFF);
        }
        int packed;
        fixed (byte* src = input)
        fixed (byte* dst = output)
            packed = (int)compression_encode_buffer(dst, (nuint)output.Length, src, (nuint)input.Length, null,
                method == Algorithm.Lzvn ? COMPRESSION_LZVN : COMPRESSION_LZFSE);
        return method == Algorithm.Lzvn && (packed == 0 || packed > input.Length) ? Stored(input, output, 0x06) : packed;

        static int Stored(ReadOnlySpan<byte> input, byte[] output, byte marker)
        {
            output[0] = marker;
            input.CopyTo(output.AsSpan(1));
            return input.Length + 1;
        }
    }

    // ---------------------------------------------------------------- extended attributes and ACL

    static void CopyAttributes(string from, string to)
    {
        byte[] f = Unix.Z(from), t = Unix.Z(to);
        // Without XATTR_SHOWCOMPRESSION the list leaves out decmpfs and a compressed file's resource fork.
        long size = listxattr(f, null, 0, XATTR_NOFOLLOW);
        if (size < 0) throw new UnixError(Unix.Errno, "listxattr");
        if (size == 0) return;
        var names = new byte[size];
        size = listxattr(f, names, (nuint)names.Length, XATTR_NOFOLLOW);
        if (size < 0) throw new UnixError(Unix.Errno, "listxattr");
        foreach (string name in Encoding.UTF8.GetString(names, 0, (int)size).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (name is DecmpfsName or ResourceForkName) continue;
            byte[] n = Unix.Z(name);
            long length = getxattr(f, n, null, 0, 0, XATTR_NOFOLLOW);
            if (length < 0) throw new UnixError(Unix.Errno, "getxattr " + name);
            var value = new byte[length];
            length = getxattr(f, n, value, (nuint)value.Length, 0, XATTR_NOFOLLOW);
            if (length < 0) throw new UnixError(Unix.Errno, "getxattr " + name);
            if (setxattr(t, n, value, (nuint)length, 0, XATTR_NOFOLLOW) != 0)
                throw new IOException(L.NF("ek bilgi kopyalanamadı: {0}", $"{name} (errno {Unix.Errno})"));
        }
    }

    static bool HasAttribute(string path, string name) =>
        getxattr(Unix.Z(path), Unix.Z(name), null, 0, 0, XATTR_NOFOLLOW | XATTR_SHOWCOMPRESSION) >= 0;

    static void SetAttribute(string path, string name, byte[] value) =>
        Unix.Check(setxattr(Unix.Z(path), Unix.Z(name), value, (nuint)value.Length, 0, XATTR_NOFOLLOW), "setxattr " + name);

    static void CopyAcl(string from, string to)
    {
        IntPtr acl = acl_get_link_np(Unix.Z(from), ACL_TYPE_EXTENDED);
        if (acl == IntPtr.Zero) return;
        try
        {
            if (acl_set_link_np(Unix.Z(to), ACL_TYPE_EXTENDED, acl) != 0) throw new IOException(L.NF("ACL kopyalanamadı: {0}", $"errno {Unix.Errno}"));
        }
        finally
        {
            acl_free(acl);
        }
    }

    // ---------------------------------------------------------------- file facts

    const uint UF_COMPRESSED = 0x20, UF_IMMUTABLE = 0x2, UF_APPEND = 0x4;
    const uint SF_IMMUTABLE = 0x20000, SF_APPEND = 0x40000, SF_RESTRICTED = 0x80000, SF_NOUNLINK = 0x100000, SF_DATALESS = 0x40000000;
    const uint Locked = UF_IMMUTABLE | UF_APPEND | SF_IMMUTABLE | SF_APPEND | SF_RESTRICTED | SF_NOUNLINK;
    const ulong EF_MAY_SHARE_BLOCKS = 0x1, EF_IS_PURGEABLE = 0x8, EF_IS_SPARSE = 0x10;

    /// <summary>lstat; false when the file cannot be seen (errno says why).</summary>
    public static unsafe bool Stat(string path, out FileStat st)
    {
        byte* b = stackalloc byte[144];
        byte[] p = Unix.Z(path);
        int r = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? lstat_x64(p, b) : lstat_arm64(p, b);
        if (r != 0)
        {
            st = default;
            return false;
        }
        st = new FileStat(
            Mode: *(ushort*)(b + 4), Links: *(ushort*)(b + 6), Inode: *(ulong*)(b + 8), Device: (uint)*(int*)b,
            Owner: *(uint*)(b + 16), Group: *(uint*)(b + 20), Size: *(long*)(b + 96), Blocks: *(long*)(b + 104), Flags: *(uint*)(b + 116),
            AccessSec: *(long*)(b + 32), AccessNsec: *(long*)(b + 40), ModifySec: *(long*)(b + 48), ModifyNsec: *(long*)(b + 56),
            BirthSec: *(long*)(b + 80), BirthNsec: *(long*)(b + 88), ChangeSec: *(long*)(b + 64), ChangeNsec: *(long*)(b + 72));
        return true;
    }

    /// <summary>What getattrlist says: bytes the file takes with all its forks, and the APFS extended flags.</summary>
    static unsafe (long Allocated, ulong ExtFlags) Attributes(string path)
    {
        var list = new AttrList
        {
            BitmapCount = 5,
            Common = ATTR_CMN_RETURNED_ATTRS,
            File = ATTR_FILE_ALLOCSIZE,
            Fork = ATTR_CMNEXT_EXT_FLAGS,
        };
        byte* b = stackalloc byte[64];
        if (getattrlist(Unix.Z(path), &list, b, 64, FSOPT_NOFOLLOW | FSOPT_ATTR_CMN_EXTENDED) != 0) return (-1, 0);
        // After the length: the returned set (common, volume, dir, file, fork), then the values in that order.
        uint file = *(uint*)(b + 4 + 12), fork = *(uint*)(b + 4 + 16);
        int at = 24;
        long allocated = -1;
        ulong ext = 0;
        if ((file & ATTR_FILE_ALLOCSIZE) != 0)
        {
            allocated = Unsafe(b + at);
            at += 8;
        }
        if ((fork & ATTR_CMNEXT_EXT_FLAGS) != 0) ext = (ulong)Unsafe(b + at);
        return (allocated, ext);
    }

    static unsafe long Unsafe(byte* p) => BinaryPrimitives.ReadInt64LittleEndian(new ReadOnlySpan<byte>(p, 8));

    /// <summary>Gives the copy the original's access, modification and creation times, to the nanosecond.</summary>
    static unsafe void SetTimes(string path, FileStat st)
    {
        long* times = stackalloc long[4] { st.AccessSec, st.AccessNsec, st.ModifySec, st.ModifyNsec };
        Unix.Check(utimensat(AT_FDCWD, Unix.Z(path), times, AT_SYMLINK_NOFOLLOW), "utimensat");
        var list = new AttrList { BitmapCount = 5, Common = ATTR_CMN_CRTIME };
        long* birth = stackalloc long[2] { st.BirthSec, st.BirthNsec };
        Unix.Check(setattrlist(Unix.Z(path), &list, birth, 16, FSOPT_NOFOLLOW), "setattrlist");
    }

    /// <summary>proc_listpidspath returns the number of bytes of process IDs, or -1 on error.</summary>
    static unsafe int HolderBytes(string path)
    {
        int* pids = stackalloc int[16];
        return proc_listpidspath(PROC_ALL_PIDS, 0, Unix.Z(path), PROC_LISTPIDSPATH_EXCLUDE_EVTONLY, pids, 16 * sizeof(int));
    }

    // During rollback or recovery, only a successful empty result lets us discard a file.
    static bool InUse(string path) => HolderBytes(path) != 0;

    /// <summary>Some program of this user holds the file open; the journal waits for it before settling a copy.</summary>
    public static bool HeldOpen(string path) => InUse(path);

    /// <summary>
    /// The kernel's own notice (kqueue) of any program, of any user, writing to the original or the copy.
    /// It holds the files by event-only handles, which follow the files across the change and count as no use.
    /// </summary>
    internal sealed class Watcher : IDisposable
    {
        int kq = -1, original = -1, copy = -1;
        public bool Original { get; private set; }
        public bool Copy { get; private set; }

        public static unsafe Watcher On(string originalPath, string copyPath)
        {
            var w = new Watcher();
            try
            {
                w.kq = kqueue();
                if (w.kq < 0) throw new UnixError(Unix.Errno, "kqueue");
                w.original = open(Unix.Z(originalPath), O_EVTONLY | O_NOFOLLOW | O_CLOEXEC);
                if (w.original < 0) throw new UnixError(Unix.Errno, "open");
                w.copy = open(Unix.Z(copyPath), O_EVTONLY | O_NOFOLLOW | O_CLOEXEC);
                if (w.copy < 0) throw new UnixError(Unix.Errno, "open");
                KEvent* changes = stackalloc KEvent[2];
                changes[0] = new KEvent { Ident = (nuint)w.original, Filter = EVFILT_VNODE, Flags = EV_ADD | EV_CLEAR, FFlags = NOTE_WRITE | NOTE_EXTEND };
                changes[1] = new KEvent { Ident = (nuint)w.copy, Filter = EVFILT_VNODE, Flags = EV_ADD | EV_CLEAR, FFlags = NOTE_WRITE | NOTE_EXTEND };
                if (kevent(w.kq, changes, 2, null, 0, null) < 0) throw new UnixError(Unix.Errno, "kevent");
                return w;
            }
            catch
            {
                w.Dispose();
                throw;
            }
        }

        /// <summary>Takes what has come without waiting; a failed look counts as seen on both.</summary>
        public unsafe void Poll()
        {
            KEvent* events = stackalloc KEvent[8];
            long* zero = stackalloc long[2] { 0, 0 };
            while (true)
            {
                int n = kevent(kq, null, 0, events, 8, zero);
                if (n < 0)
                {
                    Original = Copy = true;
                    return;
                }
                for (int i = 0; i < n; i++)
                {
                    if (events[i].Ident == (nuint)original) Original = true;
                    else if (events[i].Ident == (nuint)copy) Copy = true;
                }
                if (n < 8) return;
            }
        }

        public void Dispose()
        {
            foreach (int fd in new[] { copy, original, kq })
            {
                if (fd >= 0) close(fd);
            }
            kq = original = copy = -1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KEvent
    {
        public nuint Ident;
        public short Filter;
        public ushort Flags;
        public uint FFlags;
        public nint Data;
        public nint UData;
    }

    // ---------------------------------------------------------------- libc

    [StructLayout(LayoutKind.Sequential)]
    struct AttrList
    {
        public ushort BitmapCount;
        public ushort Reserved;
        public uint Common, Volume, Dir, File, Fork;
    }

    const uint ATTR_CMN_RETURNED_ATTRS = 0x80000000, ATTR_CMN_CRTIME = 0x200, ATTR_FILE_ALLOCSIZE = 0x4, ATTR_CMNEXT_EXT_FLAGS = 0x200;
    const uint FSOPT_NOFOLLOW = 0x1, FSOPT_ATTR_CMN_EXTENDED = 0x20;
    const int XATTR_NOFOLLOW = 0x1, XATTR_SHOWCOMPRESSION = 0x20;
    const uint RENAME_SWAP = 0x2;
    const int ACL_TYPE_EXTENDED = 0x100;
    const int AT_FDCWD = -2, AT_SYMLINK_NOFOLLOW = 0x20;
    const uint PROC_ALL_PIDS = 1, PROC_LISTPIDSPATH_EXCLUDE_EVTONLY = 0x2;
    const int COMPRESSION_LZFSE = 0x801, COMPRESSION_LZVN = 0x900;
    const int O_EVTONLY = 0x8000, O_NOFOLLOW = 0x100, O_CLOEXEC = 0x1000000;
    const short EVFILT_VNODE = -4;
    const ushort EV_ADD = 0x1, EV_CLEAR = 0x20;
    const uint NOTE_WRITE = 0x2, NOTE_EXTEND = 0x4;

    [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)] static extern unsafe int lstat_x64(byte[] path, byte* buf);
    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)] static extern unsafe int lstat_arm64(byte[] path, byte* buf);
    [DllImport("libc", SetLastError = true)] static extern unsafe int getattrlist(byte[] path, AttrList* list, void* buf, nuint size, uint options);
    [DllImport("libc", SetLastError = true)] static extern unsafe int setattrlist(byte[] path, AttrList* list, void* buf, nuint size, uint options);
    [DllImport("libc", SetLastError = true)] static extern int chflags(byte[] path, uint flags);
    [DllImport("libc", SetLastError = true)] static extern int open(byte[] path, int flags);
    [DllImport("libc", SetLastError = true)] static extern int close(int fd);
    [DllImport("libc", SetLastError = true)] static extern int kqueue();
    [DllImport("libc", SetLastError = true)] static extern unsafe int kevent(int kq, KEvent* changes, int nchanges, KEvent* events, int nevents, long* timeout);
    [DllImport("libc", SetLastError = true)] static extern int renamex_np(byte[] from, byte[] to, uint flags);
    [DllImport("libc", SetLastError = true)] static extern unsafe int utimensat(int dirfd, byte[] path, long* times, int flags);
    [DllImport("libc", SetLastError = true)] static extern long listxattr(byte[] path, byte[]? names, nuint size, int options);
    [DllImport("libc", SetLastError = true)] static extern long getxattr(byte[] path, byte[] name, byte[]? value, nuint size, uint position, int options);
    [DllImport("libc", SetLastError = true)] static extern int setxattr(byte[] path, byte[] name, byte[] value, nuint size, uint position, int options);
    [DllImport("libc", SetLastError = true)] static extern IntPtr acl_get_link_np(byte[] path, int type);
    [DllImport("libc", SetLastError = true)] static extern int acl_set_link_np(byte[] path, int type, IntPtr acl);
    [DllImport("libc")] static extern int acl_free(IntPtr acl);
    [DllImport("libc", SetLastError = true)] static extern unsafe int proc_listpidspath(uint type, uint typeinfo, byte[] path, uint pathflags, int* buffer, int size);
    [DllImport("/usr/lib/libcompression.dylib")] static extern unsafe nuint compression_encode_buffer(byte* dst, nuint dstSize, byte* src, nuint srcSize, void* scratch, int algorithm);
}
#endif
