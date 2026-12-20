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
        Native.NameForTaskbar("RomRedux.App");
        Memory profile = Memory.Load();
        Engine guard = profile.CreateEngine();
        Updater.SelfWork = Task.Run(() => CompressSelf(guard));
        Updater.Prepare = file =>
        {
            if (!profile.CreateEngine().IsProtected(file) && !Native.Probe(file, new FileInfo(file).Length).Compressed)
                Native.Compress(file, Algorithm.Lzx);
        };
        ApplicationConfiguration.Initialize();
        Theme.Use(profile.Theme);
        Application.Run(new MainForm());
    }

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
