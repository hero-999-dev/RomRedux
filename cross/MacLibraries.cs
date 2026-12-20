#if MAC
using System.Reflection;
using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>Bind only our three bundled libraries. Leave system imports to the runtime.</summary>
internal static class MacLibraries
{
    internal static string? AvaloniaPath { get; } = Configure();

    internal static string? Frameworks(string? executable)
    {
        if (executable == null || !Path.IsPathFullyQualified(executable)) return null;
        var bin = new FileInfo(executable).Directory;
        if (bin?.Name != "MacOS" || bin.Parent?.Name != "Contents") return null; // dotnet run
        return Path.Combine(bin.Parent.FullName, "Frameworks");
    }

    static string? Configure()
    {
        string? folder = Frameworks(Environment.ProcessPath);
        if (folder == null) return null;
        string Bind(Assembly assembly, string name)
        {
            string path = Path.Combine(folder, name + ".dylib");
            if (!Native.Stat(folder, out var dir) || (dir.Mode & 0xF000) != 0x4000 ||
                !Native.Stat(path, out var file) || !file.Regular || file.Links != 1)
                throw new DllNotFoundException(path);
            NativeLibrary.SetDllImportResolver(assembly, (import, _, _) =>
                import == name || import == name + ".dylib" ? NativeLibrary.Load(path) : IntPtr.Zero);
            return path;
        }

        Bind(typeof(SkiaSharp.SKBitmap).Assembly, "libSkiaSharp");
        Bind(typeof(HarfBuzzSharp.Buffer).Assembly, "libHarfBuzzSharp");
        return Bind(typeof(Avalonia.AvaloniaNativePlatformOptions).Assembly, "libAvaloniaNative");
    }
}
#endif
