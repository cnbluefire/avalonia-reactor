using System;
using Avalonia.Controls;
using Avalonia.Threading;
using Reactor.Declarative;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把声明层的重组合接到 Avalonia 的帧回调上。
///
/// 对应 Compose 的 <c>AndroidUiFrameClock</c> 那一层职责：状态写入只登记待办，
/// 真正组合发生在下一帧，和渲染同拍。这样同一帧内多次状态写入只组合一次。
///
/// 两种退化情况都退到 UI 线程的消息队列，而不是抛异常：
/// 还没挂到窗口（挂载早期）以及从非 UI 线程写入状态。
/// </summary>
public sealed class AvaloniaRecomposerScheduler : IRecomposerScheduler
{
    private readonly Control _owner;

    public AvaloniaRecomposerScheduler(Control owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    }

    public void Schedule(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);

        if (Dispatcher.UIThread.CheckAccess())
        {
            var topLevel = TopLevel.GetTopLevel(_owner);
            if (topLevel is not null)
            {
                topLevel.RequestAnimationFrame(_ => onFrame());
                return;
            }
        }

        // 还没挂到窗口，或者调用方不在 UI 线程：
        // 投递到 UI 线程的下一次消息处理，仍然保证不在这里同步执行。
        Dispatcher.UIThread.Post(onFrame);
    }
}
