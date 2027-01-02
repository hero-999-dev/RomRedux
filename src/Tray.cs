using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>The icon beside the clock while RomRedux runs without a window.</summary>
sealed class Tray : ApplicationContext
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", EntryPoint = "IsWindowEnabled")] internal static extern bool Enabled(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, ref CopyData l, uint flags, uint timeout, out IntPtr answer);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr status);

    /// <summary>Asks a window to come to the front by itself.</summary>
    internal static readonly uint Call = RegisterWindowMessage("RomRedux.Open");

    /// <summary>Asks it to show what the notification was about as well.</summary>
    internal static readonly uint Review = RegisterWindowMessage("RomRedux.Review");

    /// <summary>
    /// Windows keeps this copy, which has no administrator rights, from restoring a window that has them.
    /// The window lets these messages through and does the rest itself.
    /// </summary>
    internal static void Hear(Form window) =>
        window.HandleCreated += (_, _) =>
        {
            ChangeWindowMessageFilterEx(window.Handle, Call, 1, IntPtr.Zero);
            ChangeWindowMessageFilterEx(window.Handle, Review, 1, IntPtr.Zero);
            ChangeWindowMessageFilterEx(window.Handle, Handed, 1, IntPtr.Zero);
        };

    /// <summary>WM_COPYDATA: a folder from Windows' right-click menu, for the window that is open already.</summary>
    internal const uint Handed = 0x4A;
    const nint FolderKind = 0x52526F6D;

    [StructLayout(LayoutKind.Sequential)]
    struct CopyData { public nint Kind; public int Bytes; public IntPtr Data; }

    /// <summary>Gives the folder to the open window that works with the same memory. False when there is none.</summary>
    internal static bool HandFolder(string profile, string folder)
    {
        string text = profile + "\n" + folder;
        IntPtr data = Marshal.StringToHGlobalUni(text);
        try
        {
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath!)))
                using (p)
                {
                    if (p.Id == Environment.ProcessId || p.MainWindowHandle is var window && window == IntPtr.Zero) continue;
                    AllowSetForegroundWindow(p.Id);
                    var sent = new CopyData { Kind = FolderKind, Bytes = text.Length * 2, Data = data };
                    if (SendMessageTimeout(window, Handed, IntPtr.Zero, ref sent, 2, 5000, out IntPtr answer) != IntPtr.Zero && answer == 1) return true;
                }
            return false;
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    /// <summary>The folder in such a message, or null when it is not for a window with this memory.</summary>
    internal static string? ReadFolder(IntPtr message, string profile)
    {
        var sent = Marshal.PtrToStructure<CopyData>(message);
        if (sent.Kind != FolderKind || sent.Bytes is <= 0 or > 1 << 17 || sent.Data == IntPtr.Zero) return null;
        string[] parts = Marshal.PtrToStringUni(sent.Data, sent.Bytes / 2).Split('\n');
        return parts.Length == 2 && parts[1].Length > 0 && parts[0].Equals(profile, StringComparison.OrdinalIgnoreCase) ? parts[1] : null;
    }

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
        icon.BalloonTipClicked += (_, _) => Open(review: true);
        check.Found += () => icon.ShowBalloonTip(10000, IdleSavings.Title, check.Notice, ToolTipIcon.None);
        // The start and a check leave memory behind that is not needed for waiting.
        // The waiting itself collects a little as well, so what it gathered goes every five minutes.
        bool rested = false;
        int beats = 0;
        clock.Tick += (_, _) =>
        {
            if (!check.Beat()) { End(); return; }
            if (check.Looking) rested = false;
            else if (!rested || ++beats >= 60) { rested = true; beats = 0; Ram.Release(asleep: true); }
            clock.Interval = check.Looking ? 1000 : 5000; // a window that opens meanwhile waits no longer than this
        };
        clock.Start();
    }

    /// <param name="review">The notification was clicked: show what it was about. The icon itself only opens the window.</param>
    void Open(bool review = false)
    {
        foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath!)))
            using (p)
            {
                if (p.Id == Environment.ProcessId || p.MainWindowHandle is var window && window == IntPtr.Zero) continue;
                AllowSetForegroundWindow(p.Id);
                PostMessage(window, review ? Review : Call, IntPtr.Zero, IntPtr.Zero);
                Raise(window); // for a window of an earlier version, which does not know the message
                return;
            }
        Background.OpenWindow(review ? Background.ReviewArgument : null);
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
