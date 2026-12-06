using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 单调帧时钟。对应 Compose 的 <c>MonotonicFrameClock</c>：动画不在墙钟上自走，
/// 而是每次由宿主推进一帧，回调拿到该帧的单调时间（纳秒）。
///
/// C# 没有 Compose 的 coroutineContext，所以时钟作为显式参数传给
/// <see cref="Animatable{T,V}"/> / <see cref="Transition{S}"/>；语义仍是
/// “等到下一帧，再用那一帧的时间计算”。
/// </summary>
public abstract class MonotonicFrameClock
{
    /// <summary>
    /// 等待下一帧，并用该帧时间调用 <paramref name="onFrame"/>。
    /// 返回值与回调返回值相同；取消时抛出 <see cref="OperationCanceledException"/>。
    /// </summary>
    public abstract ValueTask<T> WithFrameNanos<T>(
        Func<long, T> onFrame,
        CancellationToken cancellationToken = default);
}
