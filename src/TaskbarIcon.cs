using System.Runtime.InteropServices;

namespace RomRedux;

/// <summary>
/// Tells the taskbar where a window's icon is. Windows otherwise asks the window itself, and shows a blank button
/// when the window is too busy starting to answer in time.
/// </summary>
static class TaskbarIcon
{
    public const string Id = "RomRedux.App";

    /// <summary>Called again by itself whenever Windows makes the window anew.</summary>
    public static void Bind(Form window)
    {
        window.HandleCreated += (_, _) => Describe(window.Handle, Environment.ProcessPath);
        // Windows asks for these to be taken back before the window goes.
        window.HandleDestroyed += (_, _) => Describe(window.Handle, null);
        // Once the window has time to answer, the button is told again.
        window.Shown += (_, _) => window.BeginInvoke(() =>
        {
            Icon? icon = window.Icon;
            window.Icon = null;
            window.Icon = icon;
        });
    }

    static void Describe(IntPtr window, string? exe)
    {
        Guid wanted = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref wanted, out IPropertyStore? store) != 0 || store == null) return;
        try
        {
            Set(store, 2, exe == null ? null : $"\"{exe}\"");
            Set(store, 3, exe == null ? null : exe + ",0");
            Set(store, 4, exe == null ? null : "RomRedux");
            Set(store, 5, exe == null ? null : Id); // last: it puts the others into effect
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    static void Set(IPropertyStore store, int number, string? text)
    {
        var key = new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Number = number };
        var value = new Value();
        if (text != null) (value.Type, value.Text) = (31, Marshal.StringToCoTaskMemUni(text)); // VT_LPWSTR
        try { _ = store.SetValue(ref key, ref value); }
        finally { Marshal.FreeCoTaskMem(value.Text); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct Key { public Guid Format; public int Number; }

    [StructLayout(LayoutKind.Sequential)]
    struct Value { public ushort Type, A, B, C; public IntPtr Text, Rest; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out Key key);
        [PreserveSig] int GetValue(ref Key key, out Value value);
        [PreserveSig] int SetValue(ref Key key, ref Value value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll")]
    static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid wanted, out IPropertyStore? store);

    /// <summary>What Windows has been told, for the tests.</summary>
    internal static string? Read(IntPtr window, int number)
    {
        Guid wanted = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref wanted, out IPropertyStore? store) != 0 || store == null) return null;
        try
        {
            var key = new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Number = number };
            if (store.GetValue(ref key, out Value value) != 0) return null;
            string? text = value.Type == 31 ? Marshal.PtrToStringUni(value.Text) : null;
            if (value.Type == 31) Marshal.FreeCoTaskMem(value.Text);
            return text;
        }
        finally { Marshal.ReleaseComObject(store); }
    }
}
