using System;
using System.IO;
using System.Security.Cryptography;

namespace OpenScct.Net;

/// <summary>
/// The key a server proves itself with (docs/spec: spec/net/secure-transport.md). Its fingerprint travels through the
/// master, so a player who comes from the server list knows that nobody sits between him and the host. The key is
/// kept in a file, so a server keeps its fingerprint over restarts.
/// </summary>
public sealed class HostIdentity
{
    /// <summary>A fingerprint as text: the SHA-256 of the public key in lower-case hex.</summary>
    public const int FingerprintLength = 64;

    private static readonly object s_gate = new();
    private static HostIdentity? s_process;
    private static string? s_path;

    private readonly ECDiffieHellman _key;

    private HostIdentity(ECDiffieHellman key)
    {
        _key = key;
        PublicKey = new byte[SecureHandshake.PublicKeyBytes];
        SecureHandshake.WritePublicKey(key, PublicKey);
        Fingerprint = FingerprintOf(PublicKey);
    }

    /// <summary>The public key: the P-256 point's X and Y.</summary>
    internal byte[] PublicKey { get; }

    public string Fingerprint { get; }

    /// <summary>The identity of every server socket of this process, from the file <see cref="KeepIn"/> named if any.</summary>
    public static HostIdentity Process
    {
        get
        {
            lock (s_gate)
            {
                return s_process ??= s_path is { } path ? Load(path) : Create();
            }
        }
    }

    /// <summary>Where the game and the server program keep the key: one per user of the PC.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenSCCT", "host-key.pem");

    /// <summary>Names the file of this process's key. Call before the first server socket opens.</summary>
    public static void KeepIn(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        lock (s_gate)
        {
            if (s_path != path)
            {
                s_path = path;
                s_process = null;
            }
        }
    }

    /// <summary>A new key that nothing keeps.</summary>
    public static HostIdentity Create() => new(ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256));

    /// <summary>The key in <paramref name="path"/>, made on first use. A file that cannot be read or written costs the server its lasting fingerprint, not its start.</summary>
    public static HostIdentity Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                ECDiffieHellman key = ECDiffieHellman.Create();
                key.ImportFromPem(File.ReadAllText(path));
                return new HostIdentity(key);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            // Unreadable: a new key takes its place below.
        }

        HostIdentity made = Create();
        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
            }

            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using var file = new StreamWriter(path, options);
            file.Write(made._key.ExportPkcs8PrivateKeyPem());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        return made;
    }

    internal void Agree(ECDiffieHellmanPublicKey other, Span<byte> secret)
    {
        lock (_key)
        {
            SecureHandshake.Agree(_key, other, secret);
        }
    }

    internal static string FingerprintOf(ReadOnlySpan<byte> publicKey)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(publicKey, hash);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>True for a text of the form of a fingerprint.</summary>
    public static bool IsFingerprint(string? text)
    {
        if (text is not { Length: FingerprintLength })
        {
            return false;
        }

        foreach (char c in text)
        {
            if (!char.IsAsciiHexDigitLower(c))
            {
                return false;
            }
        }

        return true;
    }
}
