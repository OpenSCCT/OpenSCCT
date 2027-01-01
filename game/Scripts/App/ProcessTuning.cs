using System;
using System.Runtime.InteropServices;
using Godot;

namespace OpenScctGame;

/// <summary>
/// Reloaded's process switches (rl:gfx.system): <c>--priority=</c>, <c>--affinity=</c> and <c>throttle_stop</c>. The
/// last one keeps Windows from slowing the game down when its window is not in front.
/// </summary>
public static class ProcessTuning
{
    /// <summary>Applies the priority and affinity asked for; a value that cannot be read is reported and ignored.</summary>
    public static void Apply(string? priority, string? affinity) =>
        OpenScct.Server.ProcessOptions.Apply(priority, affinity, done => GD.Print("SVM_SYSTEM " + done), problem => GD.PushWarning(problem));


    /// <summary>Turns execution speed throttling off. Windows 10 and later only.</summary>
    public static void StopPowerThrottling()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299))
        {
            return;
        }

        var state = new PowerThrottlingState { Version = PowerThrottlingCurrentVersion, ControlMask = PowerThrottlingExecutionSpeed, StateMask = 0 };
        if (!SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>()))
        {
            GD.PushWarning($"Could not turn power throttling off (error {Marshal.GetLastPInvokeError()}).");
        }
        else
        {
            GD.Print("SVM_SYSTEM power throttling off");
        }
    }

    private const int ProcessPowerThrottling = 4;
    private const uint PowerThrottlingCurrentVersion = 1;
    private const uint PowerThrottlingExecutionSpeed = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass, ref PowerThrottlingState information, uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
}
