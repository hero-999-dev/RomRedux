#if MAC
using System.ComponentModel;
using System.Diagnostics;

namespace RomRedux;

/// <summary>Check the local bundle seal in addition to the download and per-file digests.
/// An ad hoc signature checks consistency. It never authenticates the publisher.</summary>
internal static class MacBundle
{
    const string Executable = "Contents/MacOS/RomRedux";
    const string Resources = "Contents/_CodeSignature/CodeResources";
    const string Manifest = "Contents/Resources/RomRedux.files.json";

    internal static bool Matches(Dictionary<string, string> payload, IEnumerable<string> actual)
    {
        var names = new HashSet<string>(payload.Keys, StringComparer.Ordinal);
        if (!names.SetEquals(["Contents/Info.plist", "Contents/PkgInfo", "Contents/Resources/RomRedux.icns",
            "Contents/Frameworks/libAvaloniaNative.dylib", "Contents/Frameworks/libHarfBuzzSharp.dylib",
            "Contents/Frameworks/libSkiaSharp.dylib"])) return false;
        names.UnionWith([Executable, Resources, Manifest]);
        return names.SetEquals(actual);
    }

    internal static string Fingerprint(string root) =>
        UpdateReceipt.Digest(Path.Combine(root, Executable)) + ":" +
        UpdateReceipt.Digest(Path.Combine(root, Resources));

    internal static string Verify(string root, Dictionary<string, string> payload)
    {
        static InvalidDataException Invalid() => new(L.T("Uygulama dosyaları doğrulanamadı."));
        if (!OperatingSystem.IsMacOS() || !Path.IsPathFullyQualified(root)) throw Invalid();
        string before = Fingerprint(root);
        try
        {
            using var check = Process.Start(new ProcessStartInfo("/usr/bin/codesign")
            {
                UseShellExecute = false,
                ArgumentList = { "--verify", "--deep", "--strict", "--all-architectures",
                    "-R=identifier \"app.romredux.RomRedux\"", root },
            }) ?? throw Invalid();
            if (!check.WaitForExit(30000))
            {
                check.Kill();
                throw Invalid();
            }
            if (check.ExitCode != 0 || before != Fingerprint(root)) throw Invalid();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new InvalidDataException(L.T("Uygulama dosyaları doğrulanamadı."), ex);
        }

        // Pin both complete files, including signature data, through exchange and recovery.
        // Do not exempt the signature directory or accept a digest supplied for either file.
        string[] hashes = before.Split(':');
        payload.Add(Executable, hashes[0].ToLowerInvariant());
        payload.Add(Resources, hashes[1].ToLowerInvariant());
        return before;
    }
}
#endif
