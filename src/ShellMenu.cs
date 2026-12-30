using System.Runtime.Versioning;
using Microsoft.Win32;

namespace RomRedux;

/// <summary>The entry in Windows' right-click menu of folders, for this user alone, and what it answers about a folder.</summary>
internal static class ShellMenu
{
    internal const string Argument = "--folder";

    /// <summary>Where Windows looks for the entries of folders; the tests give a key of their own.</summary>
    internal static string Folders { get; set; } = @"Software\Classes\Directory\shell";
    const string Name = "RomRedux";

    internal static string Label => L.T("RomRedux ile sıkıştır");
    internal static string Title => L.T("Sağ tık menüsü");
    internal static string Option => L.T("Sağ tık menüsüne ekle");
    internal static string Hint => L.F("Dosya Gezgini’nde bir klasöre sağ tıklayınca “{0}” satırı çıkar. Windows 11’de önce “Diğer seçenekleri göster”i seç. RomRedux klasörü ölçer, durumunu söyler ve sormadan sıkıştırmaz.", Label);
    internal static string Question => L.F("Klasörlerin sağ tık menüsüne “{0}” satırı eklensin mi?\n\nTıklayınca RomRedux o klasörü ölçer. Zaten sıkıştırılmışsa söyler, değilse sıkıştırmayı önerir. Windows 11’de “Diğer seçenekleri göster”in altında durur. Bunu “{1}” sekmesinden istediğin zaman değiştirebilirsin.", Label, L.T("Ayarlar"));

    /// <summary>The folder this window was opened for, or null.</summary>
    internal static string? Read(string[] args)
    {
        int at = Array.IndexOf(args, Argument);
        return at >= 0 && at + 1 < args.Length && args[at + 1].Length > 0 ? args[at + 1] : null;
    }

    static string Exe => Winget.Here ? Winget.Exe! : Environment.ProcessPath!;
    static string Command(string exe) => $"\"{exe}\" {Argument} \"%1\"";

    internal static bool Current()
    {
        try { return OperatingSystem.IsWindows() && InRegistry(Registry.CurrentUser, Exe); }
        catch (Exception e) when (Refused(e)) { return false; }
    }

    /// <summary>Null when it worked, otherwise why not.</summary>
    internal static string? Set(bool on) => Try(user => { if (OperatingSystem.IsWindows()) SetRegistry(user, Exe, on); });

    /// <summary>Removes the entry if it starts this very program; another copy's stays. Null when nothing of it is left.</summary>
    internal static string? Forget() => Try(user =>
    {
        if (OperatingSystem.IsWindows() && InRegistry(user, Exe)) SetRegistry(user, Exe, on: false);
    });

    /// <summary>Gives the entry the window's language, and this program when the one it starts is no longer there.</summary>
    internal static void Refresh() => Try(user => { if (OperatingSystem.IsWindows()) RefreshRegistry(user, Exe); });

    static string? Try(Action<RegistryKey> change)
    {
        try
        {
            if (OperatingSystem.IsWindows()) change(Registry.CurrentUser);
            return null;
        }
        catch (Exception e) when (Refused(e)) { return e.Message; }
    }

