using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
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
        args = Updater.AfterStart(args);
        if (args.Length >= 1 && args[0] == "--recompress")
        {
            Memory memory = Memory.Load(null);
            Algorithm saved = Platform.Algorithms.FirstOrDefault(a => a.Value.ToString() == memory.Algorithm, Platform.Algorithms[0]).Value;
            return Recompress.Headless(memory, saved, Platform.Elevated);
        }
        if (args.Length >= 1 && args[0] == "--selftest")
            return SelfTest.Run(args.Length >= 2 ? args[1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "romredux-selftest"));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}

sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        Name = "RomRedux";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
