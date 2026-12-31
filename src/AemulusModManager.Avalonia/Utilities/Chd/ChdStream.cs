using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SharpCompress.Compressors.LZMA;
using SharpCompress.Compressors.ZStandard;

namespace AemulusModManager.Utilities.Chd;

public sealed class ChdStream : Stream {
    private const int SectorSize = 2048, CdFrameSize = 2448, CdSectorSize = 2352, DescriptorSector = 16;
    private const int Uncompressed = 4, SameAs = 5, ShortRun = 7, LongRun = 8, SameAsLast = 9, SameAsNext = 10;

    private record struct Hunk(byte Type, long Offset, int Length, ushort Crc);

    private sealed class ChdException(string message, Exception? inner = null) : IOException(message, inner);

    private readonly FileStream _file;
    private readonly string[] _codecs;
    private readonly Hunk[] _hunks;
    private readonly byte[] _hunk;
    private readonly Decompressor _zstd = new();
    private readonly bool _isCd;
    private readonly int _dataOffset;
    private int _loaded = -1;

    public ChdStream(string path) {
        _file = File.OpenRead(path);
        try {
            var header = new byte[124];
            _file.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(12)) != 5) throw new ChdException("This CHD is too old. Make it again with a newer chdman");
            if (header.AsSpan(104, 20).ContainsAnyExcept((byte)0)) throw new ChdException("This CHD needs its parent CHD");
            _codecs = Enumerable.Range(0, 4).Select(i => Encoding.ASCII.GetString(header, 16 + i * 4, 4).TrimEnd('\0')).ToArray();
            var size = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(32));
            _hunk = new byte[BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(56))];
            _hunks = new Hunk[(size + _hunk.Length - 1) / _hunk.Length];
            _file.Position = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(40));
            ReadMap();
            _isCd = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(60)) == CdFrameSize;
            Length = _isCd ? size / CdFrameSize * SectorSize : size;
            if (!_isCd) return;
            Load(DescriptorSector * CdFrameSize / _hunk.Length);
            _dataOffset = _hunk.AsSpan(DescriptorSector * CdFrameSize % _hunk.Length, CdSectorSize).IndexOf("CD001"u8) - 1;
            if (_dataOffset < 0) throw new ChdException("This CHD isn't a data disc");
        }
        catch (Exception ex) {
            Dispose();
            if (IsDamage(ex)) throw Damaged(ex);
            throw;
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length { get; }
    public override long Position { get; set; }

    public static bool IsChd(string path) {
        using var file = File.OpenRead(path);
        var tag = new byte[8];
        return file.ReadAtLeast(tag, tag.Length, false) == tag.Length && tag.AsSpan().SequenceEqual("MComprHD"u8);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer) {
        var read = 0;
        while (read < buffer.Length && Position < Length) {
            var position = _isCd ? Position / SectorSize * CdFrameSize + _dataOffset + Position % SectorSize : Position;
            var count = (int)Math.Min(Math.Min(buffer.Length - read, Length - Position), _isCd ? SectorSize - Position % SectorSize : _hunk.Length - position % _hunk.Length);
            Load((int)(position / _hunk.Length));
            _hunk.AsSpan((int)(position % _hunk.Length), count).CopyTo(buffer[read..]);
            Position += count;
            read += count;
        }
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => Position + offset, _ => Length + offset };

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing) {
        _file.Dispose();
        _zstd.Dispose();
        base.Dispose(disposing);
    }

    private static ChdException Damaged(Exception? inner = null) => new("This CHD is damaged", inner);

    private static bool IsDamage(Exception ex) => ex is not IOException or EndOfStreamException;

    private void ReadMap() {
        if (_codecs[0] == "") {
            var offsets = new byte[_hunks.Length * 4];
            _file.ReadExactly(offsets);
            for (var i = 0; i < _hunks.Length; i++) _hunks[i] = new Hunk(Uncompressed, (long)BinaryPrimitives.ReadUInt32BigEndian(offsets.AsSpan(i * 4)) * _hunk.Length, _hunk.Length, 0);
            return;
        }
        var header = new byte[16];
        _file.ReadExactly(header);
        var map = new byte[BinaryPrimitives.ReadInt32BigEndian(header)];
        _file.ReadExactly(map);
        var bits = new BitReader(map);
        var tree = HuffmanTree.ReadMapTree(bits);
        for (int i = 0, repeats = 0, last = 0; i < _hunks.Length; i++) {
            if (repeats > 0) repeats--;
            else if (tree.Read(bits) is var type && type == ShortRun) repeats = 2 + tree.Read(bits);
            else if (type == LongRun) repeats = 18 + (tree.Read(bits) << 4) + tree.Read(bits);
            else last = type;
            _hunks[i].Type = (byte)last;
        }
        var offset = (long)(BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(2)) & 0xFFFFFFFFFFFF);
        long same = 0;
        for (var i = 0; i < _hunks.Length; i++) {
            var type = _hunks[i].Type;
            if (type <= Uncompressed) {
                var length = type == Uncompressed ? _hunk.Length : (int)bits.Read(header[12]);
                _hunks[i] = new Hunk(type, offset, length, (ushort)bits.Read(16));
                offset += length;
            }
            else if (type is SameAs or SameAsLast or SameAsNext) {
                same = type == SameAs ? bits.Read(header[13]) : type == SameAsNext ? same + 1 : same;
                _hunks[i] = same < i ? _hunks[same] : throw Damaged();
            }
            else throw new ChdException("This CHD needs its parent CHD");
        }
    }

    private void Load(int index) {
        if (index == _loaded) return;
        _loaded = -1;
        var hunk = _hunks[index];
        try {
            if (hunk.Offset == 0) Array.Clear(_hunk);
            else {
                var data = hunk.Type == Uncompressed ? _hunk : new byte[hunk.Length];
                _file.Position = hunk.Offset;
                _file.ReadExactly(data);
                if (hunk.Type != Uncompressed) Decode(_codecs[hunk.Type], data);
                if (_codecs[0] != "" && !_codecs[0].StartsWith("cd") && Crc16(_hunk) != hunk.Crc) throw Damaged();
            }
        }
        catch (Exception ex) when (IsDamage(ex)) {
            throw Damaged(ex);
        }
        _loaded = index;
    }

    private void Decode(string codec, byte[] data) {
        if (!codec.StartsWith("cd")) {
            Decode(codec, data, 0, data.Length, _hunk);
            return;
        }
        var frames = _hunk.Length / CdFrameSize;
        var sectors = new byte[frames * CdSectorSize];
        if (codec == "cdfl") FlacDecoder.Decode(data, 0, sectors, true);
        else {
            var start = (frames + 7) / 8;
            var length = _hunk.Length < 65536 ? BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(start)) : data[start] << 16 | data[start + 1] << 8 | data[start + 2];
            Decode(codec switch { "cdlz" => "lzma", "cdzl" => "zlib", "cdzs" => "zstd", _ => codec }, data, start + (_hunk.Length < 65536 ? 2 : 3), length, sectors);
        }
        for (var i = 0; i < frames; i++) sectors.AsSpan(i * CdSectorSize, CdSectorSize).CopyTo(_hunk.AsSpan(i * CdFrameSize));
    }

    private void Decode(string codec, byte[] data, int start, int length, byte[] output) {
        switch (codec) {
            case "zlib":
                using (var deflate = new DeflateStream(new MemoryStream(data, start, length), CompressionMode.Decompress)) deflate.ReadExactly(output);
                break;
            case "lzma":
                using (var lzma = LzmaStream.Create([0x5D, .. BitConverter.GetBytes(output.Length)], new MemoryStream(data, start, length), length, output.Length, false)) lzma.ReadExactly(output);
                break;
            case "zstd":
                if (_zstd.Unwrap(data.AsSpan(start, length), output) != output.Length) throw Damaged();
                break;
            case "huff":
                var bits = new BitReader(data, start);
                var tree = HuffmanTree.ReadByteTree(bits);
                for (var i = 0; i < output.Length; i++) output[i] = (byte)tree.Read(bits);
                break;
            case "flac":
                FlacDecoder.Decode(data, start + 1, output, data[start] == 'B');
                break;
            default:
                throw new ChdException($"CHDs with {codec} compression aren't supported");
        }
    }

    private static ushort Crc16(byte[] data) {
        var crc = 0xFFFF;
        foreach (var value in data) crc = (crc << 8 ^ CrcTable[crc >> 8 & 0xFF ^ value]) & 0xFFFF;
        return (ushort)crc;
    }

    private static readonly ushort[] CrcTable = Enumerable.Range(0, 256).Select(value => {
        var crc = value << 8;
        for (var i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? crc << 1 ^ 0x1021 : crc << 1;
        return (ushort)crc;
    }).ToArray();
}
