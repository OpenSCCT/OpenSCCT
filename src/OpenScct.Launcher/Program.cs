using System;
using System.Runtime.InteropServices;
using OpenScct.Launcher.UI;

namespace OpenScct.Launcher.App;

/// <summary>The launcher on Windows. The window and the logic are shared with Linux.</summary>
internal sealed partial class Program : LauncherStarter
{
    private const uint IconWarning = 0x30, SetForeground = 0x10000, AnyProcess = uint.MaxValue;

    [STAThread]
    private static int Main(string[] args) => new Program().Run(args);

    protected override LauncherPlatform Target => LauncherPlatform.WindowsX64;

    protected override void Tell(string message) => _ = MessageBox(0, message, "OpenSCCT Launcher", IconWarning | SetForeground);

    protected override string? RegisterLinks(string executable) => WebJoinRegistration.Register(executable);

    protected override bool IsLiveEditorBridge(int process) => EditorLiveBridge.IsLiveMcpProcess(process);

    protected override void GiveWay() => _ = AllowSetForegroundWindow(AnyProcess);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string title, uint type);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint process);
}
