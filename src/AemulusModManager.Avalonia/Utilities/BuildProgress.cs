using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AemulusModManager.Utilities;

public static class BuildProgress {
    public const long FileWork = 200_000;
    public const long ToolWork = 50_000_000;
    public const long ScriptWork = 500_000_000;
    private const long LargeFile = 32_000_000;
    private const int BufferSize = 1 << 20;

    private static readonly object _lock = new();
    private static List<(string Step, long Work)> _plan = [];
    private static double _start;
    private static double _share;
    private static double _shown;
    private static long _total;
    private static long _done;
    private static (string Path, long Size)? _growing;

    public static bool IsRunning { get; private set; }
    public static string Step { get; private set; } = "";

    public static double Percent {
        get {
            lock (_lock) return _shown = Math.Max(_shown, 100 * (_start + _share * Math.Min(1, (_done + GrownSize) / (double)Math.Max(1, _total))));
        }
    }

    private static long GrownSize => _growing is { } file && new FileInfo(file.Path) is { Exists: true } info ? Math.Min(info.Length, file.Size) : 0;

    public static void Plan(params (string Step, long Work)[] steps) {
        lock (_lock) {
            _plan = steps.ToList();
            IsRunning = true;
        }
    }

    public static void Begin(string step, long work) {
        lock (_lock) {
            if (!IsRunning) return;
            _plan.RemoveRange(0, _plan.FindIndex(planned => planned.Step == step) + 1);
            _start += _share;
            _share = (1 - _start) * work / Math.Max(1, work + _plan.Sum(planned => (double)planned.Work));
            (Step, _total, _done, _growing) = (step, work, 0, null);
        }
    }

    public static void Add(long work) {
        lock (_lock) _done += work;
    }

    public static void Reach(long work) {
        lock (_lock) _done = Math.Max(_done, work);
    }

    public static void Stop() {
        lock (_lock) {
            (_plan, _start, _share, _shown, _growing) = ([], 0, 0, 0, null);
            (IsRunning, Step) = (false, "");
        }
    }

    public static long WorkOf(FileInfo file) => (file.Exists ? file.Length : 0) + FileWork;

    public static long WorkOf(string folder, Func<string, bool>? isWanted = null) => !Directory.Exists(folder) ? 0 : new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Where(file => isWanted == null || isWanted(file.FullName)).Sum(WorkOf);

    public static void Copy(string source, string target, bool overwrite) {
        var size = new FileInfo(source).Length;
        if (OperatingSystem.IsWindows() && size >= LargeFile && (overwrite || !File.Exists(target))) {
            var before = _done;
            var cancel = 0;
            if (CopyFileExW(Path.GetFullPath(source), Path.GetFullPath(target), (_, copied, _, _, _, _, _, _, _) => { Reach(before + copied); return 0; }, 0, ref cancel, 0)) return;
        }
        Watch(OperatingSystem.IsWindows() ? null : target, size, () => File.Copy(source, target, overwrite));
    }

    public static void Move(string source, string target) {
        if (OperatingSystem.IsWindows() && Path.GetPathRoot(Path.GetFullPath(source)) != Path.GetPathRoot(Path.GetFullPath(target))) {
            Copy(source, target, false);
            File.Delete(source);
        }
        else Watch(OperatingSystem.IsWindows() ? null : target, new FileInfo(source).Length, () => File.Move(source, target));
    }

    public static void Watch(string? target, long size, Action write) {
        lock (_lock) _growing = target == null ? null : (target, size);
        try {
            write();
        }
        finally {
            lock (_lock) (_growing, _done) = (null, _done + size);
        }
    }

    public static void CopyTo(Stream input, Stream output) => Read(input, output.Write);

    public static string HashOf(string path, HashAlgorithmName algorithm) {
        using var stream = File.OpenRead(path);
        using var hash = IncrementalHash.CreateHash(algorithm);
        Read(stream, hash.AppendData);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Read(Stream input, Action<byte[], int, int> use) {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try {
            for (int count; (count = input.Read(buffer, 0, buffer.Length)) > 0; Add(count))
                use(buffer, 0, count);
        }
        finally {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private delegate uint CopyProgress(long total, long copied, long streamTotal, long streamCopied, uint stream, uint reason, nint source, nint target, nint data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CopyFileExW(string source, string target, CopyProgress progress, nint data, ref int cancel, uint flags);
}
