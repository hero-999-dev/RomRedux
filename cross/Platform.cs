using System.Diagnostics;

namespace RomRedux;

/// <summary>What the window says and offers differently on each system.</summary>
static class Platform
{
#if MAC
    public const string System = "macOS";

    public static (Algorithm Value, string Label)[] Algorithms =>
    [
        (Algorithm.Lzfse, L.T("LZFSE — macOS'un kendi yöntemi")),
        (Algorithm.Zlib, L.T("ZLIB — LZFSE'ye yakın kazanç, daha yavaş")),
        (Algorithm.Lzvn, L.T("LZVN — en hızlı, daha az kazanç")),
    ];

    public static string ScanIntro =>
        L.T("Tarama /Applications, /Users, /Library, /opt ve /usr/local altındaki büyük klasörlere bakar, dosyalardan örnek okuyup LZFSE ile açılacak yeri tahmin eder. Hiçbir dosyayı değiştirmez, Korunanlar'a ve iCloud'daki dosyalara girmez.");

    public static string AdminNote =>
        L.T("Yönetici değil: App Store uygulamaları gibi başka kullanıcıya ait dosyalar atlanır. Uygulamalar için Sistem Ayarları › Gizlilik ve Güvenlik › Uygulama Yönetimi ve Tam Disk Erişimi'nde RomRedux'a izin ver.");

    public static string? FreeNote =>
        L.T("Time Machine'in yerel anlık görüntüleri eski blokları bir süre tutabilir; boş alan onlar silinince tam görünür.");

    static readonly string[] AdminFolders = ["/Applications", "/Library", "/opt", "/usr/local"];
#elif LINUX
    public const string System = "Linux";

    public static (Algorithm Value, string Label)[] Algorithms =>
    [
        (Algorithm.Zstd, L.T("ZSTD — en çok yer açar, önerilen")),
        (Algorithm.Zlib, L.T("ZLIB — yavaş, ZSTD'ye yakın")),
        (Algorithm.Lzo, L.T("LZO — en hızlı, en az kazanç")),
    ];

    public static string ScanIntro =>
        L.T("Tarama Btrfs disklerindeki /home, /opt, /usr ve Flatpak klasörlerine bakar, dosyalardan örnek okuyup açılacak yeri tahmin eder. Hiçbir dosyayı değiştirmez, Korunanlar'a girmez.");

    public static string AdminNote =>
        L.T("Yönetici değil: /usr, /opt gibi sisteme ait klasörlerdeki dosyalar atlanır. Onlar için RomRedux'u terminalden \"sudo -E ./RomRedux\" ile aç.");

    public static string? FreeNote =>
        L.T("Btrfs dosya başına sıkışmış boyutu söylemez: kazanç diskin boş alanındaki artıştan hesaplanır, yaklaşıktır.");

    static readonly string[] AdminFolders = ["/usr", "/opt", "/var", "/srv"];
#else
    public const string System = "Windows";

    public static (Algorithm Value, string Label)[] Algorithms =>
    [
        (Algorithm.Lzx, L.T("LZX — en çok yer açar, en yavaş")),
        (Algorithm.Xpress16K, L.T("XPRESS16K — dengeli")),
        (Algorithm.Xpress8K, L.T("XPRESS8K — hızlı")),
        (Algorithm.Xpress4K, L.T("XPRESS4K — en hızlı, en az kazanç")),
    ];

    public static string ScanIntro =>
        L.T("Tarama sabit sürücülerdeki büyük klasörlere bakar ve dosya örnekleriyle seçili yöntemin kazancını tahmin eder. Dosyaları değiştirmez, korunan klasörlere girmez.");

    public static string AdminNote => L.T("Yönetici değil: Program Files gibi korumalı klasörlerde bazı dosyalar atlanabilir.");

    public static string? FreeNote => null;

    static readonly string[] AdminFolders = new[]
    {
        Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
    }.Select(Environment.GetFolderPath).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
#endif

    public static readonly StringComparer Paths = StringComparer.FromComparison(Native.PathComparison);

    public static bool Elevated { get; } = IsElevated();

