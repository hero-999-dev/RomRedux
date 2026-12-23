using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>The icon beside the clock while RomRedux runs without a window.</summary>
sealed class Tray : ApplicationContext
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr status);

    /// <summary>Asks a window to come to the front by itself.</summary>
    internal static readonly uint Call = RegisterWindowMessage("RomRedux.Open");

    /// <summary>
    /// Windows keeps this copy, which has no administrator rights, from restoring a window that has them.
    /// The window lets this one message through and does the rest itself.
    /// </summary>
    internal static void Hear(Form window) =>
        window.HandleCreated += (_, _) => ChangeWindowMessageFilterEx(window.Handle, Call, 1, IntPtr.Zero);

    internal static void Raise(IntPtr window)
    {
        if (IsIconic(window)) ShowWindow(window, 9);
        SetForegroundWindow(window);
    }

    readonly NotifyIcon icon;
    readonly ContextMenuStrip menu = new() { ShowImageMargin = false };
    readonly System.Windows.Forms.Timer clock = new() { Interval = 5000 };
    readonly BackgroundCheck check;

    internal Tray(BackgroundCheck check)
    {
        this.check = check;
        menu.Items.Add(Background.OpenText, null, (_, _) => Open());
        menu.Items.Add(Background.QuitText, null, (_, _) => End());
        menu.Opening += (_, _) => (menu.Items[0].Text, menu.Items[1].Text) = (Background.OpenText, Background.QuitText);
        icon = new NotifyIcon { Icon = RomRedux.MainForm.LoadIcon(), Text = "RomRedux", ContextMenuStrip = menu, Visible = true };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Open(); };
        icon.BalloonTipClicked += (_, _) => Open();
        check.Found += () => icon.ShowBalloonTip(10000, IdleSavings.Title, check.Notice, ToolTipIcon.None);
        // The start and a check leave memory behind that is not needed for waiting.
        bool rested = false;
        clock.Tick += (_, _) =>
        {
            if (!check.Beat()) { End(); return; }
            if (check.Looking) rested = false;
            else if (!rested) { rested = true; Ram.Release(asleep: true); }
            clock.Interval = check.Looking ? 1000 : 5000; // a window that opens meanwhile waits no longer than this
        };
        clock.Start();
    }

    void Open()
    {
        foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath!)))
            using (p)
            {
                if (p.Id == Environment.ProcessId || p.MainWindowHandle is var window && window == IntPtr.Zero) continue;
                AllowSetForegroundWindow(p.Id);
                PostMessage(window, Call, IntPtr.Zero, IntPtr.Zero);
                Raise(window); // for a window of an earlier version, which does not know the message
                return;
            }
        Background.OpenWindow(check.Offers.Count > 0 ? Background.ReviewArgument : null);
    }

    void End()
    {
        clock.Stop();
        check.Stop();
        icon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            clock.Dispose();
            icon.Icon?.Dispose();
            icon.Dispose();
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
