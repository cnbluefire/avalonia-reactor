using System;
using System.Threading;

namespace Reactor.Declarative;

/// <summary>
/// 环境帧上下文（SynchronizationContext 式隐式传递）：协调器在每次展开元素
/// Render 时压入该元素的帧上下文，Builder 内部的 <see cref="Hooks"/> 读栈顶。
/// 渲染全程同步执行于同一调用栈，ThreadStatic + 可重入 Lock 双重保证同线程
/// 嵌套压栈（弹窗内容等嵌套展开）时互不串扰。
/// </summary>
internal static class FrameAmbient
{
    private static readonly Lock _gate = new();

    [ThreadStatic]
    private static RenderContext? _current;

    internal static RenderContext? Current => _current;

    internal static IDisposable Push(RenderContext ctx)
    {
        _gate.Enter();
        var previous = _current;
        _current = ctx;
        return new Scope(previous);
    }

    private sealed class Scope(RenderContext? previous) : IDisposable
    {
        private RenderContext? _previous = previous;
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _current = _previous;
            _previous = null;
            _gate.Exit();
        }
    }
}
