#if UNIX_TESTS && !MAC_TESTS
using RomRedux;
using Tmds.DBus.Protocol;

// Use a private, disposable D-Bus daemon. The command must never register
// desktop services on the host's session bus or talk to the real login manager.
static class IdleDesktopChecks
{
    sealed class Handler(string path, Action<MethodContext> answer) : IPathMethodHandler
    {
        public string Path => path;
        public bool HandlesChildPaths => false;
        public ValueTask HandleMethodAsync(MethodContext context)
        {
            try { answer(context); }
            catch (Exception e) { context.ReplyError("org.freedesktop.DBus.Error.Failed", e.Message); }
            return default;
        }
    }

    static int checks;
    static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
        checks++;
    }

    static void Method(MethodContext context, string iface, string name, string signature, ulong number)
    {
        if (context.Request.InterfaceAsString != iface || context.Request.MemberAsString != name)
            throw new InvalidOperationException("unexpected method");
        using var writer = context.CreateReplyWriter(signature);
        if (signature == "u") writer.WriteUInt32(checked((uint)number));
        else writer.WriteUInt64(number);
        context.Reply(writer.CreateMessage());
    }

    static void Property(MethodContext context, bool idle, ulong since)
    {
        if (context.Request.InterfaceAsString != "org.freedesktop.DBus.Properties" || context.Request.MemberAsString != "Get")
            throw new InvalidOperationException("unexpected property call");
        var reader = context.Request.GetBodyReader();
        if (reader.ReadString() != "org.freedesktop.login1.Session") throw new InvalidOperationException("session");
        using var writer = context.CreateReplyWriter("v");
        switch (reader.ReadString())
        {
            case "IdleHint": writer.WriteVariantBool(idle); break;
            case "IdleSinceHintMonotonic": writer.WriteVariantUInt64(since); break;
            default: throw new InvalidOperationException("unknown property");
        }
        context.Reply(writer.CreateMessage());
    }

    internal static async Task Run()
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        var temp = Directory.CreateTempSubdirectory("rr-idle-bus-");
        string address = "unix:path=" + Path.Combine(temp.FullName, "socket");
        if (address.IndexOfAny([',', ';', '%']) >= 0) throw new IOException("Use a plain path for the test bus.");
        using var daemon = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/dbus-daemon")
        {
            UseShellExecute = false, RedirectStandardOutput = true,
            ArgumentList = { "--session", "--nofork", "--print-address=1", "--address=" + address }
        }) ?? throw new IOException("Missing private bus");
        try
        {
            string? actual = await daemon.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15));
            if (actual == null || !actual.StartsWith(address + ",guid=", StringComparison.Ordinal))
                throw new IOException("Unexpected D-Bus address");
            Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", actual);
            Environment.SetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS", actual);
            Environment.SetEnvironmentVariable("XDG_SESSION_TYPE", "wayland");
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", "test-wayland");
            using var bus = new DBusConnection(actual);
            await bus.ConnectAsync();
            Check(await SessionIdle.ReadAsync() == null, "Wayland never falls back to Xwayland");
            bool idle = false;
            ulong since = 0;
            bus.AddMethodHandler(new Handler("/org/freedesktop/login1/session/self", ctx => Property(ctx, idle, since)));
            await bus.RequestNameAsync("org.freedesktop.login1");
            Check(await SessionIdle.ReadAsync() == TimeSpan.Zero, "logind active session");
            idle = true;
            Check(await SessionIdle.ReadAsync() == null, "missing monotonic timestamp");
            since = ulong.MaxValue;
            Check(await SessionIdle.ReadAsync() == null, "future monotonic timestamp");
            since = 1;
            Check(await SessionIdle.ReadAsync() > TimeSpan.Zero, "logind time since idle");
            uint seconds = 0;
            const string saver = "org.freedesktop.ScreenSaver";
            bus.AddMethodHandler(new Handler("/ScreenSaver", ctx => Method(ctx, saver, "GetSessionIdleTime", "u", seconds)));
            await bus.RequestNameAsync(saver);
            Check(await SessionIdle.ReadAsync() == TimeSpan.Zero, "recent desktop activity overrides an earlier login hint");
            seconds = 1800;
            Check(await SessionIdle.ReadAsync() == IdleSavings.Quiet, "screen saver reports seconds");
            ulong ms = 1799999;
            const string gnome = "org.gnome.Mutter.IdleMonitor";
            bus.AddMethodHandler(new Handler("/org/gnome/Mutter/IdleMonitor/Core",
                ctx => Method(ctx, gnome, "GetIdletime", "t", ms)));
            await bus.RequestNameAsync(gnome);
            Check(await SessionIdle.ReadAsync() == TimeSpan.FromMilliseconds(1799999), "Mutter reports milliseconds");
            ms = 1800000;
            Check(await SessionIdle.ReadAsync() == IdleSavings.Quiet, "Mutter threshold");
            ms = ulong.MaxValue;
            Check(await SessionIdle.ReadAsync() == null, "invalid idle duration");
            Console.WriteLine($"Private desktop bus passed. {checks} checks.");
        }
        finally
        {
            if (!daemon.HasExited) daemon.Kill();
            await daemon.WaitForExitAsync();
            File.Delete(Path.Combine(temp.FullName, "socket"));
            temp.Delete();
        }
    }
}
#endif
