using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace RomRedux;

// Windows' own transparent file compression (WOF), the one `compact /exe` uses.
// A compressed file reads back byte for byte the same; a write to it undoes the compression.
// The members above the WOF calls are what the shared engine asks of every system it runs on.
static class Native
{
    public const int NotBeneficial = unchecked((int)0x80070158);
    public const int NotExternallyBacked = 342;

    const uint WofProviderFile = 2;
    const uint FsctlDeleteExternalBacking = 0x90314;

    // ---------------------------------------------------------------- what the engine asks

    public const int ClusterSize = 4096;

    /// <summary>WOF compresses a file in independent blocks of this size; the scan's estimate packs its samples the same way.</summary>
    public const int ChunkSize = 32 * 1024;

    /// <summary>Windows says how much each file takes on the disk, so a run's gain is counted file by file.</summary>
    public const bool PerFileSizes = true;

    public const StringComparison PathComparison = StringComparison.OrdinalIgnoreCase;

    /// <summary>Folders no run ever enters, whatever the user picks.</summary>
    public static readonly string[] BuiltInProtected =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Path.Combine(
            Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "WindowsApps"),
    ];

    public static bool IsProtectedName(string name) =>
        name.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase);

    // Folders that only hold other programs' or people's folders: the scan looks at their children one by one.
    static readonly Regex Container = new(
        @"^[A-Z]:\\(Program Files|Program Files \(x86\)|ProgramData|Users(\\[^\\]+(\\AppData(\\(Local(\\Programs)?|Roaming|LocalLow))?)?)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Windows' own working folders: never offered, though the user may still add them by hand.
    static readonly Regex NeverSuggested = new(
        @"\\AppData\\Local\\(Temp|Packages|Microsoft)$|^[A-Z]:\\ProgramData\\Microsoft$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsContainer(string normalizedPath) => Container.IsMatch(normalizedPath);

    public static bool IsNeverSuggested(string path) => NeverSuggested.IsMatch(path);

    /// <summary>Where a scan of the whole computer starts: every NTFS drive in or on it.</summary>
    public static IEnumerable<string> ScanRoots()
    {
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            bool ntfs = false;
            try { ntfs = drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady && drive.DriveFormat == "NTFS"; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (ntfs) yield return drive.Name;
        }
    }

    /// <summary>
    /// Whether a drive is one that gets plugged in and pulled out. Windows calls a USB hard disk or SSD "fixed", so the
    /// connection itself is asked for. Needs no rights and opens nothing for reading; without an answer it is an inner one.
    /// </summary>
    public static unsafe bool IsExternal(DriveInfo drive)
    {
        if (drive.DriveType == DriveType.Removable) return true;
        if (drive.DriveType != DriveType.Fixed) return false;
        using var volume = CreateFileW(@"\\.\" + drive.Name.TrimEnd('\\'), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid) return false;
        uint* query = stackalloc uint[3] { 0, 0, 0 }; // the standard description of the device
        uint* answer = stackalloc uint[256];
        return DeviceIoControl(volume, 0x2D1400, (IntPtr)query, 12, (IntPtr)answer, 1024, out uint got, IntPtr.Zero) && got >= 32
            && IsExternalBus(answer[7]);
    }

    /// <summary>FireWire, USB and SD, in Windows' own numbers.</summary>
    internal static bool IsExternalBus(uint bus) => bus is 4 or 7 or 12;

    /// <summary>The drive a path is on, as <see cref="DriveInfo"/> takes it.</summary>
    public static string VolumeOf(string path) => Path.GetPathRoot(path)!;

    /// <summary>Nothing to do: Windows reports a file's new size as soon as it is compressed.</summary>
    public static void Flush(string volume) { }

    const uint DirectoryAccess = 0x02000000, NoFollow = 0x00200000;

    public static bool Identity(string path, bool follow, out NodeId id, out bool directory, out uint links) =>
        ReadIdentity(path, follow, false, out id, out directory, out links, out _);

    internal static string? TargetKey(string path)
    {
        using var h = CreateFileW(LongPath(path), 0, 7, IntPtr.Zero, 3, DirectoryAccess | NoFollow, IntPtr.Zero);
        if (h.IsInvalid || !TryStamp(h, out var stamp, allowDirectory: true) || stamp.Created <= 0 ||
            (stamp.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x400000)) != 0)
            return null;
        bool folder = (stamp.Attributes & FileAttributes.Directory) != 0;
        if (!folder && stamp.Links != 1) return null;
        return RepeatTarget.Key(stamp.Id, folder, stamp.Created, 0);
    }

    // Query the volume path and identity through one handle. In particular, a
    // concurrent rename cannot give us the ID of one folder and the name of another.
    public static bool ReadIdentity(string path, bool follow, bool readName, out NodeId id, out bool directory,
        out uint links, out string? name)
    {
        name = null;
        id = default;
        directory = false;
        links = 0;
        using var h = CreateFileW(LongPath(path), 0, 7, IntPtr.Zero, 3,
            DirectoryAccess | (follow ? 0 : NoFollow), IntPtr.Zero);
        if (h.IsInvalid || !GetFileInformationByHandleEx(h, 18, out FileIdInfo key, Marshal.SizeOf<FileIdInfo>()) ||
            !GetFileInformationByHandleEx(h, 1, out FileStandardInfo size, Marshal.SizeOf<FileStandardInfo>()) ||
            size.DeletePending != 0) return false;
        id = new(key.Volume, key.Low, key.High);
        directory = size.Directory != 0;
        links = size.Links;
        if (readName) name = FinalName(h);
        return true;
    }

    // A drive letter may name a subtree of a second drive. Compare kernel volume
    // names so that a substitution below a protected root still matches that root.
    static string? FinalName(SafeFileHandle h)
    {
        var name = new StringBuilder(512);
        uint length = GetFinalPathNameByHandleW(h, name, (uint)name.Capacity, 2);
        if (length >= name.Capacity && length <= 32768)
        {
            name.EnsureCapacity((int)length + 1);
            length = GetFinalPathNameByHandleW(h, name, (uint)name.Capacity, 2);
        }
        return length > 0 && length < name.Capacity ? name.ToString().TrimEnd('\\') : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, StringBuilder name, uint size, uint flags);

    /// <summary>
    /// Ask for metadata without requesting access to the contents. A second NTFS name may refer
    /// to a protected file. It must not be sampled for a saving estimate or queued for modification.
    /// </summary>
    public static (long OnDisk, bool Compressed, bool Blocked) Probe(string path, long length) =>
        Inspect(path, length, out _);

    public static (long OnDisk, bool Compressed, bool Blocked) Inspect(string path, long length, out FileVersion version) =>
        InspectMeasured(path, length, out version, out _);

    internal static (long OnDisk, bool Compressed, bool Blocked) InspectMeasured(string path, long length,
        out FileVersion version, out bool reliable)
    {
        reliable = false;
        version = default;
        const uint ShareAll = 7, OpenExisting = 3, OpenReparsePoint = 0x00200000;
        using var meta = CreateFileW(LongPath(path), 0, ShareAll, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero);
        if (meta.IsInvalid || !TryStamp(meta, out var stamp) || stamp.Length != length)
            return (length, false, true);
        version = stamp.Version;
        // Through the same handle: asking by name would open the file a second time.
        long onDisk = GetFileInformationByHandleEx(meta, 8, out FileCompressionInfo stored, Marshal.SizeOf<FileCompressionInfo>()) ? stored.Size : -1;
        reliable = onDisk >= 0;
        if (!reliable) onDisk = length;
        return (onDisk, onDisk < length, stamp.Links != 1 || (stamp.Attributes & FileAttributes.Directory) != 0);
    }

    internal static (Outcome, string?) CompressFile(string path, Algorithm algorithm, CancellationToken ct = default,
        FileVersion? expected = null, Protection? protection = null) =>
        ChangeFile(path, algorithm, ct, expected, protection);

    internal static (Outcome, string?) DecompressFile(string path, CancellationToken ct = default,
        FileVersion? expected = null, Protection? protection = null) =>
        ChangeFile(path, null, ct, expected, protection);

    // A zero-access handle can identify even an exclusively opened file. Never hold it while waiting.
    // Only the exclusive data handle, checked against that identity, is handed to WOF.
    static (Outcome, string?) ChangeFile(string path, Algorithm? algorithm, CancellationToken ct,
        FileVersion? expected, Protection? protection)
    {
        const uint GenericRead = 0x80000000, ShareAll = 7, OpenExisting = 3, OpenReparsePoint = 0x00200000;
        const FileAttributes leaveAlone = FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x400000;
        var retry = new BusyRetry();
        FileStamp? original = null;
        string name = LongPath(path);
        bool attached = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            using (var meta = CreateFileW(name, 0, ShareAll, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero))
            {
                if (meta.IsInvalid || !TryStamp(meta, out var stamp)) return Failure(Marshal.GetLastPInvokeError());
                if (original.HasValue && original.Value != stamp) return (Outcome.Failed, L.N("kullanımda"));
                if (expected is { } queued && stamp.Version != queued)
                    return (Outcome.Failed, L.N("yeni değişti, sonra yeniden dene"));
                if ((stamp.Attributes & leaveAlone) != 0 || stamp.Links != 1) return (Outcome.Skipped, null);
                original = stamp;
            }

            int error;
            using (var file = CreateFileW(name, GenericRead, 0, IntPtr.Zero, OpenExisting, OpenReparsePoint, IntPtr.Zero))
            {
                if (file.IsInvalid) error = Marshal.GetLastPInvokeError();
                else
                {
                    if (!TryStamp(file, out var current)) return Failure(Marshal.GetLastPInvokeError());
                    // A refusal is not a busy file: only the latter is worth another try by itself.
                    if (protection?.Denies(path) ?? !Engine.SafePath(path)) return (Outcome.Failed, L.N("doğrulanamadı"));
                    if (current != original.Value) return (Outcome.Failed, L.N("kullanımda"));
                    ct.ThrowIfCancellationRequested();
                    if (algorithm is { } method)
                    {
                        int hr = Compress(file, method);
                        if (hr == NotBeneficial) return (Outcome.NoGain, null);
                        // WOF returns HRESULTs. Only unwrap ones produced from Win32 errors.
                        error = (uint)hr >> 16 == 0x8007 ? hr & 0xFFFF : hr;
                    }
                    else
                    {
                        error = Decompress(file);
                        if (error == NotExternallyBacked) return (Outcome.Skipped, null);
                    }
                    if (error == 0) return (Outcome.Changed, null);
                }
            }
            // ERROR_INVALID_FUNCTION: nothing on this drive answers the request, because WOF is not attached to it.
            if (error == 1 && algorithm != null && !attached)
            {
                attached = true;
                switch (AttachWof(VolumeOf(path)))
                {
                    case WofAttach.Ready: continue;
                    case WofAttach.NeedsAdmin: return (Outcome.Failed, Engine.DriveReason);
                }
            }
            // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION, ERROR_USER_MAPPED_FILE.
            if (error is not (32 or 33 or 1224)) return Failure(error);
            if (!retry.Wait(ct)) return (Outcome.Failed, L.N("kullanımda"));
        }

        static (Outcome, string?) Failure(int error) => error switch
        {
            2 or 3 => (Outcome.Failed, L.N("artık yok")),
            5 => (Outcome.Denied, Engine.DeniedReason),
            _ => (Outcome.Failed, L.NF("hata {0}", error < 0 ? $"0x{error:X8}" : error.ToString())),
        };
    }

    readonly record struct FileStamp(NodeId Id, long Length, uint Links, long Created, long Written,
        long Changed, FileAttributes Attributes)
    {
        public FileVersion Version => new(Id, Length, Written, Changed, Created, Links, (uint)Attributes);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileIdInfo { public ulong Volume, Low, High; }
    [StructLayout(LayoutKind.Sequential)]
    struct FileStandardInfo { public long Allocation, Length; public uint Links; public byte DeletePending, Directory; }
    [StructLayout(LayoutKind.Sequential)]
    struct FileCompressionInfo { public long Size; public ushort Format; public byte Unit, Chunk, Cluster, Reserved1, Reserved2, Reserved3; }
    [StructLayout(LayoutKind.Sequential)]
    struct FileBasicInfo { public long Created, Accessed, Written, Changed; public FileAttributes Attributes; }

    internal readonly record struct Listed(string Name, FileAttributes Attributes, long Length, long Allocated, ulong Id);

    /// <summary>
    /// The entries of one folder with the sizes and ids the folder itself holds, so no file has to be opened for them.
    /// Links and files that are not on this disk are left out. Throws when the folder cannot be read to its end.
    /// </summary>
    internal static unsafe List<Listed> List(string dir)
    {
        const uint ListDirectory = 1, ShareAll = 7, OpenExisting = 3, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
        const int FileIdExtdDirectoryInfo = 19, NoMoreFiles = 18, WofTag = unchecked((int)0x80000017);
        const FileAttributes Elsewhere = FileAttributes.Offline | (FileAttributes)0x400000;
        using var folder = CreateFileW(LongPath(dir), ListDirectory, ShareAll, IntPtr.Zero, OpenExisting,
            BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (folder.IsInvalid) throw new IOException(dir, Marshal.GetLastPInvokeError());
        var found = new List<Listed>();
        long[] room = System.Buffers.ArrayPool<long>.Shared.Rent(8192);
        try
        {
            fixed (long* start = room)
                while (true)
                {
                    if (!GetFileInformationByHandleEx(folder, FileIdExtdDirectoryInfo, start, room.Length * sizeof(long)))
                    {
                        int error = Marshal.GetLastPInvokeError();
                        return error == NoMoreFiles ? found : throw new IOException(dir, error);
                    }
                    for (byte* at = (byte*)start; ; at += *(int*)at)
                    {
                        var attributes = *(FileAttributes*)(at + 56);
                        var name = new ReadOnlySpan<char>(at + 88, *(int*)(at + 60) / sizeof(char));
                        bool link = (attributes & FileAttributes.ReparsePoint) != 0 && *(int*)(at + 68) != WofTag;
                        if (!link && (attributes & Elsewhere) == 0 && name is not "." and not "..")
                            found.Add(new(name.ToString(), attributes, *(long*)(at + 40), *(long*)(at + 48),
                                *(ulong*)(at + 72) ^ *(ulong*)(at + 80) * 0x9E3779B97F4A7C15));
                        if (*(int*)at == 0) break;
                    }
                }
        }
        finally { System.Buffers.ArrayPool<long>.Shared.Return(room); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern unsafe bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, void* info, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, out FileIdInfo info, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, out FileStandardInfo info, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, out FileBasicInfo info, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, out FileCompressionInfo info, int size);

    static bool TryStamp(SafeFileHandle handle, out FileStamp stamp, bool allowDirectory = false)
    {
        stamp = default;
        if (!GetFileInformationByHandleEx(handle, 18, out FileIdInfo id, Marshal.SizeOf<FileIdInfo>()) ||
            !GetFileInformationByHandleEx(handle, 1, out FileStandardInfo size, Marshal.SizeOf<FileStandardInfo>()) ||
            !GetFileInformationByHandleEx(handle, 0, out FileBasicInfo times, Marshal.SizeOf<FileBasicInfo>())) return false;
        if (size.DeletePending != 0 || (!allowDirectory && size.Directory != 0)) return false;
        stamp = new(new(id.Volume, id.Low, id.High), size.Length, size.Links, times.Created, times.Written, times.Changed, times.Attributes);
        return true;
    }

    // ---------------------------------------------------------------- WOF

    // WOF_FILE_COMPRESSION_INFO_V1: the version header is added by WofSetFileDataLocation itself.
    [StructLayout(LayoutKind.Sequential)]
    struct WofFileCompressionInfoV1
    {
        public uint Algorithm;
        public uint Flags;
    }

    internal enum WofAttach { Ready, NeedsAdmin, Failed }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct TokenPrivilege { public uint Count; public long Luid; public uint Attributes; }

    [DllImport("FltLib.dll", CharSet = CharSet.Unicode)]
    static extern int FilterAttach(string filter, string volume, string? instance, uint nameLength, IntPtr createdName);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool LookupPrivilegeValueW(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, bool disableAll, ref TokenPrivilege state, uint length, out TokenPrivilege previous, out uint returned);

    static readonly object attaching = new();

    /// <summary>
    /// Attaches Windows' compression filter to a drive. Windows may attach it only to its own drive until another
    /// one holds a compressed file. Needs administrator rights; a drive that already has it counts as ready.
    /// </summary>
    internal static WofAttach AttachWof(string root)
    {
        const int nameCollision = unchecked((int)0x801F0012), altitudeCollision = unchecked((int)0x801F0011);
        const int accessDenied = unchecked((int)0x80070005), privilegeNotHeld = unchecked((int)0x80070522);
        lock (attaching)
        {
            using var allowed = new DriverLoad();
            try
            {
                return FilterAttach("Wof", root.TrimEnd('\\'), null, 0, IntPtr.Zero) switch
                {
                    0 or nameCollision or altitudeCollision => WofAttach.Ready,
                    accessDenied or privilegeNotHeld => WofAttach.NeedsAdmin,
                    _ => WofAttach.Failed,
                };
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return WofAttach.Failed; }
        }
    }

    /// <summary>
    /// An administrator holds SeLoadDriverPrivilege switched off. It is on only while this lives, then as it was before.
    /// Without it the attach is refused, which is the answer.
    /// </summary>
    internal sealed class DriverLoad : IDisposable
    {
        readonly SafeAccessTokenHandle? token;
        // Count stays 0 when nothing was changed: it was on already, or this user does not hold it.
        TokenPrivilege previous;
        internal bool Changed => previous.Count != 0;

        internal DriverLoad()
        {
            const uint adjustAndQuery = 0x28, enabled = 2;
            var state = new TokenPrivilege { Count = 1, Attributes = enabled };
            if (OpenProcessToken(new IntPtr(-1), adjustAndQuery, out token) && LookupPrivilegeValueW(null, "SeLoadDriverPrivilege", out state.Luid))
                AdjustTokenPrivileges(token, false, ref state, (uint)Marshal.SizeOf<TokenPrivilege>(), out previous, out _);
        }

        public void Dispose()
        {
            if (Changed) AdjustTokenPrivileges(token!, false, ref previous, (uint)Marshal.SizeOf<TokenPrivilege>(), out _, out _);
            token?.Dispose();
        }
    }

    [DllImport("WofUtil.dll")]
    static extern int WofSetFileDataLocation(SafeFileHandle file, uint provider, ref WofFileCompressionInfoV1 info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeviceIoControl(SafeFileHandle file, uint code, IntPtr inBuffer, uint inSize, IntPtr outBuffer, uint outSize, out uint returned, IntPtr overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetCompressedFileSizeW(string name, out uint high);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    /// <summary>
    /// Gives the taskbar an identity of our own. Without one it groups the window by the exe's path
    /// and keeps showing whatever icon it first remembered for that path.
    /// </summary>
    public static void NameForTaskbar(string id) => SetCurrentProcessExplicitAppUserModelID(id);

    /// <summary>Returns an HRESULT: 0 when the file is now compressed.</summary>
    public static int Compress(string path, Algorithm algorithm)
    {
        const int accessDenied = unchecked((int)0x80070005);
        if (!Engine.SafePath(path)) return accessDenied;
        using SafeFileHandle handle = File.OpenHandle(path);
        if (!TryStamp(handle, out var stamp) || stamp.Links != 1 || !Engine.SafePath(path)) return accessDenied;
        return Compress(handle, algorithm);
    }

    static int Compress(SafeFileHandle handle, Algorithm algorithm)
    {
        var info = new WofFileCompressionInfoV1 { Algorithm = (uint)algorithm, Flags = 0 };
        return WofSetFileDataLocation(handle, WofProviderFile, ref info, (uint)Marshal.SizeOf<WofFileCompressionInfoV1>());
    }

    /// <summary>Returns a Win32 error: 0 when the file is back to its plain form.</summary>
    static int Decompress(SafeFileHandle handle)
    {
        return DeviceIoControl(handle, FsctlDeleteExternalBacking, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero)
            ? 0
            : Marshal.GetLastWin32Error();
    }

    /// <summary>Bytes the file really takes on the disk; <paramref name="fallback"/> when Windows will not say.</summary>
    public static long SizeOnDisk(string path, long fallback)
    {
        uint low = GetCompressedFileSizeW(LongPath(path), out uint high);
        if (low == uint.MaxValue && Marshal.GetLastWin32Error() != 0) return fallback;
        return ((long)high << 32) | low;
    }

    internal static string LongPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path[2..];
        return @"\\?\" + path;
    }
}
