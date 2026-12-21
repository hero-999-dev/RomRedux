using System.IO.Compression;
using System.Runtime.InteropServices;

namespace RomRedux;

// Persist only totals. A single unlabelled estimate from an older release
// cannot be reused for a different method.
public sealed record GainEstimates
{
#if MAC
    public long? Lzfse { get; init; }
    public long? Zlib { get; init; }
    public long? Lzvn { get; init; }
    internal static ReadOnlySpan<Algorithm> Methods => [Algorithm.Lzfse, Algorithm.Zlib, Algorithm.Lzvn];
    internal long? For(Algorithm method) => method switch
    {
        Algorithm.Lzfse => Lzfse, Algorithm.Zlib => Zlib, Algorithm.Lzvn => Lzvn, _ => null
    };
    internal static GainEstimates From(long[] bytes) => new() { Lzfse = bytes[0], Zlib = bytes[1], Lzvn = bytes[2] };
#elif LINUX
    public long? Zstd { get; init; }
    public long? Zlib { get; init; }
    public long? Lzo { get; init; }
    /// <summary>The level the ZSTD figure was sampled at; absent means Btrfs's default.</summary>
    public int? ZstdLevel { get; init; }
    internal static ReadOnlySpan<Algorithm> Methods => [Algorithm.Zstd, Algorithm.Zlib, Algorithm.Lzo];
    // A ZSTD figure sampled at another level says nothing about this one: it reads as missing.
    internal long? For(Algorithm method) => method switch
    {
        Algorithm.Zstd => (ZstdLevel ?? Native.DefaultZstdLevel) == Native.ZstdLevel ? Zstd : null,
        Algorithm.Zlib => Zlib, Algorithm.Lzo => Lzo, _ => null
    };
    internal static GainEstimates From(long[] bytes) => new()
    {
        Zstd = bytes[0], Zlib = bytes[1], Lzo = bytes[2],
        ZstdLevel = Native.ZstdLevel == Native.DefaultZstdLevel ? null : Native.ZstdLevel,
    };
#else
    public long? Lzx { get; init; }
    public long? Xpress16K { get; init; }
    public long? Xpress8K { get; init; }
    public long? Xpress4K { get; init; }
    internal static ReadOnlySpan<Algorithm> Methods => [Algorithm.Lzx, Algorithm.Xpress16K, Algorithm.Xpress8K, Algorithm.Xpress4K];
    internal long? For(Algorithm method) => method switch
    {
        Algorithm.Lzx => Lzx, Algorithm.Xpress16K => Xpress16K, Algorithm.Xpress8K => Xpress8K,
        Algorithm.Xpress4K => Xpress4K, _ => null
    };
    internal static GainEstimates From(long[] bytes) => new()
        { Lzx = bytes[0], Xpress16K = bytes[1], Xpress8K = bytes[2], Xpress4K = bytes[3] };
#endif

    internal long Default => For(Methods[0]) ?? 0;
    internal bool Valid(long limit)
    {
        foreach (var method in Methods)
            if (For(method) is not long value || value < 0 || value > limit) return false;
        return true;
    }

    internal bool AnyAtLeast(long minimum)
    {
        foreach (var method in Methods)
            if (For(method) >= minimum) return true;
        return false;
    }
}

// One encoder per target, one file read for all methods. No OS compression
// attributes or temporary copies are needed for a preview.
internal sealed class GainEncoder : IDisposable
{
    readonly byte[] output = new byte[Native.ChunkSize + Native.ChunkSize / 16 + 4096];
    readonly MemoryStream encoded = new();
    readonly double[] saved = new double[GainEstimates.Methods.Length];
    double weights;

    // The weight is the number of eligible bytes this piece stands for. A plain mean of
    // per-file ratios lets a tiny file count as much as one that holds most of the target.
    internal void Include(byte[] buffer, int read, long length, double weight, CancellationToken ct)
    {
        if (!(weight > 0) || double.IsInfinity(weight)) return;
        static double Disk(double bytes) => Math.Ceiling(bytes / Native.ClusterSize) * Native.ClusterSize;
        for (int i = 0; i < saved.Length; i++)
        {
            Algorithm method = GainEstimates.Methods[i];
#if LINUX
            // Btrfs allocates each compressed extent separately. Rounding just
            // once per file overstates savings even for perfectly uniform data.
            double allocated = 0;
            for (int at = 0; at < read; at += Native.ChunkSize)
            {
                ct.ThrowIfCancellationRequested();
                var span = buffer.AsSpan(at, Math.Min(Native.ChunkSize, read - at));
                int n = PackExtent(method, span, ct);
                allocated += Disk(n <= 0 ? span.Length : Math.Min(n, span.Length));
            }
            double projected = Disk(allocated * length / read);
            saved[i] += weight * Math.Clamp((Disk(length) - projected) / length, 0, 1);
#else
            int block = method switch
            {
                Algorithm.Xpress4K or Algorithm.Lzo => 4096, Algorithm.Xpress8K => 8192,
                Algorithm.Xpress16K => 16384, _ => Native.ChunkSize
            };
            long small = 0;
            for (int at = 0; at < read; at += block)
            {
                ct.ThrowIfCancellationRequested();
                var span = buffer.AsSpan(at, Math.Min(block, read - at));
                int n = Pack(method, span);
                small += n <= 0 ? span.Length : Math.Min(n, span.Length);
            }
            double ratio = (double)small / read;
            saved[i] += weight * Math.Clamp((Disk(length) - Disk(length * ratio)) / length, 0, 1);
#endif
        }
        weights += weight;
    }

