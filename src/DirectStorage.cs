using System.IO.Enumeration;

namespace RomRedux;

/// <summary>
/// Games that read their files through DirectStorage bring its library along. Windows cannot use the direct path to
/// the disk for a compressed file, so such a game may load more slowly; the window asks before it compresses one.
/// </summary>
internal static class DirectStorage
{
    static bool Library(ReadOnlySpan<char> name) =>
        name.Equals("dstorage.dll", StringComparison.OrdinalIgnoreCase) || name.Equals("dstoragecore.dll", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The folders below the targets that hold the library, each once. Links, cloud files and protected folders are
    /// left out, as they are when compressing. Reads names only.
    /// </summary>
    internal static List<string> Find(Engine engine, IReadOnlyList<string> targets, CancellationToken cancel)
    {
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return [];
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline | (FileAttributes)0x400000,
        };
        foreach (string target in targets)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (!Directory.Exists(target) || engine.IsProtected(target)) continue;
                var folders = new FileSystemEnumerable<string>(target, (ref FileSystemEntry e) => e.Directory.ToString(), options)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) =>
                    {
                        cancel.ThrowIfCancellationRequested();
                        return !e.IsDirectory && Library(e.FileName);
                    },
                };
                foreach (string folder in folders)
                    if (!found.Contains(folder) && !engine.IsProtected(folder)) found.Add(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // compressing reports it
        }
        return found.ToList();
    }

    internal static string Question(List<string> folders) =>
        L.F("Bu klasörlerde DirectStorage kullanan bir oyun olabilir:\n\n{0}\n\nDirectStorage oyunun dosyalarını diskten daha hızlı okur. Sıkıştırılmış dosyalarda bu hızlı yol kullanılamaz ve oyun daha yavaş yüklenebilir. Böyle oyunları sıkıştırmaman önerilir: “{1}” deyip işaretlerini kaldır ya da onları “{2}” sekmesine ekle.\n\nYine de sıkıştırılsın mı?",
            string.Join("\n", folders.Take(8)) + (folders.Count > 8 ? L.F(" ve {0} tane daha", folders.Count - 8) : ""), L.T("Hayır"), L.T("Korunanlar"));
}