    static bool Refused(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    [SupportedOSPlatform("windows")]
    static string? Entry(RegistryKey user)
    {
        using RegistryKey? command = user.OpenSubKey($@"{Folders}\{Name}\command");
        return command?.GetValue(null) as string;
    }

    [SupportedOSPlatform("windows")]
    internal static bool InRegistry(RegistryKey user, string exe) => Command(exe).Equals(Entry(user), StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    internal static void SetRegistry(RegistryKey user, string exe, bool on)
    {
        if (!on)
        {
            user.DeleteSubKeyTree($@"{Folders}\{Name}", throwOnMissingSubKey: false);
            return;
        }
        using RegistryKey entry = user.CreateSubKey($@"{Folders}\{Name}");
        entry.SetValue("MUIVerb", Label);
        entry.SetValue("Icon", $"\"{exe}\",0");
        // One question belongs to one folder: with several selected the entry stays away.
        entry.SetValue("MultiSelectModel", "Single");
        using RegistryKey command = entry.CreateSubKey("command");
        command.SetValue(null, Command(exe));
    }

    [SupportedOSPlatform("windows")]
    internal static void RefreshRegistry(RegistryKey user, string exe)
    {
        if (Entry(user) is not { } command) return;
        if (!InRegistry(user, exe))
        {
            string[] parts = command.Split('"');
            if (parts.Length < 2 || File.Exists(parts[1])) return;
        }
        SetRegistry(user, exe, on: true);
    }

    /// <summary>
    /// What to say about a measured folder, and whether it is a question. <paramref name="before"/>: the last run of
    /// RomRedux on it was a compression. <paramref name="chosen"/>: a method was picked in the window; without one a folder
    /// that was never compressed is not started from here.
    /// </summary>
    internal static (string Text, bool Ask) Answer(TargetResult r, Algorithm method, bool chosen, bool before)
    {
        string head = r.Path + "\n\n", name = method.ToString().ToUpperInvariant();
        if (r.Unavailable) return (head + L.T("Bu klasör okunamadı."), false);
        long? gain = r.LooseFiles == 0 ? 0 : r.Gains?.For(method) ?? r.EstimatedGain;
        // A few files never get smaller and stay as they are in every compressed folder.
        long few = Math.Clamp(r.DiskBefore / 100, 1L << 20, 100L << 20);
        bool little = gain <= few;
        string gained = gain is long bytes ? "\n" + L.F("Tahmini kazanç: ≈ {0}", Fmt.Bytes(bytes)) : "";
        if (little && r.LooseFiles > 0 && r.Gains is { } gains)
        {
            // Little with this method says nothing about the others.
            Algorithm best = method;
            foreach (Algorithm other in GainEstimates.Methods)
                if ((gains.For(other) ?? 0) > (gains.For(best) ?? 0)) best = other;
            if (gains.For(best) is long more && more > few)
                return (head + L.F("{0} yöntemiyle bu klasörde neredeyse hiç yer açılmaz, ama {1} ile yaklaşık {2} kazanabilirsin.\n\nBunun için {1} yöntemini seçip “{3}” düğmesine bas.", name, best.ToString().ToUpperInvariant(), Fmt.Bytes(more), L.T("Sıkıştır")), false);
        }
        if (little && r.AlreadyCompressed > 0 && r.LooseFiles > 0)
            return (head + L.F("Bu klasörde zaten sıkıştırılmış dosyalar var. Kalan {0} ({1:N0} dosya) için sıkıştırma neredeyse hiç yer açmaz.\n\nBoyutu {2}, diskte {3} yer kaplıyor.", Fmt.Bytes(r.Loose), r.LooseFiles, Fmt.Bytes(r.Logical), Fmt.Bytes(r.DiskBefore)), false);
        if (little && r.AlreadyCompressed > 0)
            return (head + L.F("Bu klasör zaten sıkıştırılmış. Tekrar yapmaya gerek yok.\n\nBoyutu {0}, diskte {1} yer kaplıyor.", Fmt.Bytes(r.Logical), Fmt.Bytes(r.DiskBefore)), false);
        if (little)
            return (head + (r.LooseFiles == 0 ? L.T("Bu klasörde sıkıştırılmaya uygun dosya yok.") : L.T("Bu klasörü sıkıştırmak neredeyse hiç yer açmaz.")), false);
        if (before || r.AlreadyCompressed > 0)
            return (head + (before
                ? L.F("Bu klasör önceden sıkıştırılmış, ama şu an {0} kadarı sıkıştırılmamış ({1:N0} dosya). Bunlar yeni eklenmiş, değişmiş ya da önceki sıkıştırmada atlanmış olabilir.", Fmt.Bytes(r.Loose), r.LooseFiles)
                : L.F("Bu klasörün bir kısmı zaten sıkıştırılmış. {0} kadarı sıkıştırılmamış ({1:N0} dosya).", Fmt.Bytes(r.Loose), r.LooseFiles))
                + gained + "\n\n" + L.F("{0} yöntemiyle yeniden sıkıştırılsın mı?", name), true);
        string plain = head + L.F("Bu klasör sıkıştırılmamış. Boyutu {0}.", Fmt.Bytes(r.Logical)) + gained + "\n\n";
        return chosen ? (plain + L.F("{0} yöntemiyle sıkıştırılsın mı?", name), true)
            : (plain + L.F("Sıkıştırmak için bir yöntem seçip “{0}” düğmesine bas.", L.T("Sıkıştır")), false);
    }
}
