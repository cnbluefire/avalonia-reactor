using System;
using System.IO;

namespace Reactor.Core;

/// <summary>
/// 滚动诊断开关（默认关；Demo 经环境变量 REACTOR_SCROLL_DIAG 开启）：开启时把滚轮脉冲、
/// 速度回路步长与虚拟列表测量耗时以单行文本追加到日志文件，供手感问题定位（帧间隔/测量耗时双通道）。
/// </summary>
public static class ScrollDiagnostics
{
    private static StreamWriter? _writer;

    /// <summary>是否启用（Demo 启动时按环境变量设置）。</summary>
    public static bool Enabled { get; private set; }

    /// <summary>开启并打开日志文件（截断重写）。重复调用会先关旧流。</summary>
    public static void Enable(string path)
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
}
