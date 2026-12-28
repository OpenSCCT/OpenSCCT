using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace OpenScct.Net;

/// <summary>The packet ciphers. A client offers what its machine has, the server picks; every machine has AES-GCM.</summary>
[Flags]
internal enum CipherSuites : byte
{
    None = 0,
    AesGcm = 1,
    ChaChaPoly = 2,
}

/// <summary>
/// The key agreement of a connection: the NX pattern of the Noise framework over P-256, SHA-256 and the picked cipher
/// (spec/net/secure-transport.md). Both sides use a new key for every connection. The server's lasting key travels
/// encrypted and takes part in the agreement, so only its owner can finish it. Everything either side said is in the
/// transcript hash, which the server's answer is sealed with: a changed byte makes the answer invalid.
/// </summary>
internal sealed class SecureHandshake : IDisposable
{
    public const byte Version = 1;

    public const int PublicKeyBytes = 64;

    private const int TagBytes = 16;

    /// <summary>The client's part of the transcript: version, offered ciphers, its link id and its key.</summary>
    public const int HelloCoreBytes = 1 + 1 + 2 + PublicKeyBytes;

    /// <summary>The server's answer: version, picked cipher, its key, its sealed lasting key and its sealed link id.</summary>
    public const int AnswerBytes = 2 + PublicKeyBytes + PublicKeyBytes + TagBytes + 2 + TagBytes;

    public static CipherSuites Supported { get; } =
        (AesGcm.IsSupported ? CipherSuites.AesGcm : 0) | (ChaCha20Poly1305.IsSupported ? CipherSuites.ChaChaPoly : 0);

    private readonly ECDiffieHellman _ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    private readonly CipherSuites _offered;

    /// <summary>A client's side of one connection. The hello can be sent as often as needed, over any number of paths.</summary>
    public SecureHandshake(ushort linkId, CipherSuites offered)
    {
        _offered = offered;
        HelloCore = new byte[HelloCoreBytes];
        HelloCore[0] = Version;
        HelloCore[1] = (byte)offered;
        BinaryPrimitives.WriteUInt16LittleEndian(HelloCore.AsSpan(2), linkId);
        WritePublicKey(_ephemeral, HelloCore.AsSpan(4));
    }

    public byte[] HelloCore { get; }

    /// <summary>What a finished handshake gives a side: its two packet ciphers and the other side's link id.</summary>
    public sealed record Keys(PacketCipher Send, PacketCipher Receive, ushort RemoteLinkId, string HostFingerprint, CipherSuites Suite);

    /// <summary>
    /// The server's side: takes the client's <paramref name="helloCore"/> and writes the answer. False when the hello
    /// makes no sense (no cipher in common, a key that is no point of the curve).
    /// </summary>
    public static bool TryAnswer(HostIdentity identity, ReadOnlySpan<byte> helloCore, ushort linkId, CipherSuites supported, Span<byte> answer,
        [NotNullWhen(true)] out Keys? keys)
    {
        keys = null;
        CipherSuites common = (CipherSuites)helloCore[1] & supported;
        CipherSuites suite = (common & CipherSuites.ChaChaPoly) != 0 ? CipherSuites.ChaChaPoly : common & CipherSuites.AesGcm;
        if (helloCore[0] != Version || suite == 0)
        {
            return false;
        }

        try
        {
            using ECDiffieHellman theirs = ReadPublicKey(helloCore[4..]);
            using ECDiffieHellmanPublicKey client = theirs.PublicKey;
            using ECDiffieHellman ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var state = new Symmetric(helloCore);
            answer[0] = Version;
            answer[1] = (byte)suite;
            WritePublicKey(ephemeral, answer[2..]);
            state.MixHash(answer[..(2 + PublicKeyBytes)]);
            Span<byte> secret = stackalloc byte[32];
            Agree(ephemeral, client, secret);
            state.MixKey(secret);
            int at = 2 + PublicKeyBytes;
            state.Seal(suite, identity.PublicKey, answer.Slice(at, PublicKeyBytes + TagBytes));
            at += PublicKeyBytes + TagBytes;
            identity.Agree(client, secret);
            state.MixKey(secret);
            CryptographicOperations.ZeroMemory(secret);
            Span<byte> id = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(id, linkId);
            state.Seal(suite, id, answer.Slice(at, 2 + TagBytes));
            (PacketCipher fromClient, PacketCipher fromServer) = state.Split(suite);
            keys = new Keys(fromServer, fromClient, BinaryPrimitives.ReadUInt16LittleEndian(helloCore[2..]), identity.Fingerprint, suite);
            return true;
        }
        catch (Exception e) when (IsBadInput(e))
        {
            return false;
        }
    }

