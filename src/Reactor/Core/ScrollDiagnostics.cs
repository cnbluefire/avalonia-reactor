using System;
using System.IO;

namespace Reactor.Core;

/// <summary>
/// 滚动诊断开关（内部诊断面，不对外公开）：开启时把滚轮脉冲、速度回路步长与虚拟列表测量耗时
/// 以单行文本追加到日志文件，供手感问题定位（帧间隔/测量耗时双通道）。仓库内经 Demo 启动时
/// 按环境变量 REACTOR_SCROLL_DIAG 开启（Demo 程序集在 InternalsVisibleTo 名单内）。
/// </summary>
internal static class ScrollDiagnostics
{
    private static StreamWriter? _writer;

    /// <summary>是否启用（Demo 启动时按环境变量设置）。</summary>
    internal static bool Enabled { get; private set; }

    /// <summary>开启并打开日志文件（截断重写）。重复调用会先关旧流。</summary>
    internal static void Enable(string path)
    {
        _writer?.Dispose();
        _writer = new StreamWriter(path, append: false) { AutoFlush = true };
        Enabled = true;
    }

    internal static void Log(string message)
    {
        if (!Enabled || _writer is null)
            return;

        _writer.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {message}");
    }

    private static readonly System.Collections.Generic.Dictionary<string, long> LastThrottled = new();

    private static readonly System.Collections.Generic.Dictionary<(string Type, int Phase), int> InvalidationCounts = new();

    /// <summary>记录一次节点失效（诊断 rates 汇总用；未启用时零成本）。</summary>
    internal static void NoteInvalidation(string typeName, int phase)
    {
        if (!Enabled)
            return;

        lock (InvalidationCounts)
        {
            var key = (typeName, phase);
            InvalidationCounts[key] = InvalidationCounts.GetValueOrDefault(key) + 1;
        }
    }

    /// <summary>取走并清空失效计数，返回按次数降序的摘要（形如 "Measure:NodeType=12;Draw:Other=3"）。</summary>
    internal static string DrainInvalidationSummary()
    {
        var parts = new System.Collections.Generic.List<string>();
        lock (InvalidationCounts)
        {
            foreach (var (key, count) in InvalidationCounts)
                parts.Add($"{key.Type}:{key.Phase}={count}");
            InvalidationCounts.Clear();
        }

        parts.Sort();
        return string.Join(" ", parts);
    }

    /// <summary>节流日志：同一 key 在 minIntervalMs 内最多一条（防逐帧日志洪泛）。</summary>
    internal static void LogThrottled(string key, string message, int minIntervalMs = 500)
    {
        if (!Enabled || _writer is null)
            return;

        var now = Environment.TickCount64;
        lock (LastThrottled)
        {
            if (LastThrottled.TryGetValue(key, out var last) && now - last < minIntervalMs)
                return;
            LastThrottled[key] = now;
        }

        Log(message);
    }
}
