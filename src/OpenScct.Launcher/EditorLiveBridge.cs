using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace OpenScct.Launcher.App;

internal static partial class EditorLiveBridge
{
    private const uint QueryLimitedInformation = 0x1000;
    private const int CommandLineInformation = 60;

    // The live MCP bridge forwards requests to the editor process and never opens the content packs itself. If the
    // command line is not available, the program counts as using shared content.
    internal static bool IsLiveMcpProcess(int pid) => CommandLine(pid) is { } line && LiveMcpCommand().IsMatch(line);

    /// <summary>The command line another process was started with, or null.</summary>
    internal static unsafe string? CommandLine(int pid)
    {
        nint process = OpenProcess(QueryLimitedInformation, false, pid);
        if (process == 0) return null;
        try
        {
            // The answer is a UNICODE_STRING followed by its text. A command line has at most 32,767 characters.
            byte[] answer = new byte[70_000];
            fixed (byte* start = answer)
            {
                if (NtQueryInformationProcess(process, CommandLineInformation, start, answer.Length, out _) != 0) return null;
                int bytes = *(ushort*)start;
                byte* text = *(byte**)(start + sizeof(nint));
                return text < start || text + bytes > start + answer.Length ? null : new string((char*)text, 0, bytes / sizeof(char));
            }
        }
        finally { CloseHandle(process); }
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int process);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQueryInformationProcess(nint process, int what, byte* answer, int size, out int used);

    [GeneratedRegex("""^(?:"[^"]+"|[^ \t]+)[ \t]+mcp[ \t]+--live(?:[ \t]+--pid[ \t]+[0-9]+)?[ \t]*$""")]
    private static partial Regex LiveMcpCommand();
}
