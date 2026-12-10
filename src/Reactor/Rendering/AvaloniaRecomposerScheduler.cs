using System;
using Avalonia.Controls;
using Avalonia.Threading;
using Reactor.Declarative;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把声明层的重组合接到 Avalonia 的调度器上。
///
/// 对应 Compose 的 <c>AndroidUiFrameClock</c> 那一层职责：状态写入只登记待办，
/// 真正组合在渲染前完成，和渲染同拍。这样同一帧内多次状态写入只组合一次，
/// 且动画帧的写值与重组在同一帧内结算（不再经 RAF 再延迟一帧，30Hz 抖动即源于此）。
///
/// 不管调用线程都投递到 UI 线程的消息队列（渲染优先级，先于本帧渲染执行），
/// 从不就地同步执行、也不抛异常。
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

        // Render 优先级：本帧渲染之前执行重组与布局，动画步进与画面同帧。
        // _owner 仅用于保持构造签名与未来扩展，投递本身不需要 TopLevel。
        _ = _owner;
        Dispatcher.UIThread.Post(onFrame, DispatcherPriority.Render);
    }
}
