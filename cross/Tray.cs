using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

namespace RomRedux;

/// <summary>The icon in the menu bar or panel while RomRedux runs without a window.</summary>
sealed class Tray
{
    readonly IClassicDesktopStyleApplicationLifetime desktop;
    readonly BackgroundCheck check;
    readonly TrayIcon icon;
    readonly NativeMenuItem open = new(Background.OpenText), quit = new(Background.QuitText);
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(5) };

    internal Tray(Application app, IClassicDesktopStyleApplicationLifetime desktop, BackgroundCheck check)
    {
        this.desktop = desktop;
        this.check = check;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        open.Click += (_, _) => Open();
        quit.Click += (_, _) => End();
        icon = new TrayIcon { Icon = MainWindow.LoadIcon(), ToolTipText = "RomRedux", Menu = new NativeMenu { open, quit } };
        icon.Clicked += (_, _) => Open();
        TrayIcon.SetIcons(app, new TrayIcons { icon });
        check.Found += () =>
        {
            icon.ToolTipText = "RomRedux · " + check.Notice;
            Notify(IdleSavings.Title, check.Notice);
        };
        // The start and a check leave memory behind that is not needed for waiting.
        bool rested = false;
        clock.Tick += (_, _) =>
        {
            if (!check.Beat()) { End(); return; }
            if (check.Looking) rested = false;
            else if (!rested) { rested = true; Ram.Release(asleep: true); }
            clock.Interval = TimeSpan.FromSeconds(check.Looking ? 1 : 5); // a window that opens meanwhile waits no longer than this
            (open.Header, quit.Header) = (Background.OpenText, Background.QuitText);
            if (check.Offers.Count == 0) icon.ToolTipText = "RomRedux";
        };
        clock.Start();
    }

    void Open()
    {
        // An open window cannot be brought forward from here; a second one beside it would only be in its way.
        if (Background.Others() == 0) Background.OpenWindow(check.Offers.Count > 0 ? Background.ReviewArgument : null);
    }

    // The tray icon has no balloon of its own on these systems. A desktop without the tool still shows the icon's text.
    static void Notify(string title, string text)
    {
        static string Quoted(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        string[]? command = OperatingSystem.IsMacOS()
            ? ["/usr/bin/osascript", "-e", $"display notification {Quoted(text)} with title {Quoted(title)}"]
            : OperatingSystem.IsLinux() ? ["notify-send", "--app-name=RomRedux", title, text] : null;
        if (command == null) return;
        try
        {
            using Process? started = Process.Start(new ProcessStartInfo(command[0], command[1..]) { UseShellExecute = false });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { }
    }

    void End()
    {
        clock.Stop();
        check.Stop();
        icon.IsVisible = false;
        desktop.Shutdown();
    }
}
