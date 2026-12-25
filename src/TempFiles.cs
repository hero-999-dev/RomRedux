namespace RomRedux;

/// <summary>
/// How much the user's temporary folder takes, for the Settings page. Only sizes are read; nothing is ever deleted here.
/// Cleaning is left to Windows' own cleanup page, where the user picks what goes.
/// </summary>
static class TempFiles
{
    // Windows 11 has a page that starts with the list of temporary files to tick; before it, the Storage page is the nearest.
    internal static readonly string Page = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        ? "ms-settings:storagerecommendations" : "ms-settings:storagesense";
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10); // a full folder takes a while to count
    static int reading;
    static DateTime when;
    static (long? Bytes, bool Partial)? last; // outlives a window that is rebuilt in another language

    internal static string Title => L.T("Geçici dosyalar");
    internal static string Clean => L.T("Windows’ta temizle");
    internal static string Hint => L.F("RomRedux bu dosyaları silmez. “{0}” Windows’un temizleme sayfasını açar; orada “Geçici dosyalar” altında neyin silineceğini sen seçersin. Windows yalnızca şu anda silinebilecekleri gösterir, bu çok daha az olabilir. Listede İndirilenler klasörün de çıkar; kalsın istiyorsan işaretleme.", Clean);

    internal static string Text =>
        last is not { } size ? L.T("Geçici klasörün ölçülüyor…")
        : size.Bytes is not { } bytes ? L.T("Geçici klasörün boyutu okunamadı.")
        : L.F("Geçici klasöründe {0} var.", (size.Partial ? "≥ " : "") + Fmt.Bytes(bytes));

    /// <summary>Opens Windows' page; the size is counted again when the user comes back.</summary>
    internal static void Open()
    {
        when = default;
        Updater.Open(Page);
    }

    /// <summary>Counts in the background unless the last answer is still fresh; a count still running is not doubled.</summary>
    internal static void Read(Action done, CancellationToken cancel, string? folder = null)
    {
        if (folder == null && DateTime.UtcNow - when < Fresh) return;
        if (Interlocked.Exchange(ref reading, 1) != 0) return;
        Task.Run(() =>
        {
            try
            {
                var size = FolderSizes.Measure(folder ?? Path.TrimEndingDirectorySeparator(Path.GetTempPath()), cancel, null);
                if (cancel.IsCancellationRequested) return;
                (last, when) = (size, DateTime.UtcNow);
                done();
            }
            finally { Volatile.Write(ref reading, 0); }
        }, CancellationToken.None);
    }
}
