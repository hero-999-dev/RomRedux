using System.Runtime.InteropServices;
#if LINUX
using Tmds.DBus.Protocol;
#endif

namespace RomRedux;

// Only ask for a duration. No input hooks, event streams, simulated input or
// assumption that an inactive window means that the user left the computer.
internal static class SessionIdle
{
    internal static async Task<TimeSpan?> ReadAsync()
    {
        try
        {
#if LINUX
            // Xwayland cannot see input to native Wayland clients.
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) ||
                string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase))
                return await DesktopIdle().ConfigureAwait(false);
            return XIdle();
#elif MAC
            // CombinedSessionState, kCGAnyInputEventType.
            return FromQuartz(CGEventSourceSecondsSinceLastEventType(0, uint.MaxValue));
#else
            var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref input)) return null;
            // Both timestamps have the same 32-bit wrap. A small negative
            // difference can also occur with non-monotonic input timestamps.
            uint elapsed = unchecked(GetTickCount() - input.Tick);
            return elapsed <= int.MaxValue ? TimeSpan.FromMilliseconds(elapsed) : null;
#endif
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Optional desktop APIs, missing libraries and disconnected sessions
            // must never enable a check or prevent normal manual work.
            return null;
        }
    }

#if LINUX
    [StructLayout(LayoutKind.Sequential)]
    struct SaverInfo
    {
        public nuint Window;
        public int State, Kind;
        public nuint UntilOrSince, Idle, EventMask;
    }
    [DllImport("libX11.so.6")] static extern nint XOpenDisplay(nint name);
    [DllImport("libX11.so.6")] static extern int XCloseDisplay(nint display);
    [DllImport("libX11.so.6")] static extern nuint XDefaultRootWindow(nint display);
    [DllImport("libXss.so.1")] static extern int XScreenSaverQueryInfo(nint display, nuint window, out SaverInfo info);

    static TimeSpan? XIdle()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) return null;
        nint display = XOpenDisplay(0);
        if (display == 0) return null;
        try
        {
            return XScreenSaverQueryInfo(display, XDefaultRootWindow(display), out var info) != 0 &&
                info.Idle <= uint.MaxValue ? TimeSpan.FromMilliseconds((double)info.Idle) : null;
        }
        finally { XCloseDisplay(display); }
    }

    // The existing Avalonia D-Bus client talks only to already running services.
    // Give each probe a deadline. An unsupported interface is normal on Linux.
    static Task<ulong> Duration(string service, string path, string member, bool seconds = false)
    {
        var bus = DBusConnection.Session;
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(service, path, service, member, flags: MessageFlags.NoAutoStart);
        return bus.CallMethodAsync<ulong>(writer.CreateMessage(), static (message, state) =>
        {
            var reader = message.GetBodyReader();
            return state is true ? reader.ReadUInt32() * 1000UL : reader.ReadUInt64();
        }, seconds).WaitAsync(TimeSpan.FromSeconds(1));
    }

    static Task<VariantValue> Property(string name)
    {
        var bus = DBusConnection.System;
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader("org.freedesktop.login1", "/org/freedesktop/login1/session/self",
            "org.freedesktop.DBus.Properties", "Get", "ss", MessageFlags.NoAutoStart);
        writer.WriteString("org.freedesktop.login1.Session");
        writer.WriteString(name);
        return bus.CallMethodAsync(writer.CreateMessage(), static (message, _) =>
            message.GetBodyReader().ReadVariantValue(), null).WaitAsync(TimeSpan.FromSeconds(1));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Timespec { public long Seconds, Nanoseconds; }
    [DllImport("libc")] static extern int clock_gettime(int clock, out Timespec value);

    static async Task<TimeSpan?> DesktopIdle()
    {
        try
        {
            ulong ms = await Duration("org.gnome.Mutter.IdleMonitor",
                "/org/gnome/Mutter/IdleMonitor/Core", "GetIdletime").ConfigureAwait(false);
            return ms <= long.MaxValue / TimeSpan.TicksPerMillisecond ? TimeSpan.FromTicks((long)ms * TimeSpan.TicksPerMillisecond) : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        try
        {
            ulong ms = await Duration("org.freedesktop.ScreenSaver", "/ScreenSaver", "GetSessionIdleTime", seconds: true)
                .ConfigureAwait(false);
            // A zero from a responding desktop means active. Do not override it
            // with a possibly older idle hint from logind.
            return TimeSpan.FromMilliseconds((double)ms);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }

        if (!(await Property("IdleHint").ConfigureAwait(false)).GetBool()) return TimeSpan.Zero;
        ulong since = (await Property("IdleSinceHintMonotonic").ConfigureAwait(false)).GetUInt64();
        if (since == 0 || clock_gettime(1, out var clock) != 0) return null; // CLOCK_MONOTONIC
        ulong now = (ulong)clock.Seconds * 1_000_000 + (ulong)clock.Nanoseconds / 1000;
        return since <= now ? TimeSpan.FromMicroseconds((double)(now - since)) : null;
    }
#elif MAC
    internal static TimeSpan? FromQuartz(double seconds) =>
        double.IsFinite(seconds) && seconds >= 0 && seconds < TimeSpan.MaxValue.TotalSeconds
            ? TimeSpan.FromSeconds(seconds) : null;

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    static extern double CGEventSourceSecondsSinceLastEventType(int state, uint eventType);
#else
    [StructLayout(LayoutKind.Sequential)]
    struct LastInput { public uint Size, Tick; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("kernel32.dll")] static extern uint GetTickCount();
#endif
}
