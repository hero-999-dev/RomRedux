using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace RomRedux;

// Windows' own transparent file compression (WOF), the one `compact /exe` uses.
// A compressed file reads back byte for byte the same; a write to it undoes the compression.
// The members above the WOF calls are what the shared engine asks of every system it runs on.
static class Native
{
    public const int NotBeneficial = unchecked((int)0x80070158);
    public const int AccessDenied = unchecked((int)0x80070005);
    public const int SharingViolation = unchecked((int)0x80070020);
    public const int UserMappedFile = unchecked((int)0x800704C8);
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

    /// <summary>Where a scan of the whole computer starts: the fixed NTFS drives.</summary>
    public static IEnumerable<string> ScanRoots()
    {
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            bool ntfs = false;
            try { ntfs = drive.DriveType == DriveType.Fixed && drive.IsReady && drive.DriveFormat == "NTFS"; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (ntfs) yield return drive.Name;
        }
    }

    /// <summary>The drive a path is on, as <see cref="DriveInfo"/> takes it.</summary>
    public static string VolumeOf(string path) => Path.GetPathRoot(path)!;

    /// <summary>Nothing to do: Windows reports a file's new size as soon as it is compressed.</summary>
    public static void Flush(string volume) { }

    /// <summary>
    /// What a run needs to know of a file before it starts. A file takes less room than its length only
    /// when it is compressed already (or sparse); Windows has no file the engine must leave alone here.
    /// </summary>
    public static (long OnDisk, bool Compressed, bool Blocked) Probe(string path, long length)
    {
        long onDisk = SizeOnDisk(path, length);
        return (onDisk, onDisk < length, false);
    }

    internal static (Outcome, string?) CompressFile(string path, Algorithm algorithm) => Compress(path, algorithm) switch
    {
        0 => (Outcome.Changed, null),
        NotBeneficial => (Outcome.Skipped, null),
        AccessDenied => (Outcome.Denied, Engine.DeniedReason),
        SharingViolation or UserMappedFile => (Outcome.Failed, L.N("kullanımda")),
        int hr => (Outcome.Failed, L.NF("hata {0}", $"0x{hr:X8}")),
    };

    internal static (Outcome, string?) DecompressFile(string path) => Decompress(path) switch
    {
        0 => (Outcome.Changed, null),
        NotExternallyBacked => (Outcome.Skipped, null),
        5 => (Outcome.Denied, Engine.DeniedReason),
        32 or 1224 => (Outcome.Failed, L.N("kullanımda")),
        int error => (Outcome.Failed, L.NF("hata {0}", error)),
    };

    // ---------------------------------------------------------------- WOF

    // WOF_FILE_COMPRESSION_INFO_V1: the version header is added by WofSetFileDataLocation itself.
    [StructLayout(LayoutKind.Sequential)]
    struct WofFileCompressionInfoV1
    {
        public uint Algorithm;
        public uint Flags;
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
        var info = new WofFileCompressionInfoV1 { Algorithm = (uint)algorithm, Flags = 0 };
        using SafeFileHandle handle = File.OpenHandle(path);
        return WofSetFileDataLocation(handle, WofProviderFile, ref info, (uint)Marshal.SizeOf<WofFileCompressionInfoV1>());
    }

    /// <summary>Returns a Win32 error: 0 when the file is back to its plain form.</summary>
    public static int Decompress(string path)
    {
        using SafeFileHandle handle = File.OpenHandle(path);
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

    static string LongPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path[2..];
        return @"\\?\" + path;
    }
}
