using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AemulusModManager.Utilities;

public static class PspEboot {
    private const int ProgramHeaderSize = 32;

    private readonly record struct Segment(uint Offset, uint Address, uint Size);

    public static int OpenFilesByName(string path) {
        var data = File.ReadAllBytes(path);
        if (!data.AsSpan().StartsWith("\u007fELF"u8)) return -1;

        uint Word(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        var headers = (int)Word(28);
        var segments = Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(44))).Select(index => headers + index * ProgramHeaderSize).Where(offset => Word(offset) == 1)
            .Select(offset => new Segment(Word(offset + 4), Word(offset + 8), Word(offset + 16))).ToList();
        var positions = FindStrings(data, segments, "disc0:/sce_lbn0x"u8);
        var names = FindStrings(data, segments, "disc0:/PSP_GAME/"u8);

        var count = 0;
        for (var offset = 0; offset + 8 <= data.Length; offset += 4) {
            if (!positions.Contains(Word(offset + 4)) || !names.Contains(Word(offset))) continue;
            data.AsSpan(offset, 4).CopyTo(data.AsSpan(offset + 4));
            count++;
        }
        if (count > 0) File.WriteAllBytes(path, data);
        return count;
    }

    private static HashSet<uint> FindStrings(byte[] data, List<Segment> segments, ReadOnlySpan<byte> start) {
        var addresses = new HashSet<uint>();
        for (var offset = 0; data.AsSpan(offset).IndexOf(start) is var next && next >= 0; offset++) {
            offset += next;
            foreach (var segment in segments.Where(segment => offset >= segment.Offset && offset < (long)segment.Offset + segment.Size))
                addresses.Add((uint)offset - segment.Offset + segment.Address);
        }
        return addresses;
    }
}
