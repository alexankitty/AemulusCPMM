using System;
using System.Diagnostics;
using SharpCompress.Common;

namespace AemulusModManager.Utilities;

public class ProgressLog : IProgress<ProgressReport> {
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly string _text;
    private readonly Stopwatch _sinceLast = Stopwatch.StartNew();
    private long _done;

    public long Total { get; set; }

    public ProgressLog(string text) => _text = text;

    public void Add(long size) {
        _done += size;
        Show(_done);
    }

    public void Report(ProgressReport report) => Show(_done + report.BytesTransferred);

    private void Show(long done) {
        if (Total <= 0 || _sinceLast.Elapsed < Interval) return;
        _sinceLast.Restart();
        ParallelLogger.Log($"[INFO] {_text}: {Math.Min(100, done * 100 / Total)}%");
    }
}