    internal GainEstimates? Finish(long eligible)
    {
        if (eligible > 0 && !(weights > 0)) return null;
        var result = new long[saved.Length];
        if (weights > 0)
            for (int i = 0; i < saved.Length; i++)
                result[i] = (long)((decimal)eligible * (decimal)Math.Clamp(saved[i] / weights, 0, 1));
        return GainEstimates.From(result);
    }

    int Approximate(ReadOnlySpan<byte> span, CompressionLevel level)
    {
        encoded.SetLength(0);
        using (var stream = new DeflateStream(encoded, level, leaveOpen: true)) stream.Write(span);
        return (int)encoded.Length;
    }

#if MAC
    int Pack(Algorithm method, ReadOnlySpan<byte> span) => Native.Encode(span, output, method);
#elif LINUX
    // The kernel does the real write. Userspace Zstd and LZO are optional.
    // LZO1X_1 requires 16384 dictionary entries, at most 8 bytes each.
    readonly byte[] work = new byte[16384 * 8];
    bool zstd = true, lzo = true;
    [DllImport("libzstd.so.1", EntryPoint = "ZSTD_compress")]
    static extern nuint Zstd(byte[] dst, nuint capacity, in byte src, nuint size, int level);
    [DllImport("liblzo2.so.2", EntryPoint = "lzo1x_1_compress")]
    static extern int Lzo(in byte src, nuint size, byte[] dst, out nuint written, byte[] work);

    int PackExtent(Algorithm method, ReadOnlySpan<byte> span, CancellationToken ct)
    {
        if (method != Algorithm.Lzo) return Pack(method, span);
        // LZO frames are independent, but share the extent's disk allocation.
        // A four-byte length field may not straddle a sector boundary.
        const int header = sizeof(uint);
        int bytes = header;
        for (int at = 0; at < span.Length; at += Native.ClusterSize)
        {
            ct.ThrowIfCancellationRequested();
            int left = Native.ClusterSize - bytes % Native.ClusterSize;
            if (left < header) bytes += left;
            int length = Math.Min(Native.ClusterSize, span.Length - at);
            int n = Pack(method, span.Slice(at, length));
            if (n <= 0) return span.Length;
            bytes += header + n;
            if (bytes >= span.Length) return span.Length;
        }
        return bytes;
    }

    int Pack(Algorithm method, ReadOnlySpan<byte> span)
    {
        if (method == Algorithm.Zlib)
        {
            encoded.SetLength(0);
            using (var z = new ZLibStream(encoded, new ZLibCompressionOptions { CompressionLevel = 3 }, leaveOpen: true))
                z.Write(span);
            return (int)encoded.Length;
        }
        try
        {
            if (method == Algorithm.Zstd && zstd)
            {
                nuint n = Zstd(output, (nuint)output.Length, in MemoryMarshal.GetReference(span), (nuint)span.Length, Native.ZstdLevel);
                if (n > 0 && n <= (nuint)output.Length) return (int)n;
            }
            if (method == Algorithm.Lzo && lzo && Lzo(in MemoryMarshal.GetReference(span), (nuint)span.Length,
                output, out var written, work) == 0 && written > 0 && written <= (nuint)output.Length) return (int)written;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            if (method == Algorithm.Zstd) zstd = false; else lzo = false;
        }
        return Approximate(span, method == Algorithm.Zstd ? CompressionLevel.Optimal : CompressionLevel.Fastest);
    }
#else
    // XPRESS with Huffman encoding in raw block mode. WOF exposes no
    // in-memory LZX encoder, so estimate that method in 32 KiB windows.
    const uint XpressHuffRaw = 4 | 0x20000000;
    IntPtr compressor;
    bool initialized;
    [DllImport("cabinet.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool CreateCompressor(uint algorithm, IntPtr allocator, out IntPtr compressor);
    [DllImport("cabinet.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool Compress(IntPtr compressor, in byte src, nuint size, byte[] dst, nuint capacity, out nuint written);
    [DllImport("cabinet.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool CloseCompressor(IntPtr compressor);

    int Pack(Algorithm method, ReadOnlySpan<byte> span)
    {
        if (method == Algorithm.Lzx) return Approximate(span, CompressionLevel.Optimal);
        if (!initialized)
        {
            initialized = true;
            try
            {
                if (!CreateCompressor(XpressHuffRaw, IntPtr.Zero, out compressor)) compressor = IntPtr.Zero;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        }
        if (compressor == IntPtr.Zero) return Approximate(span, CompressionLevel.Fastest);
        return Compress(compressor, in MemoryMarshal.GetReference(span), (nuint)span.Length, output,
            (nuint)output.Length, out var n) && n > 0 && n < (nuint)span.Length ? (int)n : span.Length;
    }
#endif
    public void Dispose()
    {
#if !MAC && !LINUX
        if (compressor != IntPtr.Zero) CloseCompressor(compressor);
        compressor = IntPtr.Zero;
#endif
        encoded.Dispose();
    }
}
