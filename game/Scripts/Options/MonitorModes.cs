using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Godot;

namespace OpenScctGame.Options;

/// <summary>The sizes a monitor reports it can show. Godot has no call for them; Windows does.</summary>
public static class MonitorModes
{
    private const int MaxModes = 4096;

    /// <summary>The modes of Godot's screen <paramref name="screen"/>; empty where the system does not tell.</summary>
    public static IReadOnlyCollection<(int Width, int Height)> Of(int screen)
    {
        var modes = new HashSet<(int, int)>();
        if (!OperatingSystem.IsWindows() || DisplayServer.GetName() == "headless") return modes;
        if (DeviceOf(screen) is not { } device) return modes;
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        for (int i = 0; i < MaxModes && EnumDisplaySettingsW(device, i, ref mode); i++)
        {
            modes.Add(((int)mode.PelsWidth, (int)mode.PelsHeight));
        }

        return modes;
    }

    /// <summary>The display device whose monitor is Godot's screen (Godot counts positions from the top left monitor).</summary>
    private static string? DeviceOf(int screen)
    {
        var monitors = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr handle, IntPtr _, IntPtr _, IntPtr _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(handle, ref info)) monitors.Add(info);
            return true;
        }, IntPtr.Zero);
        int left = int.MaxValue, top = int.MaxValue;
        foreach (MonitorInfo m in monitors)
        {
            left = Math.Min(left, m.Left);
            top = Math.Min(top, m.Top);
        }

        Vector2I at = DisplayServer.ScreenGetPosition(screen);
        foreach (MonitorInfo m in monitors)
        {
            if ((m.Left - left == at.X && m.Top - top == at.Y) || (m.Left == at.X && m.Top == at.Y)) return m.Device;
        }

        return null;
    }

    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public int Left, Top, Right, Bottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TtOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(string device, int mode, ref DevMode settings);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
}
