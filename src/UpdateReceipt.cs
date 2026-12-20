using System.Security.Cryptography;
using System.Text.Json;

namespace RomRedux;

/// <summary>One exclusive receipt per installation. It contains no deletion paths. An interrupted
/// replacement can only be settled after a complete application has opened a window. The sibling's
/// name is derived from a nonce and both sides must still match the recorded packages.</summary>
internal sealed class UpdateReceipt : IDisposable
{
    internal sealed record Data(Guid Id, string Before, string After, string Previous, string Next);
    internal Data State { get; }
    readonly FileStream stream;
    readonly byte[] content;

    UpdateReceipt(FileStream stream, byte[] content, Data state) =>
        (this.stream, this.content, State) = (stream, content, state);

    static string Name(string target) => Path.Combine(Path.GetDirectoryName(target)!,
        $".romredux~update-{Path.GetFileName(target)}.pending");

    internal static string Sibling(string target, Guid id) =>
        Path.Combine(Path.GetDirectoryName(target)!, $".romredux~update-{id:N}");

    internal static string Digest(string file)
    {
        using var input = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    internal static UpdateReceipt Begin(string target, Guid id, string previous, string next, Version expected)
    {
        var state = new Data(id, Updater.CurrentText, expected.ToString(3), previous, next);
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(state);
        var stream = new FileStream(Name(target), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
            return new(stream, content, state);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal static UpdateReceipt? Resume(string target)
    {
        string name = Name(target);
        if (!File.Exists(name) || !Engine.SafePath(target) ||
            (File.GetAttributes(name) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return null;
        var stream = new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            if (stream.Length is > 0 and <= 4096)
            {
                var content = new byte[stream.Length];
                stream.ReadExactly(content);
                if (JsonSerializer.Deserialize<Data>(content) is { } state &&
                    state.Id != Guid.Empty && Version.TryParse(state.Before, out _) &&
                    Version.TryParse(state.After, out _) && !string.IsNullOrEmpty(state.Previous) &&
                    !string.IsNullOrEmpty(state.Next)) return new(stream, content, state);
            }
            stream.Dispose();
            return null;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal void Forget()
    {
        string path = stream.Name;
        stream.Dispose();
        try
        {
            if (new FileInfo(path).Length == content.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => stream.Dispose();
}
