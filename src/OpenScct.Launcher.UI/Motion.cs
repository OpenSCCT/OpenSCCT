using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Threading;

namespace OpenScct.Launcher.UI;

/// <summary>Whether things may move. The system decides.</summary>
internal static class Motion
{
    private const uint GetClientAreaAnimation = 0x1042;

    public static bool Reduced { get; private set; }

    public static event Action? Changed;

    /// <summary>Set by the tool that takes the pictures, which must not depend on the system.</summary>
    public static bool? Forced
    {
        get;
        set { field = value; if (value is { } reduced) Set(reduced); }
    }

    /// <summary>Asks the system again. Linux answers later, since it has to ask the desktop.</summary>
    public static void Refresh()
    {
        if (Forced is not null) return;
        if (OperatingSystem.IsWindows())
        {
            int on = 1;
            if (SystemParametersInfo(GetClientAreaAnimation, 0, ref on, 0)) Set(on == 0);
        }
        else if (OperatingSystem.IsLinux())
        {
            _ = Task.Run(AskDesktop);
        }
    }

    private static void AskDesktop()
    {
        try
        {
            var start = new ProcessStartInfo("gsettings") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string part in new[] { "get", "org.gnome.desktop.interface", "enable-animations" }) start.ArgumentList.Add(part);
            using Process? process = Process.Start(start);
            if (process is null || !process.WaitForExit(2000)) return;
            bool reduced = process.StandardOutput.ReadToEnd().Trim() == "false";
            Dispatcher.UIThread.Post(() => Set(reduced));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            // No such desktop setting: things may move.
        }
    }

    private static void Set(bool reduced)
    {
        if (Reduced == reduced) return;
        Reduced = reduced;
        Changed?.Invoke();
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, ref int value, uint flags);
}

/// <summary>Moves one number to another over a short time. Jumps when the system asks for less movement.</summary>
internal sealed class Tween(Control owner, double start, double milliseconds, Action<double> apply)
{
    private static readonly SplineEasing Ease = new(0.2, 0.8, 0.2, 1);
    private double _from = start, _to = start;
    private TimeSpan? _begun;
    private bool _ticking;

    public double Value { get; private set; } = start;

    public double Target => _to;

    public void To(double target, bool jump = false)
    {
        if (target == _to && !jump) return;
        _from = Value;
        _to = target;
        _begun = null;
        TopLevel? top = TopLevel.GetTopLevel(owner);
        if (jump || Motion.Reduced || top is null || !owner.IsEffectivelyVisible)
        {
            Value = _from = target;
            apply(target);
            return;
        }

        if (_ticking) return;
        _ticking = true;
        top.RequestAnimationFrame(Tick);
    }

    private void Tick(TimeSpan now)
    {
        _ticking = false;
        if (Value == _to) return;
        _begun ??= now;
        double part = Math.Clamp((now - _begun.Value).TotalMilliseconds / milliseconds, 0, 1);
        Value = part >= 1 ? _to : _from + (_to - _from) * Ease.Ease(part);
        apply(Value);
        if (part >= 1) return;
        if (TopLevel.GetTopLevel(owner) is { } top)
        {
            _ticking = true;
            top.RequestAnimationFrame(Tick);
        }
        else
        {
            Value = _to;
            apply(Value);
        }
    }
}
