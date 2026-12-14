using System.Globalization;

namespace RomRedux;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = Fmt.Tr;
        CultureInfo.CurrentCulture = Fmt.Tr;
        Updater.AfterStart(args);
        Native.NameForTaskbar("RomRedux.App");
        Task.Run(CompressSelf);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    /// <summary>
    /// The app's own files come out of a zip plain: WOF compression lives in the file system, no archive
    /// carries it. So at each start the app gives its exe and dlls LZX once, quietly. A file already compressed,
    /// a disk that is not NTFS or a file Windows will not change is left as it is; the app runs the same.
    /// </summary>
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
