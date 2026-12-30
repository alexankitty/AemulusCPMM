using System;
using System.IO;
using System.Security.Cryptography;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class RebuiltIrx {
    private static string StoreDir => Path.Combine(AppPaths.DataDir, "RebuiltIrx");

    private static string PathFor(string original) {
        using var stream = File.OpenRead(original);
        return Path.Combine(StoreDir, $"{Convert.ToHexString(SHA256.HashData(stream))}{Path.GetExtension(original).ToLowerInvariant()}");
    }

    public static string? Find(string original) => Directory.Exists(StoreDir) && PathFor(original) is var path && File.Exists(path) ? path : null;

    public static void Add(string original, string rebuilt) {
        Directory.CreateDirectory(StoreDir);
        var path = PathFor(original);
        File.Copy(rebuilt, $"{path}.new", true);
        File.Move($"{path}.new", path, true);
    }

    public static void Remove(string original) {
        if (Find(original) is { } path) File.Delete(path);
    }
}
