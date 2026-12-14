using System;
using System.Threading;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 环境文本样式（对应 Compose 的 <c>LocalTextStyle</c>）：协调器在同步
/// <see cref="TextStyleScope"/> 子树期间压栈（逐字段与外层合并），子树内构建器读取
/// <see cref="Current"/> 作样式基底，未指定字段由此继承；无作用域时为全未指定。
/// 同步执行于同一调用栈，ThreadStatic + 可重入 Lock 保证嵌套作用域互不串扰（镜像 FrameAmbient）。
/// </summary>
public static class LocalTextStyle
{
    private static readonly Lock _gate = new();

    [ThreadStatic]
    private static TextStyle _current;

    /// <summary>当前环境样式（合并后；字段仍可未指定，量测端统一回落）。</summary>
    public static TextStyle Current => _current;

    internal static IDisposable Push(TextStyle partial)
    {
        _gate.Enter();
        var previous = _current;
        _current = partial.MergeOver(previous);
        return new Scope(previous);
    }

    private sealed class Scope(TextStyle previous) : IDisposable
    {
        private TextStyle _previous = previous;
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _current = _previous;
            _gate.Exit();
        }
    }
}
