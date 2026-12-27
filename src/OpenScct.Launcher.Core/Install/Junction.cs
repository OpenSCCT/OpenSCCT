using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OpenScct.Launcher.Install;

/// <summary>NTFS junctions: folder links that, unlike symbolic links, any user may create.</summary>
[SupportedOSPlatform("windows")]
internal static class Junction
{
    private const uint GenericWrite = 0x40000000;
    private const uint OpenExisting = 3;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;
    private const uint SetReparsePoint = 0x000900A4;
    private const uint MountPointTag = 0xA0000003;

    /// <summary>Makes the new folder <paramref name="link"/> lead to <paramref name="target"/>. Throws <see cref="IOException"/> when it cannot.</summary>
    public static void Create(string link, string target)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        byte[] substitute = Encoding.Unicode.GetBytes(@"\??\" + full);
        byte[] shown = Encoding.Unicode.GetBytes(full);

        // REPARSE_DATA_BUFFER for a mount point: an 8 byte header, four 16-bit offsets and lengths, two ended strings.
        using var stream = new MemoryStream();
        using (var data = new BinaryWriter(stream, Encoding.Unicode, leaveOpen: true))
        {
            data.Write(MountPointTag);
            data.Write(checked((ushort)(8 + substitute.Length + 2 + shown.Length + 2)));
            data.Write((ushort)0);
            data.Write((ushort)0);
            data.Write((ushort)substitute.Length);
            data.Write((ushort)(substitute.Length + 2));
            data.Write((ushort)shown.Length);
            data.Write(substitute);
            data.Write((ushort)0);
            data.Write(shown);
            data.Write((ushort)0);
        }

        byte[] buffer = stream.ToArray();
        Directory.CreateDirectory(link);
        int error;
        using (SafeFileHandle handle = CreateFile(link, GenericWrite, 0, 0, OpenExisting, OpenReparsePoint | BackupSemantics, 0))
        {
            if (!handle.IsInvalid && DeviceIoControl(handle, SetReparsePoint, buffer, buffer.Length, 0, 0, out _, 0))
            {
                return;
            }

            error = Marshal.GetLastPInvokeError();
        }

        Directory.Delete(link);
        throw new IOException($"Could not link '{link}' to '{full}': {new Win32Exception(error).Message}");
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, nint output, int outputSize, out int returned, nint overlapped);
}
