using System;
using System.IO;

namespace AemulusModManager.Utilities.Chd;

internal sealed class HuffmanTree {
    private readonly int _maxBits;
    private readonly int[] _lookup;

    private HuffmanTree(int maxBits, int[] lengths) {
        _maxBits = maxBits;
        _lookup = new int[1 << maxBits];
        var code = 0;
        for (var length = maxBits; length > 0; length--) {
            for (var value = 0; value < lengths.Length; value++)
                if (lengths[value] == length) Array.Fill(_lookup, value << 5 | length, code++ << maxBits - length, 1 << maxBits - length);
            code >>= 1;
        }
    }

    public int Read(BitReader bits) {
        var entry = _lookup[bits.Peek(_maxBits)];
        if (entry == 0) throw new InvalidDataException();
        bits.Skip(entry & 31);
        return entry >> 5;
    }

    public static HuffmanTree ReadMapTree(BitReader bits) {
        var lengths = new int[16];
        for (var i = 0; i < lengths.Length;) {
            var length = (int)bits.Read(4);
            var isRun = length == 1 && (length = (int)bits.Read(4)) != 1;
            for (var count = isRun ? bits.Read(4) + 3 : 1; count > 0; count--) lengths[i++] = length;
        }
        return new HuffmanTree(8, lengths);
    }

    public static HuffmanTree ReadByteTree(BitReader bits) {
        var small = new int[24];
        small[0] = (int)bits.Read(3);
        for (var i = (int)bits.Read(3) + 1; i < small.Length; i++) {
            var length = (int)bits.Read(3);
            if (length == 7) break;
            small[i] = length;
        }
        var tree = new HuffmanTree(6, small);
        var lengths = new int[256];
        for (int i = 0, last = 0; i < lengths.Length;) {
            var value = tree.Read(bits);
            if (value != 0) {
                lengths[i++] = last = value - 1;
                continue;
            }
            var count = bits.Read(3) + 2;
            if (count == 9) count += bits.Read(8);
            for (; count > 0 && i < lengths.Length; count--) lengths[i++] = last;
        }
        return new HuffmanTree(16, lengths);
    }
}