    static bool IsElevated()
    {
#if MAC || LINUX
        return Unix.Root;
#else
        if (!OperatingSystem.IsWindows()) return false;
        using var identity = global::System.Security.Principal.WindowsIdentity.GetCurrent();
        return new global::System.Security.Principal.WindowsPrincipal(identity).IsInRole(global::System.Security.Principal.WindowsBuiltInRole.Administrator);
#endif
    }

    /// <summary>Only Windows can ask for the administrator's approval and start again; elsewhere the note says how.</summary>
    public static bool CanRestartAsAdmin => OperatingSystem.IsWindows();

    public static bool RestartAsAdmin(params string[] args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (global::System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>A folder that only an administrator may change in full.</summary>
    public static bool IsAdminFolder(string path) =>
        AdminFolders.Any(f => path.StartsWith(f + Path.DirectorySeparatorChar, Native.PathComparison) || path.Equals(f, Native.PathComparison));

    /// <summary>Why a path cannot be taken, or null when it can.</summary>
    public static string? Refusal(string path, Engine engine)
    {
        try
        {
            if (engine.IsProtected(path)) return L.T("Bu yol Korunanlar listesinde.");
#if MAC
            string format = new DriveInfo(Native.VolumeOf(path)).DriveFormat;
            if (!format.Equals("apfs", StringComparison.OrdinalIgnoreCase))
                return L.F("Bu disk APFS değil ({0}); macOS sıkıştırması yalnızca APFS'te çalışır.", format);
#elif LINUX
            if (!Native.IsBtrfs(path))
                return L.F("Bu disk Btrfs değil ({0}); ext4 ve xfs dosya sıkıştırmasını bilmez.", new DriveInfo(Native.VolumeOf(path)).DriveFormat);
#else
            string? root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return L.T("Ağ yolları desteklenmiyor.");
            string format = new DriveInfo(root).DriveFormat;
            if (format != "NTFS") return L.F("Bu sürücü NTFS değil ({0}); Windows sıkıştırması yalnızca NTFS'te çalışır.", format);
#endif
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return L.T("Disk okunamadı.");
        }
        return null;
    }

    /// <summary>Cleans away what a run cut short by a crash left beside the files.</summary>
    public static List<string> Recover(Engine? protection = null)
    {
#if MAC || LINUX
        return Native.Recover(protection);
#else
        return [];
#endif
    }

    /// <summary>The disks the top of the window shows: name, size, free space.</summary>
    public static List<(string Name, long Total, long Free)> Disks(string[] preferred)
    {
        var rows = new List<(string Name, long Total, long Free)>();
        var seen = new HashSet<(long, long)>();
        foreach (DriveInfo drive in DriveInfo.GetDrives().OrderBy(d => SelectionPreview.Rank(d.Name, preferred)))
        {
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady ||
                    (drive.TotalSize < 1L << 30 && !preferred.Contains(drive.Name, Paths))) continue;
                string root = drive.RootDirectory.FullName;
#if MAC
                // The system's own volumes share the one container of the main disk.
                if (root != "/" && !root.StartsWith("/Volumes/", StringComparison.Ordinal) &&
                    !preferred.Contains(drive.Name, Paths)) continue;
                string name = root == "/" ? L.T("Ana disk") : Path.GetFileName(root.TrimEnd('/'));
#elif LINUX
                if (root.StartsWith("/boot", StringComparison.Ordinal) || root.StartsWith("/snap", StringComparison.Ordinal)
                    || root.StartsWith("/usr/lib/modules/", StringComparison.Ordinal) || root.StartsWith("/mnt/wslg/", StringComparison.Ordinal)
                    || root.StartsWith("/run", StringComparison.Ordinal) && !root.StartsWith("/run/media", StringComparison.Ordinal)
                    || root.StartsWith("/var/lib/docker", StringComparison.Ordinal)) continue;
                string name = root + "  " + drive.DriveFormat;
#else
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "" : "  " + drive.VolumeLabel;
                string name = drive.Name.TrimEnd('\\') + label;
#endif
                // Subvolumes of one Btrfs disk, or the volumes of one APFS container, show once.
                if (!OperatingSystem.IsWindows() && !seen.Add((drive.TotalSize, drive.AvailableFreeSpace))) continue;
                rows.Add((name, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A disk pulled out between the list and the read is simply not shown.
            }
        }
        return rows;
    }
}
