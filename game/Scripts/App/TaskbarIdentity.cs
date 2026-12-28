using System;
using System.Runtime.InteropServices;
using Godot;

namespace OpenScctGame;

/// <summary>
/// Tells the Windows taskbar which program the game's window belongs to. Godot gives every window the ID
/// "Godot.OpenScct.0" and nothing that says what it is, so Windows drew its empty-window icon once it had seen that ID
/// on a build in another folder. The window gets an ID of its own with the icon, the name and the command that go with it.
/// </summary>
internal static class TaskbarIdentity
{
    private const string Id = "OpenSCCT.Game";

    /// <summary>The property set System.AppUserModel (propkey.h).</summary>
    private static readonly Guid s_appUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    private const uint RelaunchCommand = 2, RelaunchIcon = 3, RelaunchName = 4, ModelId = 5;

    /// <summary>Names the window. Anything that fails leaves the window as Godot made it.</summary>
    public static bool Apply(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!OperatingSystem.IsWindows()) return false;
        nint handle = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, window.GetWindowId());
        string exe = OS.GetExecutablePath().Replace('/', '\\');
        if (handle == 0 || exe.Length == 0) return false;
        try
        {
            Guid interfaceId = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(handle, ref interfaceId, out IPropertyStore store) < 0) return false;
            // The ID goes last: the taskbar reads the others when it changes.
            bool set = Set(store, RelaunchCommand, $"\"{exe}\"") && Set(store, RelaunchIcon, exe + ",0") &&
                Set(store, RelaunchName, "OpenSCCT") && Set(store, ModelId, Id) && store.Commit() >= 0;
            Marshal.ReleaseComObject(store);
            return set;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or EntryPointNotFoundException or DllNotFoundException or NotSupportedException)
        {
            GD.PushWarning($"The taskbar icon could not be set: {e.Message}");
            return false;
        }
    }

    private static bool Set(IPropertyStore store, uint property, string text)
    {
        var key = new PropertyKey { Set = s_appUserModel, Id = property };
        var value = new PropVariant { Type = 31, Text = Marshal.StringToCoTaskMemUni(text) }; // VT_LPWSTR
        try
        {
            return store.SetValue(ref key, ref value) >= 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(value.Text);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Set;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        public ushort Reserved1, Reserved2, Reserved3;
        public nint Text;
        public nint Unused;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, ref Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
}
