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
        Updater.SelfWork = Task.Run(CompressSelf);
        Updater.Prepare = file =>
        {
            if (!Native.Probe(file, new FileInfo(file).Length).Compressed) Native.Compress(file, Algorithm.Lzx);
        };
        ApplicationConfiguration.Initialize();
        Theme.Use(Memory.Load(null).Theme);
        Application.Run(new MainForm());
    }

    /// <summary>
    /// The app's own files come out of a zip plain: WOF compression lives in the file system, no archive
    /// carries it. So at each start the app gives its exe and dlls LZX once, quietly. A file already compressed,
    /// a disk that is not NTFS or a file Windows will not change is left as it is; the app runs the same.
    /// </summary>
    static bool IsAdmin()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    static void CompressSelf()
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory, "RomRedux*"))
            {
                if (Path.GetExtension(file) is not (".exe" or ".dll")) continue;
                long length = new FileInfo(file).Length;
                if (!Native.Probe(file, length).Compressed) Native.Compress(file, Algorithm.Lzx);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
