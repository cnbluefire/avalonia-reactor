namespace Reactor.Core;

/// <summary>
/// 旧诊断门面（兼容层）：全部转发到新分层诊断系统 <see cref="Diag"/>。
/// 旧口径 <see cref="Enable"/> 为全 area Verbose（历史行为：开即全量）；
/// 新代码请直接用 <see cref="Diag"/> 的分层 Logger + 模板调用。
/// </summary>
internal static class ScrollDiagnostics
{
    /// <summary>任一诊断 area 已开启（新旧调用点共用的热路径守卫）。</summary>
    internal static bool Enabled => Diag.Enabled;

    /// <summary>以旧口径开启：全部 area、全级别详细，落到指定文件（截断重写）。</summary>
    internal static void Enable(string path) => Diag.Enable(path, null, DiagLevel.Verbose);

    internal static void Log(string message) => Diag.Legacy.Log(DiagLevel.Info, "{Message}", message);

    internal static void LogThrottled(string key, string message, int minIntervalMs = 500) =>
        Diag.Legacy.LogThrottled(DiagLevel.Info, key, minIntervalMs, "{Message}", message);

    internal static void NoteInvalidation(string typeName, int phase) => Diag.NoteInvalidation(typeName, phase);

    internal static string DrainInvalidationSummary() => Diag.DrainInvalidationSummary();
}
