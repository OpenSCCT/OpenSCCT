using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;

namespace OpenScct.Launcher.UI.Film;

/// <summary>
/// Reads an AV1 film (10 bits, 4:2:0, BT.709) from an IVF file and decodes it with dav1d, one frame at a time and without
/// an end: the first frame follows the last. Only the frames AV1 itself refers back to are kept.
/// </summary>
internal sealed unsafe partial class FilmDecoder : IDisposable
{
    private const int FileHeader = 32, FrameHeader = 12, MostBytes = 8 << 20, TryAgain = -11;

    /// <summary>dav1d 1.5's Dav1dSettings and Dav1dPicture are smaller than this.</summary>
    private const int StructBytes = 1024;

    private readonly Stream _stream;
    private readonly byte* _picture;
    private nint _decoder;
    private bool _has;

    public FilmDecoder(Stream stream)
    {
        _stream = stream;
        Span<byte> header = stackalloc byte[FileHeader];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual("DKIF"u8) || !header[8..12].SequenceEqual("AV01"u8)) throw new InvalidDataException("This is not an AV1 film.");
        (Width, Height) = (BinaryPrimitives.ReadUInt16LittleEndian(header[12..]), BinaryPrimitives.ReadUInt16LittleEndian(header[14..]));
        uint rate = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]), scale = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
        FramesPerSecond = rate / (double)scale;
        if (FramesPerSecond is not (>= 1 and <= 120) || Width is < 16 or > 4096 || Height is < 16 or > 4096) throw new InvalidDataException("The film's header makes no sense.");
        _picture = (byte*)NativeMemory.AllocZeroed(StructBytes);
        byte* settings = stackalloc byte[StructBytes];
        dav1d_default_settings(settings);
        // Two threads share the work inside a frame. One frame at a time, so none waits in the decoder.
        ((int*)settings)[0] = Math.Min(2, Environment.ProcessorCount);
        ((int*)settings)[1] = 1;
        int result = dav1d_open(out _decoder, settings);
        if (result != 0)
        {
            NativeMemory.Free(_picture);
            throw new NotSupportedException($"dav1d did not start ({result}).");
        }
    }

    public int Width { get; }

    public int Height { get; }

    public double FramesPerSecond { get; }

    /// <summary>The frame last decoded, from 0.</summary>
    public int Index { get; private set; } = -1;

    /// <summary>Makes <paramref name="frame"/> the next one. Decoding starts at the last full picture before it.</summary>
    public void Seek(int frame)
    {
        if (frame <= 0) return;
        (long at, int from) = (FileHeader, 0);
        Span<byte> head = stackalloc byte[FrameHeader + 3];
        _stream.Position = FileHeader;
        for (int i = 0; i <= frame && _stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length; i++)
        {
            long start = _stream.Position - head.Length;
            // A frame that stands alone opens with a sequence header (type 1) after the two bytes of its delimiter.
            if (((head[FrameHeader + 2] >> 3) & 15) == 1) (at, from) = (start, i);
            _stream.Position = start + FrameHeader + BinaryPrimitives.ReadUInt32LittleEndian(head);
        }

        _stream.Position = at;
        Index = from - 1;
        while (Index < frame - 1) Next();
    }

    /// <summary>Decodes the next frame.</summary>
    public void Next()
    {
        Release();
        bool ended = false;
        while (true)
        {
            int result = dav1d_get_picture(_decoder, _picture);
            if (result == 0) break;
            if (result != TryAgain) throw new InvalidDataException($"The film is damaged ({result}).");
            if (!Feed())
            {
                // The end twice without a picture between: there is nothing in this file.
                if (ended) throw new InvalidDataException("The film has no frames.");
                ended = true;
                _stream.Position = FileHeader;
                Index = -1;
            }
        }

        _has = true;
        Index++;
        if (Field<int>(56) != Width || Field<int>(60) != Height || Field<int>(64) != 1 || Field<int>(68) != 10) throw new InvalidDataException("The film is not 10-bit 4:2:0, or changes its size.");
    }

    /// <summary>Draws the frame last decoded as BGRA.</summary>
    public void Draw(nint target, int rowBytes)
    {
        if (!_has) throw new InvalidOperationException("No frame is decoded.");
        FilmColour.Draw((ushort*)Field<nint>(16), (ushort*)Field<nint>(24), (ushort*)Field<nint>(32), (int)Field<nint>(40), (int)Field<nint>(48), (uint*)target, rowBytes, Width, Height);
    }

    public void Dispose()
    {
        if (_decoder == 0) return;
        Release();
        dav1d_close(ref _decoder);
        _decoder = 0;
        NativeMemory.Free(_picture);
    }

    /// <summary>A field of dav1d's picture: data[3] at 16, stride[2] at 40, then width, height, layout and bits.</summary>
    private T Field<T>(int offset) where T : unmanaged => *(T*)(_picture + offset);

    private void Release()
    {
        if (_has) dav1d_picture_unref(_picture);
        _has = false;
    }

    /// <summary>Gives the decoder one more frame's bytes. False at the end of the film.</summary>
    private bool Feed()
    {
        Span<byte> head = stackalloc byte[FrameHeader];
        if (_stream.ReadAtLeast(head, FrameHeader, throwOnEndOfStream: false) < FrameHeader) return false;
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (size is 0 or > MostBytes) throw new InvalidDataException("A frame's size makes no sense.");
        byte* data = stackalloc byte[StructBytes];
        new Span<byte>(data, StructBytes).Clear();
        byte* bytes = dav1d_data_create(data, size);
        if (bytes is null) throw new OutOfMemoryException();
        try
        {
            _stream.ReadExactly(new Span<byte>(bytes, (int)size));
            int result = dav1d_send_data(_decoder, data);
            if (result != 0) throw new InvalidDataException($"The film is damaged ({result}).");
        }
        finally
        {
            // Empty once the decoder has taken it.
            dav1d_data_unref(data);
        }

        return true;
    }

    [LibraryImport("dav1d")]
    private static partial void dav1d_default_settings(byte* settings);

    [LibraryImport("dav1d")]
    private static partial int dav1d_open(out nint decoder, byte* settings);

    [LibraryImport("dav1d")]
    private static partial void dav1d_close(ref nint decoder);

    [LibraryImport("dav1d")]
    private static partial byte* dav1d_data_create(byte* data, nuint size);

    [LibraryImport("dav1d")]
    private static partial void dav1d_data_unref(byte* data);

    [LibraryImport("dav1d")]
    private static partial int dav1d_send_data(nint decoder, byte* data);

    [LibraryImport("dav1d")]
    private static partial int dav1d_get_picture(nint decoder, byte* picture);

    [LibraryImport("dav1d")]
    private static partial void dav1d_picture_unref(byte* picture);
}
