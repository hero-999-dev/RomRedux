using Avalonia.Media;
using Avalonia.Styling;

namespace RomRedux;

/// <summary>
/// Light or dark: the memory's Theme ("" follows the system, "light", "dark"), read once as the app starts.
/// The colours the window picks itself come from here, so they stay readable on both backgrounds.
/// </summary>
static class Look
{
    public static readonly (string Code, string Name)[] Choices = [("", L.N("Sistem")), ("light", L.N("Açık")), ("dark", L.N("Koyu"))];

    public static ThemeVariant Variant(string code) => code switch
    {
        "dark" => ThemeVariant.Dark,
        "light" => ThemeVariant.Light,
        _ => ThemeVariant.Default,
    };

    /// <summary>Whether the window is dark; set once the app knows its actual theme.</summary>
    public static bool Dark { get; set; }

    static IBrush Rgb(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));

    public static IBrush Gray => Dark ? Rgb(0x9A, 0xA1, 0xA9) : Rgb(0x6B, 0x72, 0x7A);
    public static IBrush Warn => Dark ? Rgb(0xE8, 0xB0, 0x4A) : Rgb(0x8A, 0x5A, 0x00);
    public static IBrush Bad => Dark ? Rgb(0xFF, 0x80, 0x66) : Rgb(0xB0, 0x3A, 0x1E);
    public static IBrush Link => Dark ? Rgb(0x6C, 0xB4, 0xFF) : Rgb(0x1F, 0x5F, 0x9E);
    public static IBrush Line => Dark ? Rgb(0x45, 0x4B, 0x53) : Rgb(0xD5, 0xD9, 0xDE);
    public static IBrush BarBack => Dark ? Rgb(0x3A, 0x3F, 0x46) : Rgb(0xE3, 0xE6, 0xEA);
    public static IBrush BarText => Dark ? Rgb(0xE6, 0xE8, 0xEB) : Rgb(0x30, 0x36, 0x3D);
}
