using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;

namespace AemulusModManager.Utilities.Chd;

internal sealed class BitReader(byte[] data, int start = 0) {
    private long _position = start * 8L;

    public uint Peek(int count) {
        var index = (int)(_position >> 3);
        if (index > data.Length) throw new EndOfStreamException();
        ulong bits = 0;
        if (index + 8 <= data.Length) bits = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(index));
        else for (var i = 0; i < 8; i++) bits = bits << 8 | (index + i < data.Length ? data[index + i] : (byte)0);
        return count == 0 ? 0 : (uint)(bits << (int)(_position & 7) >> 64 - count);
    }

    public uint Read(int count) {
        var value = Peek(count);
        _position += count;
        return value;
    }

    public int ReadSigned(int count) => count == 0 ? 0 : (int)(Read(count) << 32 - count) >> 32 - count;

    public int ReadZeros() {
        var zeros = 0;
        while (Peek(32) == 0) {
            zeros += 32;
            _position += 32;
        }
        var last = BitOperations.LeadingZeroCount(Peek(32));
        _position += last + 1;
        return zeros + last;
    }

    public void Skip(int count) => _position += count;

    public void AlignToByte() => _position = _position + 7 & ~7L;
}
