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

    public static readonly SolidColorBrush Gray = new(), Warn = new(), Bad = new(), Link = new(), Gain = new();
    public static readonly SolidColorBrush Line = new(), BarBack = new(), BarText = new();
    public static readonly SolidColorBrush Canvas = new(), Surface = new(), Soft = new(), Accent = new();

    // Fluent follows system changes while the window is open. Update existing rows and labels too.
    public static void Apply(ThemeVariant variant)
    {
        bool dark = variant == ThemeVariant.Dark;
        Canvas.Color = Color.Parse(dark ? "#111722" : "#f1f5fb");
        Surface.Color = Color.Parse(dark ? "#1b2432" : "#ffffff");
        Soft.Color = Color.Parse(dark ? "#212f44" : "#eef5ff");
        Accent.Color = Color.Parse(dark ? "#78b5ff" : "#175ed0");
        Gray.Color = Color.Parse(dark ? "#c0ccdc" : "#505f76");
        Warn.Color = Color.Parse(dark ? "#E8B04A" : "#805300");
        Bad.Color = Color.Parse(dark ? "#FF8066" : "#A5361B");
        Link.Color = Accent.Color;
        Gain.Color = Color.Parse(dark ? "#6BDDAC" : "#00704C");
        Line.Color = Color.Parse(dark ? "#405169" : "#c8d7e9");
        BarBack.Color = Color.Parse(dark ? "#354459" : "#dce6f3");
        BarText.Color = Color.Parse(dark ? "#ecf3ff" : "#192d48");
    }
}
