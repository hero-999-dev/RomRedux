using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace RomRedux;

static class Program
{
    /// <summary>
    /// The window, or with "--selftest FOLDER" a trial of the system's compression on copies made in that folder:
    /// nothing outside it is touched, and it says on the terminal what held and what did not.
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
#if MAC || LINUX
        SudoUser.Share();
#endif
        args = Updater.AfterStart(args);
        if (args.Length >= 1 && args[0] == "--recompress")
        {
            Memory memory = Memory.Load(null);
#if LINUX
            Native.ZstdLevel = memory.ZstdLevel;
#endif
            Algorithm saved = Platform.Algorithms.FirstOrDefault(a => a.Value.ToString() == memory.Algorithm, Platform.Algorithms[0]).Value;
            return Recompress.Headless(memory, saved, Platform.Elevated);
        }
        if (args.Length >= 1 && args[0] == "--selftest")
            return SelfTest.Run(args.Length >= 2 ? args[1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "romredux-selftest"));
        Memory? unseen = args.Length >= 1 && args[0] == Background.Argument ? Memory.Load(null) : null;
        using FileStream? only = unseen == null ? null : Background.Claim(unseen.ProfileFile);
        if (unseen != null && only == null) return 0;
        App.Unseen = unseen;
        Background.Reviewing = args.Contains(Background.ReviewArgument);
        Uninstall.Read(args);
        AppBuilder app = BuildAvaloniaApp();
        if (unseen != null) app = app.With(new MacOSPlatformOptions { ShowInDock = false });
        app.StartWithClassicDesktopLifetime(args);
        return 0;
    }

#if MAC
    public static AppBuilder BuildAvaloniaApp()
    {
        string? native = MacLibraries.AvaloniaPath;
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
        if (native != null) builder.With(new AvaloniaNativePlatformOptions { AvaloniaNativeLibraryPath = native });
        return builder;
    }
#else
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
#endif
}

sealed class App : Application
{
    /// <summary>The memory of the copy that runs without a window, or null when a window is to open.</summary>
    internal static Memory? Unseen;
    Tray? tray;

    public override void Initialize()
    {
        // Compact, and the text size of the Windows window: Fluent's own sizes are made for touch.
        Styles.Add(new FluentTheme { DensityStyle = DensityStyle.Compact });
        Styles.Add(Set<Window>(TemplatedControl.FontSizeProperty, 13.0));
        Styles.Add(Set<Button>(Layoutable.MinHeightProperty, 30.0));
        Styles.Add(Set<ComboBox>(Layoutable.MinHeightProperty, 30.0));
        Styles.Add(Set<ComboBox>(TemplatedControl.CornerRadiusProperty, new CornerRadius(6)));
        Styles.Add(Set<ComboBox>(TemplatedControl.BackgroundProperty, Look.Surface));
        Styles.Add(Set<ComboBox>(TemplatedControl.BorderBrushProperty, Look.Line));
        Styles.Add(Set<TabItem>(Layoutable.MinHeightProperty, 30.0));
        Styles.Add(Set<TabItem>(TemplatedControl.PaddingProperty, new Thickness(12, 2)));
        RequestedThemeVariant = Look.Variant(Memory.Load(null).Theme);
        Name = "RomRedux";
    }

    static Style Set<T>(AvaloniaProperty property, object value) where T : Control
    {
        var style = new Style(x => x.OfType<T>());
        style.Setters.Add(new Setter(property, value));
        return style;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Look.Apply(ActualThemeVariant);
        ActualThemeVariantChanged += (_, _) => Look.Apply(ActualThemeVariant);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (Unseen == null) desktop.MainWindow = new MainWindow();
            else
            {
                L.Use(Unseen.Language);
                tray = new Tray(this, desktop, new BackgroundCheck(Unseen));
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