    /// <summary>The client's side: takes the server's answer. False when it was changed on the way, made up, or meant for another hello.</summary>
    public bool TryFinish(ReadOnlySpan<byte> answer, [NotNullWhen(true)] out Keys? keys)
    {
        keys = null;
        var suite = (CipherSuites)answer[1];
        if (answer.Length != AnswerBytes || answer[0] != Version || suite is not (CipherSuites.AesGcm or CipherSuites.ChaChaPoly) || (suite & _offered) == 0)
        {
            return false;
        }

        try
        {
            var state = new Symmetric(HelloCore);
            state.MixHash(answer[..(2 + PublicKeyBytes)]);
            Span<byte> secret = stackalloc byte[32];
            using (ECDiffieHellman theirs = ReadPublicKey(answer[2..]))
            using (ECDiffieHellmanPublicKey ephemeral = theirs.PublicKey)
            {
                Agree(_ephemeral, ephemeral, secret);
            }

            state.MixKey(secret);
            int at = 2 + PublicKeyBytes;
            Span<byte> host = stackalloc byte[PublicKeyBytes];
            state.Open(suite, answer.Slice(at, PublicKeyBytes + TagBytes), host);
            at += PublicKeyBytes + TagBytes;
            using (ECDiffieHellman theirs = ReadPublicKey(host))
            using (ECDiffieHellmanPublicKey lasting = theirs.PublicKey)
            {
                Agree(_ephemeral, lasting, secret);
            }

            state.MixKey(secret);
            CryptographicOperations.ZeroMemory(secret);
            Span<byte> id = stackalloc byte[2];
            state.Open(suite, answer.Slice(at, 2 + TagBytes), id);
            (PacketCipher fromClient, PacketCipher fromServer) = state.Split(suite);
            keys = new Keys(fromClient, fromServer, BinaryPrimitives.ReadUInt16LittleEndian(id), HostIdentity.FingerprintOf(host), suite);
            return true;
        }
        catch (Exception e) when (IsBadInput(e))
        {
            return false;
        }
    }

    /// <summary>What the platforms throw for a key that is no point of the curve (Windows calls that an unsupported platform) and for a broken seal.</summary>
    private static bool IsBadInput(Exception e) => e is CryptographicException or PlatformNotSupportedException or ArgumentException;

    public void Dispose() => _ephemeral.Dispose();

    internal static void WritePublicKey(ECDiffieHellman key, Span<byte> destination)
    {
        ECPoint q = key.ExportParameters(includePrivateParameters: false).Q;
        q.X.CopyTo(destination);
        q.Y.CopyTo(destination[32..]);
    }

    private static ECDiffieHellman ReadPublicKey(ReadOnlySpan<byte> key) => ECDiffieHellman.Create(new ECParameters
    {
        Curve = ECCurve.NamedCurves.nistP256,
        Q = new ECPoint { X = key[..32].ToArray(), Y = key.Slice(32, 32).ToArray() },
    });

    internal static void Agree(ECDiffieHellman mine, ECDiffieHellmanPublicKey theirs, Span<byte> secret)
    {
        byte[] raw = mine.DeriveRawSecretAgreement(theirs);
        raw.CopyTo(secret);
        CryptographicOperations.ZeroMemory(raw);
    }

    /// <summary>Noise's symmetric state: the running transcript hash and the chaining key.</summary>
    private ref struct Symmetric
    {
        private static ReadOnlySpan<byte> Name => "OpenSCCT_NX_P256_AEAD_SHA256_1\0\0"u8;

        private readonly byte[] _hash;
        private readonly byte[] _chain;
        private readonly byte[] _key;

        public Symmetric(ReadOnlySpan<byte> helloCore)
        {
            _hash = Name.ToArray();
            _chain = Name.ToArray();
            _key = new byte[32];
            MixHash(helloCore);
        }

        public readonly void MixHash(ReadOnlySpan<byte> data)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(_hash);
            sha.AppendData(data);
            sha.GetHashAndReset(_hash);
        }

        public readonly void MixKey(ReadOnlySpan<byte> secret)
        {
            Span<byte> both = stackalloc byte[64];
            Expand(secret, both);
            both[..32].CopyTo(_chain);
            both[32..].CopyTo(_key);
            CryptographicOperations.ZeroMemory(both);
        }

        private readonly void Expand(ReadOnlySpan<byte> secret, Span<byte> both)
        {
            // HKDF written out as Noise does. The HKDF class refuses the empty secret of the last step where OpenSSL does the work (Linux).
            Span<byte> temp = stackalloc byte[32];
            HMACSHA256.HashData(_chain, secret, temp);
            Span<byte> block = stackalloc byte[33];
            block[32] = 1;
            HMACSHA256.HashData(temp, block[32..], both[..32]);
            both[..32].CopyTo(block);
            block[32] = 2;
            HMACSHA256.HashData(temp, block, both[32..]);
            CryptographicOperations.ZeroMemory(temp);
            CryptographicOperations.ZeroMemory(block);
        }

        /// <summary>Seals under the current key, whose nonce is always 0: each key of the handshake seals one message.</summary>
        public readonly void Seal(CipherSuites suite, ReadOnlySpan<byte> plain, Span<byte> sealedText)
        {
            using var cipher = new PacketCipher(suite, _key);
            cipher.Seal(0, _hash, plain, sealedText);
            MixHash(sealedText);
        }

        public readonly void Open(CipherSuites suite, ReadOnlySpan<byte> sealedText, Span<byte> plain)
        {
            using var cipher = new PacketCipher(suite, _key);
            if (!cipher.TryOpen(0, _hash, sealedText, plain))
            {
                throw new CryptographicException("The handshake was changed.");
            }

            MixHash(sealedText);
        }

        public readonly (PacketCipher FromClient, PacketCipher FromServer) Split(CipherSuites suite)
        {
            Span<byte> both = stackalloc byte[64];
            Expand([], both);
            var pair = (new PacketCipher(suite, both[..32]), new PacketCipher(suite, both[32..]));
            CryptographicOperations.ZeroMemory(both);
            CryptographicOperations.ZeroMemory(_chain);
            CryptographicOperations.ZeroMemory(_key);
            return pair;
        }
    }
}
