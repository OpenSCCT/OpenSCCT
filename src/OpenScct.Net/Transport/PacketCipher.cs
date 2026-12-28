using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace OpenScct.Net;

/// <summary>One direction's packet cipher: ChaCha20-Poly1305, or AES-256-GCM where a machine lacks it (Windows 10). Not for two threads at once.</summary>
internal sealed class PacketCipher : IDisposable
{
    public const int TagBytes = 16;

    private readonly ChaCha20Poly1305? _chacha;
    private readonly AesGcm? _aes;

    public PacketCipher(CipherSuites suite, ReadOnlySpan<byte> key)
    {
        if (suite == CipherSuites.ChaChaPoly)
        {
            _chacha = new ChaCha20Poly1305(key);
        }
        else
        {
            _aes = new AesGcm(key, TagBytes);
        }
    }

    /// <summary>Writes the ciphertext and its tag. A counter is used once under a key.</summary>
    public void Seal(ulong counter, ReadOnlySpan<byte> header, ReadOnlySpan<byte> plain, Span<byte> sealedText)
    {
        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], counter);
        Span<byte> text = sealedText[..plain.Length];
        Span<byte> tag = sealedText.Slice(plain.Length, TagBytes);
        if (_chacha is not null)
        {
            _chacha.Encrypt(nonce, plain, text, tag, header);
        }
        else
        {
            _aes!.Encrypt(nonce, plain, text, tag, header);
        }
    }

    /// <summary>False when the packet, its header or its counter is not what the other side sealed.</summary>
    public bool TryOpen(ulong counter, ReadOnlySpan<byte> header, ReadOnlySpan<byte> sealedText, Span<byte> plain)
    {
        int length = sealedText.Length - TagBytes;
        if (length < 0)
        {
            return false;
        }

        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], counter);
        try
        {
            if (_chacha is not null)
            {
                _chacha.Decrypt(nonce, sealedText[..length], sealedText[length..], plain[..length], header);
            }
            else
            {
                _aes!.Decrypt(nonce, sealedText[..length], sealedText[length..], plain[..length], header);
            }

            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _chacha?.Dispose();
        _aes?.Dispose();
    }
}

/// <summary>
/// Which packet counters arrived: each counts once, in any order, as long as it is at most <see cref="Size"/> behind
/// the newest (half a minute of a busy connection).
/// </summary>
internal sealed class ReplayWindow
{
    public const int Size = 2048;

    /// <summary>One word more than the window, so a word can be cleared before the window reaches it.</summary>
    private const int Words = Size / 64 + 1;

    private readonly ulong[] _seen = new ulong[Words];
    private ulong _newest;

    /// <summary>The full counter whose low 16 bits a packet carries: the one nearest to the newest.</summary>
    public ulong Expand(ushort low)
    {
        long distance = (short)(ushort)(low - (ushort)_newest);
        long counter = (long)_newest + distance;
        return (ulong)(counter < 0 ? counter + 0x10000 : counter);
    }

    /// <summary>False when the counter arrived before or is too old to tell.</summary>
    public bool IsNew(ulong counter) => counter > _newest || (_newest - counter < Size && (_seen[counter / 64 % Words] & (1UL << (int)(counter % 64))) == 0);

    /// <summary>Marks a counter whose packet proved genuine.</summary>
    public void Mark(ulong counter)
    {
        if (counter > _newest)
        {
            ulong word = _newest / 64;
            ulong last = counter / 64;
            for (ulong n = Math.Min(last - word, Words), i = 0; i < n; i++)
            {
                _seen[(last - i) % Words] = 0;
            }

            _newest = counter;
        }

        _seen[counter / 64 % Words] |= 1UL << (int)(counter % 64);
    }
}
