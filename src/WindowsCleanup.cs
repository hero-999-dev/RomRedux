using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace RomRedux;

/// <summary>
/// What Windows itself counts as removable, from the same cleaners that its cleanup page and Disk Cleanup list.
/// Each cleaner is only asked for its size. Purge, the call that deletes, is never made.
/// </summary>
static class WindowsCleanup
{
    /// <param name="Bytes">All that Windows offers to remove, the Downloads folder included.</param>
    /// <param name="Downloads">The part of it that is the user's Downloads folder.</param>
    /// <param name="Partial">A cleaner did not answer, so there may be more.</param>
    internal readonly record struct Answer(long Bytes, long Downloads, bool Partial);

    const string Caches = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches", DownloadsName = "DownloadsFolder";
    // Windows' own cleaners only: one that another program registered would run its code inside RomRedux.
    static readonly string[] Names =
    [
        "Active Setup Temp Folders", "BranchCache", "Content Indexer Cleaner", "D3D Shader Cache", "Delivery Optimization Files", "Device Driver Packages",
        "Diagnostic Data Viewer database files", "Downloaded Program Files", DownloadsName, "Feedback Hub Archive log files", "Internet Cache Files",
        "Language Pack", "Offline Pages Files", "Old ChkDsk Files", "Previous Installations", "Recycle Bin", "RetailDemo Offline Content",
        "Setup Log Files", "System error memory dump files", "System error minidump files", "Temporary Files", "Temporary Setup Files",
        "Temporary Sync Files", "Thumbnail Cache", "Update Cleanup", "Upgrade Discarded Files", "User file versions", "Windows Defender",
        "Windows Error Reporting Files", "Windows ESD installation files", "Windows Reset Log Files", "Windows Upgrade Log Files",
    ];

    /// <summary>Null when Windows gives no answer at all. Can take minutes; call it on an STA thread of its own.</summary>
    [SupportedOSPlatform("windows")]
    internal static Answer? Read(CancellationToken cancel)
    {
        using var root = Registry.LocalMachine.OpenSubKey(Caches);
        if (root == null) return null;
        string drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        long total = 0, downloads = 0;
        bool partial = false, any = false;
        foreach (string name in Names)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                using var key = root.OpenSubKey(name);
                if (key == null || !Guid.TryParse(key.GetValue(null) as string, out var id)) continue;
                long size = Ask(key, id, drive, name, cancel);
                any = true;
                total += size;
                if (name == DownloadsName) downloads = size;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { partial = true; }
        }
        cancel.ThrowIfCancellationRequested();
        return any ? new(total, downloads, partial) : null;
    }

    [SupportedOSPlatform("windows")]
    static long Ask(RegistryKey key, Guid id, string drive, string name, CancellationToken cancel)
    {
        object cleaner = Activator.CreateInstance(Type.GetTypeFromCLSID(id, true)!)!;
        IntPtr shown = 0, about = 0, button = 0;
        try
        {
            var cache = (IEmptyVolumeCache)cleaner;
            uint flags = 0;
            int result = cleaner is IEmptyVolumeCache2 second
                ? second.InitializeEx(key.Handle.DangerousGetHandle(), drive, name, out shown, out about, out button, ref flags)
                : cache.Initialize(key.Handle.DangerousGetHandle(), drive, out shown, out about, ref flags);
            Marshal.ThrowExceptionForHR(result);
            try
            {
                if (result != 0) return 0; // S_FALSE: nothing of this kind to remove
                result = cache.GetSpaceUsed(out ulong size, new Progress(cancel));
                cancel.ThrowIfCancellationRequested();
                Marshal.ThrowExceptionForHR(result);
                return checked((long)size);
            }
            finally { cache.Deactivate(out _); }
        }
        finally
        {
            Marshal.FreeCoTaskMem(shown);
            Marshal.FreeCoTaskMem(about);
            Marshal.FreeCoTaskMem(button);
            Marshal.FinalReleaseComObject(cleaner);
        }
    }

    sealed class Progress(CancellationToken cancel) : IEmptyVolumeCacheCallBack
    {
        const int Abort = unchecked((int)0x80004004);
        public int ScanProgress(ulong used, uint flags, string? status) => cancel.IsCancellationRequested ? Abort : 0;
        public int PurgeProgress(ulong freed, ulong left, uint flags, string? status) => Abort;
    }

    // From emptyvc.h; the methods stand in the order of the header.
    [ComImport, Guid("8FCE5227-04DA-11d1-A004-00805F8ABE06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEmptyVolumeCache
    {
        [PreserveSig] int Initialize(IntPtr key, [MarshalAs(UnmanagedType.LPWStr)] string volume, out IntPtr name, out IntPtr about, ref uint flags);
        [PreserveSig] int GetSpaceUsed(out ulong size, IEmptyVolumeCacheCallBack progress);
        [PreserveSig] int Purge(ulong bytes, IEmptyVolumeCacheCallBack progress); // never called
        [PreserveSig] int ShowProperties(IntPtr window);
        [PreserveSig] int Deactivate(out uint flags);
    }

    [ComImport, Guid("02b7e3ba-4db3-11d2-b2d9-00c04f8eec8c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEmptyVolumeCache2
    {
        [PreserveSig] int Initialize(IntPtr key, [MarshalAs(UnmanagedType.LPWStr)] string volume, out IntPtr name, out IntPtr about, ref uint flags);
        [PreserveSig] int GetSpaceUsed(out ulong size, IEmptyVolumeCacheCallBack progress);
        [PreserveSig] int Purge(ulong bytes, IEmptyVolumeCacheCallBack progress); // never called
        [PreserveSig] int ShowProperties(IntPtr window);
        [PreserveSig] int Deactivate(out uint flags);
        [PreserveSig] int InitializeEx(IntPtr key, [MarshalAs(UnmanagedType.LPWStr)] string volume, [MarshalAs(UnmanagedType.LPWStr)] string keyName,
            out IntPtr name, out IntPtr about, out IntPtr button, ref uint flags);
    }

    [ComVisible(true), Guid("6E793361-73C6-11D0-8469-00AA00442901"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEmptyVolumeCacheCallBack
    {
        [PreserveSig] int ScanProgress(ulong used, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string? status);
        [PreserveSig] int PurgeProgress(ulong freed, ulong left, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string? status);
    }
}
