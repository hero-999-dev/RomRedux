#if MAC
using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace RomRedux;

/// <summary>Inspect the .NET single-file index without loading any of the candidate's code.
/// This build uses SDK bundle format 6.0 with uncompressed, memory-mapped assemblies.</summary>
internal static class MacPayload
{
    // See Microsoft.NET.HostModel/Bundle/{Manifest,FileEntry}.cs and HostWriter.SetAsBundle.
    static readonly byte[] Marker = Convert.FromHexString(
        "8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE");

    static (long Header, long EarliestEntry) FindManifest(Stream input, byte[] block)
    {
        // The 64-bit offset immediately precedes the SDK marker. Keep enough overlap
        // for an offset and marker spanning two blocks. Never read a path from disk here.
        int overlap = Marker.Length + sizeof(long);
        while (input.Length - input.Position >= overlap)
        {
            int length = (int)Math.Min(block.Length, input.Length - input.Position);
            input.ReadExactly(block.AsSpan(0, length));
            int at = block.AsSpan(0, length).IndexOf(Marker);
            if (at >= sizeof(long))
            {
                long offset = BinaryPrimitives.ReadInt64LittleEndian(block.AsSpan(at - sizeof(long)));
                return (offset, input.Position - length + at + Marker.Length);
            }
            if (input.Position == input.Length) break;
            input.Position -= overlap - 1;
        }
        return (-1, 0);
    }

    static string ReadName(BinaryReader reader)
    {
        int count = reader.ReadByte(); // single-byte 7-bit lengths in this SDK bundle
        if (count is <= 0 or > 127) throw new InvalidDataException();
        Span<byte> data = stackalloc byte[count];
        reader.BaseStream.ReadExactly(data);
        return new UTF8Encoding(false, true).GetString(data);
    }

    internal static bool Verify(string executable, string rid, Version version, Dictionary<string, string> expected)
    {
        try
        {
            using var stream = File.OpenRead(executable);
            using var reader = new BinaryReader(stream);
            uint cpu = rid switch { "osx-arm64" => 0x0100000c, "osx-x64" => 0x01000007, _ => 0 };
            if (cpu == 0 || reader.ReadUInt32() != 0xfeedfacf || reader.ReadUInt32() != cpu) return false;
            byte[] block = new byte[65536];
            var (header, previousEnd) = FindManifest(stream, block);
            if (header <= previousEnd || header >= stream.Length) return false;
            stream.Position = header;
            if (reader.ReadInt32() != 6 || reader.ReadInt32() != 0) return false;
            int count = reader.ReadInt32();
            if (count is < 3 or > 4096 || count != expected.Count) return false;
            _ = ReadName(reader); // SDK bundle ID
            (long, long) deps = (reader.ReadInt64(), reader.ReadInt64());
            (long, long) config = (reader.ReadInt64(), reader.ReadInt64());
            if (reader.ReadUInt64() != 0) return false; // no extraction flags
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int i = 0; i < count; ++i)
            {
                long offset = reader.ReadInt64(), length = reader.ReadInt64();
                if (offset < previousEnd || length <= 0 || length > header - offset || reader.ReadInt64() != 0)
                    return false;
                int type = reader.ReadByte();
                string name = ReadName(reader);
                if (name.IndexOfAny(['/', '\\', '\0', ':']) >= 0 || !seen.Add(name) ||
                    !expected.TryGetValue(name, out string? hash)) return false;
                bool valid = type switch
                {
                    1 => name.EndsWith(".dll", StringComparison.Ordinal),
                    3 => name == "RomRedux.deps.json" && deps == (offset, length),
                    4 => name == "RomRedux.runtimeconfig.json" && config == (offset, length),
                    _ => false,
                };
                if (!valid) return false;
                long next = stream.Position;
                stream.Position = offset;
                previousEnd = offset + length;
                if (name == "RomRedux.dll")
                {
                    if (length > int.MaxValue) return false;
                    using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen | PEStreamOptions.PrefetchMetadata, (int)length);
                    var metadata = pe.GetMetadataReader();
                    var assembly = metadata.GetAssemblyDefinition();
                    if (metadata.GetString(assembly.Name) != "RomRedux" ||
                        assembly.Version.ToString(3) != version.ToString(3)) return false;
                    stream.Position = offset;
                }
                while (stream.Position < previousEnd)
                {
                    int size = (int)Math.Min(block.Length, previousEnd - stream.Position);
                    stream.ReadExactly(block.AsSpan(0, size));
                    digest.AppendData(block, 0, size);
                }
                if (Convert.ToHexStringLower(digest.GetHashAndReset()) != hash) return false;
                stream.Position = next;
            }
            return expected.ContainsKey("RomRedux.dll") && expected.ContainsKey("RomRedux.deps.json") &&
                expected.ContainsKey("RomRedux.runtimeconfig.json");
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or InvalidDataException
            or ArgumentException or FormatException or InvalidOperationException or OverflowException)
        {
            return false;
        }
    }
}
#endif
