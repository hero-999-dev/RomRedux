using System.Runtime;
using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>Gives memory back to the system when a piece of work is over instead of keeping it for the next one.</summary>
static class Ram
{
    /// <summary>
    /// With <paramref name="asleep"/> the pages nobody uses right now go too. Windows brings back the few that are needed,
    /// so this is only for a program without a visible window.
    /// </summary>
    internal static void Release(bool asleep = false) => Task.Run(() =>
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
#if !MAC && !LINUX
        if (asleep) SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
#endif
    });

#if !MAC && !LINUX
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, nint least, nint most);
#endif
}
