#:project ../src/RomRedux.csproj
#:property TargetFramework=net10.0-windows
#:property PublishAot=false

// dotnet run --file tests/WindowsFileUse.cs -c Release
// Exercise the actual WinForms engine against disposable files on an NTFS volume with WOF.
using System.Diagnostics;
using RomRedux;

string folder = Directory.CreateTempSubdirectory("rr-wof-").FullName;
if (new DriveInfo(folder).DriveFormat != "NTFS") throw new IOException("The Windows file-use tests require NTFS.");
int count = 0;
foreach (bool restore in new[] { false, true })
{
    foreach (var scenario in Enum.GetValues<Scenario>())
    {
        Exercise(folder, restore, scenario);
        count++;
    }
}
Directory.Delete(folder);
Console.WriteLine($"All {count} Windows file-use scenarios passed.");

static void Exercise(string folder, bool restore, Scenario scenario)
{
    string name = (restore ? "decompress-" : "compress-") + scenario;
    string path = Path.Combine(folder, name + ".txt");
    byte[] expected = new byte[256 * 1024];
    for (int i = 0; i < expected.Length; i++) expected[i] = (byte)(65 + i % 23);
    File.WriteAllBytes(path, expected);
    File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
    DateTime time = File.GetLastWriteTimeUtc(path);
    if (restore)
    {
        var setup = new Engine().Compress([path], Algorithm.Lzx, CancellationToken.None).Single();
        Check(setup.Changed == 1, "prepare compressed file");
    }
    Check(IsCompressed() == restore, "initial compression state");
    var attributes = File.GetAttributes(path);
    var share = scenario switch
    {
        Scenario.Reader => FileShare.ReadWrite | FileShare.Delete,
        Scenario.Replace => FileShare.Delete,
        _ => FileShare.None,
    };
    // Even opening a WOF file for writing can remove the backing. Begin with a reader in both directions.
    using var held = File.Open(path, FileMode.Open, FileAccess.Read, share);
    var engine = new Engine();
    using var stop = new CancellationTokenSource();
    var job = Task.Run(() => (restore ? engine.Decompress([path], stop.Token)
        : engine.Compress([path], Algorithm.Lzx, stop.Token)).Single());
    try
    {
        Check(SpinWait.SpinUntil(() => engine.Working || job.IsCompleted, 5000), "worker started");
        Thread.Sleep(scenario is Scenario.LastRetry or Scenario.Cancel ? 950 : 200);
        Check(!job.IsCompleted && engine.DoneFiles == 0, "still waiting for the open file");
        var reaction = Stopwatch.StartNew();
        switch (scenario)
        {
            case Scenario.Cancel:
                stop.Cancel();
                break;
            case Scenario.Write:
                expected[0] ^= 1;
                held.Dispose();
                using (var writer = File.OpenWrite(path)) writer.WriteByte(expected[0]);
                File.SetLastWriteTimeUtc(path, time);
                break;
            case Scenario.Replace:
                expected[0] ^= 1;
                string replacement = path + ".replacement";
                File.WriteAllBytes(replacement, expected);
                File.SetLastWriteTimeUtc(replacement, time);
                File.Move(path, path + ".held");
                File.Move(replacement, path);
                break;
            case Scenario.Attributes:
                attributes |= FileAttributes.Hidden;
                File.SetAttributes(path, attributes);
                break;
        }
        if (scenario is not (Scenario.Timeout or Scenario.Cancel)) held.Dispose();
        TargetResult result = job.WaitAsync(TimeSpan.FromSeconds(6)).GetAwaiter().GetResult();
        reaction.Stop();
        held.Dispose();
        bool changed = scenario is Scenario.Release or Scenario.LastRetry or Scenario.Reader;
        if (changed)
            Check(result.Changed == 1 && result.Failed == 0 && !engine.Cancelled, "one successful change");
        else if (scenario == Scenario.Cancel)
            Check(engine.Cancelled && result.Changed == 0 && result.Failed == 0 && reaction.ElapsedMilliseconds < 450,
                "cancel the last wait immediately without a failure");
        else
            Check(result.Changed == 0 && result.Failed == 1 && result.Failures.Single().Reason == "kullanımda",
                "leave the file alone");
        Check(engine.DoneFiles == (scenario == Scenario.Cancel ? 0 : 1), "count only the final outcome");
        if (scenario is Scenario.Timeout or Scenario.LastRetry)
            Check(engine.Work.ElapsedMilliseconds is >= 1450 and < 5000, "bounded retry");
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(expected), "contents preserved");
        Check(File.GetLastWriteTimeUtc(path) == time && File.GetAttributes(path) == attributes, "time and attributes preserved");
        // A write to a WOF file undoes compression, and the replacement file was never compressed.
        bool compressed = scenario is not (Scenario.Write or Scenario.Replace) && (changed ? !restore : restore);
        Check(IsCompressed() == compressed, "final compression state");
        if (scenario == Scenario.Replace)
        {
            expected[0] ^= 1;
            Check(File.ReadAllBytes(path + ".held").AsSpan().SequenceEqual(expected), "moved original preserved");
            File.Delete(path + ".held");
        }
        Console.WriteLine($"PASS {name} {engine.Work.ElapsedMilliseconds}ms changed={result.Changed} failed={result.Failed} cancelled={engine.Cancelled}");
    }
    finally
    {
        stop.Cancel();
        held.Dispose();
    }
    File.Delete(path);

    bool IsCompressed() => new Engine().Measure([path], CancellationToken.None).Single().AlreadyCompressed == 1;

    void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException($"{name}: {detail}");
    }
}

enum Scenario { Release, LastRetry, Reader, Timeout, Cancel, Write, Replace, Attributes }
