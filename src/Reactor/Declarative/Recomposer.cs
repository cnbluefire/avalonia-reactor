using System;
using System.Diagnostics;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 决定“一次重组合请求”什么时候执行。
///
/// 对应 Compose 里由平台提供的帧回调：状态写入只登记待办，
/// 真正组合发生在下一帧。测试用 <see cref="ManualRecomposerScheduler"/> 把一帧变成显式推进。
/// </summary>
public interface IRecomposerScheduler
{
    /// <summary>
    /// 把一次重组合投递到下一帧。<paramref name="onFrame"/> 由调用方保证已经合并过，
    /// 因此调度器不需要再去重。
    /// </summary>
    void Schedule(Action onFrame);
}

/// <summary>
/// 立即执行。用于初次挂载、无帧环境的测试，以及需要同步语义的宿主。
/// 它不做时间上的合并：每一次 <see cref="Schedule"/> 都会当场执行。
/// </summary>
public sealed class SynchronousRecomposerScheduler : IRecomposerScheduler
{
    /// <summary>无状态，可以共享一个实例。</summary>
    public static readonly SynchronousRecomposerScheduler Instance = new();

    public void Schedule(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        onFrame();
    }
}

/// <summary>
/// 手动推进的调度器。测试和受控实验用它把“一帧”变成显式调用：
/// 期间多次 <see cref="Schedule"/> 只保留最后一次，<see cref="RunFrame"/> 才真正执行。
/// </summary>
public sealed class ManualRecomposerScheduler : IRecomposerScheduler
{
    private Action? _pending;

    /// <summary>是否有等待执行的帧。同一批内始终最多一个。</summary>
    public bool HasPending => _pending is not null;

    public void Schedule(Action onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        _pending = onFrame;
    }

    /// <summary>执行等待中的那一帧；没有待办时返回 false。</summary>
    public bool RunFrame()
    {
        var pending = _pending;
        _pending = null;
        if (pending is null)
            return false;

        pending();
        return true;
    }
}

/// <summary>
/// 重组合器。对应 Compose 的 <c>Recomposer</c>：
///
/// <list type="bullet">
/// <item>状态写入只“标记需要重组合”，不直接渲染；</item>
/// <item>同一批内的多次写入合并成一次组合；</item>
/// <item>组合过程中再次写入，就在同一批里再跑一轮，直到收敛。</item>
/// </list>
///
/// 与 Compose 的差异：C# 没有协程化的组合上下文，所以这里用显式回调而不是
/// <c>recompositionRunner</c> 协程；合并粒度是“一次 <see cref="Drain"/>”，
/// 不是协程状态机。
/// </summary>
public sealed class Recomposer
{
    /// <summary>
    /// 单次执行允许的最大组合轮数。用于把“渲染期无限写状态”从死循环变成可诊断异常。
    /// Compose 也有同类保护（组合不会无限重试）。
    /// </summary>
    public const int MaxPassesPerDrain = 100;

    private readonly Action _compose;
    private readonly IRecomposerScheduler _scheduler;
    private bool _invalidated;
    private bool _running;
    private bool _invalidatedDuringRun;
    private bool _disposed;

    public Recomposer(Action compose, IRecomposerScheduler? scheduler = null)
    {
        _compose = compose ?? throw new ArgumentNullException(nameof(compose));
        _scheduler = scheduler ?? SynchronousRecomposerScheduler.Instance;
    }

    /// <summary>已经执行过的组合次数（含初次挂载）。</summary>
    public int PassCount { get; private set; }

    /// <summary>是否还有未执行的重组合。</summary>
    public bool HasPendingWork => !_disposed && (_invalidated || _running);

    /// <summary>一次重组合执行完毕（可能包含多轮组合）。宿主据此同步下游。</summary>
    public event Action? Drained;

    /// <summary>标记需要重组合。同一批内重复调用只投递一次。</summary>
    public void Invalidate()
    {
        if (_disposed)
            return;

        if (_running)
        {
            _invalidatedDuringRun = true;
            return;
        }

        if (_invalidated)
            return;

        _invalidated = true;
        _scheduler.Schedule(Drain);
    }

    /// <summary>
    /// 跳过调度器，立刻把待办重组合跑完。用于初次挂载和显式同步入口。
    /// 如果此前已经投递过一帧，那一帧随后会变成空操作。
    /// </summary>
    public void RunImmediate()
    {
        if (_disposed)
            return;

        if (_running)
        {
            _invalidatedDuringRun = true;
            return;
        }

        _invalidated = true;
        Drain();
    }

    /// <summary>停止接受新的重组合请求；已经投递的帧会变成空操作。</summary>
    public void Dispose() => _disposed = true;

    private void Drain()
    {
        if (_disposed || _running)
            return;

        // 可能已经被 RunImmediate 提前执行过，此时排队的那一帧应当什么都不做。
        if (!_invalidated)
            return;

        _invalidated = false;
        _running = true;
        var passes = 0;
        var diagWatch = Diag.Recompose.Enabled ? Stopwatch.StartNew() : null;
        try
        {
            do
            {
                if (++passes > MaxPassesPerDrain)
                {
                    throw new InvalidOperationException(
                        $"单次重组合超过 {MaxPassesPerDrain} 轮仍未收敛：" +
                        "可能是在 Render 期间写状态，导致每次都要求重新组合。");
                }

                _invalidatedDuringRun = false;
                PassCount++;
                _compose();
            }
            while (_invalidatedDuringRun);
        }
        finally
        {
            _running = false;
        }

        if (diagWatch is not null)
        {
            Diag.Recompose.LogThrottled(
                DiagLevel.Info, "recompose", 500,
                "recompose {ElapsedMs:F2}ms passes={Passes}", diagWatch.Elapsed.TotalMilliseconds, passes);
        }

        Drained?.Invoke();
    }
}
