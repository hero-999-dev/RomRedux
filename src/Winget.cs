namespace RomRedux;

/// <summary>
/// A copy that Windows' own package manager put here. It replaces and deletes the program itself and refuses when the
/// program has changed, so such a copy keeps its records elsewhere and leaves updating and deleting to it.
/// </summary>
internal static class Winget
{
    internal const string Id = "hero-999-dev.RomRedux";

    internal static string Update => L.F("Bu kopyayı winget kurdu, güncellemesini de o yapar. Terminalde şunu çalıştır:\n{0}", "winget upgrade --id " + Id);
    internal static string Remove => L.F("Bu kopyayı winget kurdu. Programın kendisini silmek için terminalde şunu çalıştır:\n{0}", "winget uninstall --id " + Id);

    /// <summary>Whether this folder lies in winget's own folder for RomRedux, for one user or for all.</summary>
    internal static bool Owns(string folder) => OperatingSystem.IsWindows() &&
        (folder + "\\").Contains($"\\WinGet\\Packages\\{Id}_", StringComparison.OrdinalIgnoreCase);

    /// <summary>The program file itself: winget may start it through a link in another folder.</summary>
    internal static string? Exe { get; } = Real(Environment.ProcessPath);

    static string? Real(string? path)
    {
        try { return path == null ? null : File.ResolveLinkTarget(path, true)?.FullName ?? path; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return path; }
    }

    /// <summary>Whether this very copy is winget's.</summary>
    internal static bool Here { get; } = Exe != null && Owns(Path.GetDirectoryName(Exe)!);
}
