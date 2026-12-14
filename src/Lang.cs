using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace RomRedux;

/// <summary>
/// The window's words. The Turkish text written in the code is the key; lang/xx.json (packed into the app)
/// gives each other language's text for it. A key a table lacks stays Turkish, so a missing line never
/// breaks the window. The language comes from ROMREDUX_LANG, then from the memory, then from the system;
/// a system language the app does not have gives English.
/// </summary>
public static class L
{
    public static readonly (string Code, string Name)[] Languages =
    [
        ("tr", "Türkçe"), ("en", "English"), ("de", "Deutsch"), ("fr", "Français"),
        ("it", "Italiano"), ("es", "Español"), ("pl", "Polski"), ("pt", "Português"),
    ];

    static Dictionary<string, string> table = [];

    /// <summary>The language in use, a code from <see cref="Languages"/>.</summary>
    public static string Code { get; private set; } = "tr";

    /// <summary>Picks the language and the matching number and date culture; call before any window is built.</summary>
    public static void Use(string? saved)
    {
        Code = Known(Environment.GetEnvironmentVariable("ROMREDUX_LANG")) ?? Known(saved) ?? Known(SystemLanguage()) ?? "en";
        table = Code == "tr" ? [] : Load(Code);
        Fmt.Use(Code);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = Fmt.Culture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = Fmt.Culture;
    }

    static string? Known(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        string two = code.Trim().ToLowerInvariant();
        if (two.Length > 2) two = two[..2];
        return Languages.Any(l => l.Code == two) ? two : null;
    }

    /// <summary>The system's language: Windows says it; Linux has it in the environment; a Mac app opened from the Finder has to ask.</summary>
    static string? SystemLanguage()
    {
        if (OperatingSystem.IsWindows()) return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        foreach (string name in new[] { "LC_ALL", "LC_MESSAGES", "LANGUAGE", "LANG" })
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: >= 2 } v && v != "C" && !v.StartsWith("C.", StringComparison.Ordinal) && v != "POSIX")
                return v;
        }
        if (!OperatingSystem.IsMacOS()) return null;
        try
        {
            // "(\n    \"de-DE\",\n    \"en-US\"\n)": the first one is the language the user put on top.
            using var p = Process.Start(new ProcessStartInfo("defaults") { ArgumentList = { "read", "-g", "AppleLanguages" }, RedirectStandardOutput = true, UseShellExecute = false });
            if (p == null) return null;
            string text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(3000);
            int quote = text.IndexOf('"');
            if (quote >= 0 && quote + 3 <= text.Length) return text.Substring(quote + 1, 2);
            string[] words = text.Split(['(', ')', ',', '\n', ' '], StringSplitOptions.RemoveEmptyEntries);
            return words.FirstOrDefault();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
    }

    static Dictionary<string, string> Load(string code)
    {
        using Stream? stream = typeof(L).Assembly.GetManifestResourceStream($"lang.{code}.json");
        if (stream == null) return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>The text in the language in use.</summary>
    public static string T(string turkish) => table.TryGetValue(turkish, out string? s) && s.Length > 0 ? s : turkish;

    /// <summary>The text in the language in use, its {0}, {1:N0}… filled in.</summary>
    public static string F(string turkish, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(turkish), args);

    /// <summary>Marks a text for the translation tables without changing it: it is stored as it is and translated when shown.</summary>
    public static string N(string turkish) => turkish;

    /// <summary>Like <see cref="N"/>, with its {0}… filled in: a stored Turkish text that names a file.</summary>
    public static string NF(string turkish, params object?[] args) => string.Format(CultureInfo.InvariantCulture, turkish, args);

    /// <summary>
    /// A reason a file failed, as stored in a report (always Turkish), in the language in use. A reason that names a
    /// file after a colon ("yazıldı, geri değiştirilemedi: /path") is translated up to the colon.
    /// </summary>
    public static string Reason(string reason)
    {
        if (table.Count == 0 || table.ContainsKey(reason)) return T(reason);
        int colon = reason.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0 && table.ContainsKey(reason[..colon] + ": {0}")) return F(reason[..colon] + ": {0}", reason[(colon + 2)..]);
        // "hata 0x80070005", "hata 13": the word before the number.
        return reason.StartsWith("hata ", StringComparison.Ordinal) ? F("hata {0}", reason[5..]) : reason;
    }
}
