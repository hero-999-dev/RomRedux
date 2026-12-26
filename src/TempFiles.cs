namespace RomRedux;

/// <summary>
/// How much Windows says can be removed, for the Settings page. Only sizes are read; nothing is ever deleted here.
/// Cleaning is left to Windows' own cleanup page, where the user picks what goes.
/// </summary>
static class TempFiles
{
    // Windows 11 has a page that starts with the list of temporary files to tick; before it, the Storage page is the nearest.
    internal static readonly string Page = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
        ? "ms-settings:storagerecommendations" : "ms-settings:storagesense";
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10); // Windows takes a minute or more to count
    static int reading;
    static DateTime when;
    static bool known;
    static WindowsCleanup.Answer? last; // outlives a window that is rebuilt in another language

    internal static string Title => L.T("Geçici dosyalar");
    internal static string Clean => L.T("Windows’ta temizle");
    internal static string Hint => L.F("RomRedux bu dosyaları silmez; Windows’un silinebilir dediği değeri gösterir. “{0}” Windows’un temizleme sayfasını açar; orada “Geçici dosyalar” altında neyin silineceğini sen seçersin. Listede İndirilenler klasörün de çıkar; kalsın istiyorsan işaretleme.", Clean);

    internal static string Text
    {
        get
        {
            if (!known) return L.T("Windows’a soruluyor, birkaç dakika sürebilir…");
            if (last is not { } size) return L.T("Windows’un gösterdiği değer okunamadı.");
            string all = (size.Partial ? "≥ " : "") + Fmt.WindowsBytes(size.Bytes);
            return size.Downloads > 0
                ? L.F("Windows’un silinebilir gösterdiği: {0}. Bunun {1} kadarı İndirilenler klasörün.", all, Fmt.WindowsBytes(size.Downloads))
                : L.F("Windows’un silinebilir gösterdiği: {0}.", all);
        }
    }

    /// <summary>Opens Windows' page; the size is counted again when the user comes back.</summary>
    internal static void Open()
    {
        when = default;
        Updater.Open(Page);
    }

    /// <summary>Asks in the background unless the last answer is still fresh; a question still open is not doubled.</summary>
    internal static void Read(Action done, CancellationToken cancel, Func<CancellationToken, WindowsCleanup.Answer?>? source = null)
    {
        if (!OperatingSystem.IsWindows() || source == null && DateTime.UtcNow - when < Fresh) return;
        if (Interlocked.Exchange(ref reading, 1) != 0) return;
        source ??= WindowsCleanup.Read;
        var thread = new Thread(() =>
        {
            try
            {
                WindowsCleanup.Answer? size;
                try { size = source(cancel); }
                catch (OperationCanceledException) { return; }
                catch (Exception) { size = null; }
                if (cancel.IsCancellationRequested) return;
                (last, known, when) = (size, true, DateTime.UtcNow);
                done();
            }
            finally { Volatile.Write(ref reading, 0); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Windows cleanup sizes" };
        thread.SetApartmentState(ApartmentState.STA); // the cleaners are shell objects
        thread.Start();
    }
}
