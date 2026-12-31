using System.Globalization;

namespace RomRedux;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        args = Updater.AfterStart(args);
        if (args.Length >= 1 && args[0] == "--recompress")
        {
            Memory memory = Memory.Load(null);
            Environment.Exit(Recompress.Headless(memory, Enum.TryParse(memory.Algorithm, out Algorithm m) ? m : Algorithm.Lzx, IsAdmin()));
        }
        if (args.Length >= 1 && args[0] == Background.Argument)
        {
            Memory memory = Memory.Load(null);
            using FileStream? only = Background.Claim(memory.ProfileFile);
            if (only == null) return;
            ApplicationConfiguration.Initialize();
            L.Use(memory.Language);
            using var tray = new Tray(new BackgroundCheck(memory));
            Application.Run(tray);
            return;
        }
        Background.Reviewing = args.Contains(Background.ReviewArgument);
        Uninstall.Read(args);
        Moving.Read(args);
        Native.NameForTaskbar(TaskbarIcon.Id);
        Memory profile = Memory.Load();
        // A window that is open already answers for the folder; this copy ends.
        string? folder = Uninstall.Asked ? null : ShellMenu.Read(args);
        if (folder != null && Tray.HandFolder(profile.ProfileFile, folder)) return;
        if (!Uninstall.Asked && Moving.SameUser()) Background.Unite(profile);
        // Once per copy and update: a file the user deleted does not come back at every start.
        if (!Uninstall.Asked && (!profile.GuideShown || Updater.JustUpdated)) Uninstall.PutFile();
        Installed.Refresh(Path.GetDirectoryName(Environment.ProcessPath!)!, Updater.CurrentText);
        Engine guard = profile.CreateEngine();
        Updater.SelfWork = Task.Run(() => CompressSelf(guard));
        Updater.Prepare = file =>
        {
            if (!Memory.Load().CreateEngine().IsProtected(file) && !Native.Probe(file, new FileInfo(file).Length).Compressed)
                Native.Compress(file, Algorithm.Lzx);
        };
        ApplicationConfiguration.Initialize();
        Theme.Use(profile.Theme);
        // The window waits for clicks most of the time; when one comes it goes before the measuring threads,
        // of this program or any other, or a change of tab takes several times as long on a busy computer.
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        RomRedux.MainForm.Asked = folder;
        // Read once: the window goes on with the same memory, unless something was in the way of it just now.
        Windows.MainForm = profile.CanProcess ? new MainForm(profile) : new MainForm();
        Application.Run(Windows);
    }

    /// <summary>Names the window the program lives by: another language or theme puts a new one in its place.</summary>
    public static readonly ApplicationContext Windows = new();

    static bool IsAdmin()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    // Only the running executable and its own loaded assembly. A similarly named file in a
    // portable folder may be the user's, even if its extension is .exe or .dll.
    static void CompressSelf(Engine guard)
    {
        try
        {
            string home = AppContext.BaseDirectory;
            string exe = Path.Combine(home, "RomRedux.exe");
            if (!string.Equals(exe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return;
#pragma warning disable IL3000 // Bundled assemblies have no separate file. The empty path is intentional.
            string library = typeof(Program).Assembly.Location;
#pragma warning restore IL3000
            foreach (string file in new[] { exe, library })
            {
                if (string.IsNullOrEmpty(file) || guard.IsProtected(file) || !Engine.SafePath(file)) continue;
                long length = new FileInfo(file).Length;
                var probe = Native.Probe(file, length);
                if (!probe.Blocked && !probe.Compressed) Native.Compress(file, Algorithm.Lzx);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
