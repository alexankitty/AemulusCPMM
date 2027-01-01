using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AemulusModManager.Utilities;

public static class Ps3Disk {
    private const string FileName = "IMAGE.DAT";
    private const string SavedName = "overlay.vfs";
    private const int ZoneSize = 8192;
    private const int SuperBlock = 4 << 20;
    private const int InodeSize = 1024;
    private const uint InodeMagic = 0x53454744;
    private const uint MaxSavedSize = 64 << 20;

    public static string PathFor(string isoPath) => Path.Combine(Path.GetDirectoryName(isoPath)!, FileName);

    public static string FindProblem(string isoPath) => PathFor(isoPath) is var path && Directory.Exists(path) ? $"{path} isn't a file" : File.Exists(path) && !IsBuild(path) ? $"{path} is another file" : "";

    private static bool IsBuild(string path) {
        using var disk = File.OpenRead(path);
        if (disk.Length < 1 << 30) return false;
        var header = Read(disk, disk.Length / 2, InodeSize);
        return Encoding.ASCII.GetString(header, 4, 3) == "APA" && Encoding.ASCII.GetString(header, 16, 5) == "mods\0";
    }

    public static void KeepSaved(string isoPath, string modsDir) {
        if (!File.Exists(PathFor(isoPath))) return;
        using var disk = File.OpenRead(PathFor(isoPath));
        var root = ReadNumber(Read(disk, disk.Length / 2 + SuperBlock, 512), 32);
        if (FindIn(disk, root, null) is not { } game || FindIn(disk, game, SavedName) is not { } saved) return;
        File.WriteAllBytes(Path.Combine(modsDir, SavedName), ReadFile(disk, saved));
        ParallelLogger.Log($"[INFO] Kept what mods saved in {PathFor(isoPath)}");
    }

    private static uint? FindIn(FileStream disk, uint folder, string? name) {
        var entries = ReadFile(disk, folder);
        for (var offset = 0; offset + 8 <= entries.Length;) {
            var entry = Encoding.UTF8.GetString(entries, offset + 8, entries[offset + 5]);
            if (name == null ? entry is not ("" or "." or "..") : entry == name) return ReadNumber(entries, offset);
            var size = BinaryPrimitives.ReadUInt16LittleEndian(entries.AsSpan(offset + 6)) & 0xFFF;
            if (size == 0) break;
            offset += size;
        }
        return null;
    }

    private static byte[] ReadFile(FileStream disk, uint zone) {
        var inode = Read(disk, PlaceOf(disk, zone), InodeSize);
        var size = ReadNumber(inode, 984);
        if (ReadNumber(inode, 4) != InodeMagic || size > MaxSavedSize) throw new IOException($"{disk.Name} is damaged");
        var parts = Enumerable.Range(1, (int)ReadNumber(inode, 996) - 1).SelectMany(part => Read(disk, PlaceOf(disk, ReadNumber(inode, 40 + 8 * part)), (int)(ReadNumber(inode, 44 + 8 * part) >> 16) * ZoneSize));
        return parts.Take((int)size).ToArray();
    }

    private static long PlaceOf(FileStream disk, uint zone) => disk.Length / 2 + (long)zone * ZoneSize;

    private static byte[] Read(FileStream disk, long position, int count) {
        var data = new byte[count];
        disk.Position = position;
        disk.ReadExactly(data);
        return data;
    }

    private static uint ReadNumber(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
}
