using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 逻辑引擎：持有根组件，驱动“状态变化 → 重组合 → 协调 → 提交”的循环。
/// 它不关心具体控件，也不引用 Avalonia；生产窗口经渲染层的组装类 <c>ReactorHost</c> 使用它，
/// 本类型主要供无头测试与自研渲染宿主直接使用（调度器与时钟可注入）。
/// </summary>
internal sealed class ComponentEngine : IDisposable
{
    private readonly Component _rootComponent;
    private readonly Reconciler _reconciler;
    private readonly RenderContext _context;
    private readonly Recomposer _recomposer;
    private readonly CompositionObservationScope _compositionScope;
    private readonly INodeMutator _mutator;
    private readonly MonotonicFrameClock? _frameClock;
    private readonly Dictionary<Node, CancellationTokenSource> _exits = new();

    public ComponentEngine(
        Component rootComponent,
        ITextShaper textShaper,
        INodeMutator? mutator = null,
        IRecomposerScheduler? scheduler = null,
        MonotonicFrameClock? frameClock = null,
        Func<IClipboard?>? clipboardProvider = null)
    {
        _rootComponent = rootComponent ?? throw new ArgumentNullException(nameof(rootComponent));
        _mutator = mutator ?? new NodeMutator();
        _reconciler = new Reconciler(
            new NodeFactory(textShaper, frameClock, clipboardProvider),
            onNodeExiting: OnNodeExiting,
            onNodeExitCancelled: OnNodeExitCancelled);
        _context = new RenderContext(RequestRender);
        _context.FrameClock = frameClock;
        _rootComponent.Context = _context;
        _frameClock = frameClock;

        _recomposer = new Recomposer(Compose, scheduler);
        _compositionScope = new CompositionObservationScope(() => _recomposer.Invalidate());
        _recomposer.Drained += OnDrained;
    }

    /// <summary>注入的帧时钟（生产由渲染层组装时传入；未注入为 null，动画钩子会在需要时明确报错）。</summary>
    internal MonotonicFrameClock? FrameClock => _frameClock;

    internal Node? Root { get; private set; }

    /// <summary>最近一次产生了实际变更的提交。没有变更时保持原值。</summary>
    public Commit? LastCommit { get; private set; }

    /// <summary>已经执行过的重组合次数（含初次挂载）。同一帧内的多次状态写入不会增加它。</summary>
    public int CompositionCount => _recomposer.PassCount;

    /// <summary>是否有尚未执行的重组合。宿主可以用它决定是否需要再驱动一帧。</summary>
    public bool HasPendingRecomposition => _recomposer.HasPendingWork;

    /// <summary>每轮组合结束后触发一次，宿主/后端据此安排布局和重绘。</summary>
    public event Action<Commit>? Committed;

    /// <summary>初次挂载：必须同步完成，挂载后 <see cref="Root"/> 立即可用。</summary>
    public void Mount() => _recomposer.RunImmediate();

    /// <summary>显式同步渲染。用于测试和不接帧时钟的宿主；不会跳过已合并的待办。</summary>
    public void Render() => _recomposer.RunImmediate();

    /// <summary>请求在下一帧重组合。等价于“状态变了”，但不立即执行。</summary>
    public void RequestFrame() => _recomposer.Invalidate();

    public void Dispose()
    {
        foreach (var exit in _exits.Values)
            exit.Cancel();

        _exits.Clear();
        _recomposer.Drained -= OnDrained;
        _recomposer.Dispose();
        _context.DisposeEffects();
    }

    /// <summary>一轮组合：重建 Element 树并协调到 Node 树。可被同一批执行多次。</summary>
    private void Compose()
    {
        _context.BeginRender();

        // 组合期间的快照读取（包括动画值）登记到组合作用域：任一被读状态变化就请求重组合。
        using var compositionTracking = _compositionScope.Begin();
        var element = _rootComponent.Render();

        var commit = new Commit(_mutator);
        Root = _reconciler.Reconcile(Root, element, commit);
        LastCommit = commit;
    }

    private void OnDrained()
    {
        if (LastCommit is { } commit)
            Committed?.Invoke(commit);
    }

    private void RequestRender() => _recomposer.Invalidate();

    /// <summary>
    /// 节点开始离场保留：按其过渡规格的时长等到播完再真正摘除。
    /// 等待走注入的帧时钟（逐帧看表）或一次性延时，不开常驻定时器；
    /// 元素中途复活由 <see cref="OnNodeExitCancelled"/> 取消等待。
    /// 续体回到协调发生时的同步上下文（生产是 UI 线程），摘除与提交通知都在同一线程。
    /// </summary>
    private void OnNodeExiting(Node node, long durationNanos)
    {
        if (_exits.TryGetValue(node, out var previous))
            previous.Cancel();

        var cancellation = new CancellationTokenSource();
        _exits[node] = cancellation;
        _ = CompleteExitAsync(node, durationNanos, cancellation);
    }

    private void OnNodeExitCancelled(Node node)
    {
        if (_exits.Remove(node, out var cancellation))
            cancellation.Cancel();
    }

    private async Task CompleteExitAsync(Node node, long durationNanos, CancellationTokenSource cancellation)
    {
        try
        {
            if (durationNanos > 0)
            {
                if (_frameClock is not null)
                {
                    var startNanos = await _frameClock.WithFrameNanos(time => time, cancellation.Token);
                    while (true)
                    {
                        var nowNanos = await _frameClock.WithFrameNanos(time => time, cancellation.Token);
                        if (nowNanos - startNanos >= durationNanos)
                            break;
                    }
                }
                else
                {
                    await Task.Delay(TimeSpan.FromTicks(durationNanos / 100), cancellation.Token);
                }
            }
            else
            {
                // 零时长也让出当前栈：摘除若在协调途中同步发生，会和协调器自己的遍历打架。
                await Task.Yield();
            }

            cancellation.Token.ThrowIfCancellationRequested();

            if (node.Parent is { } parent)
            {
                var commit = new Commit(_mutator);
                commit.RemoveChild(parent, node);
                node.Exiting = false;
                LastCommit = commit;
                Committed?.Invoke(commit);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_exits.TryGetValue(node, out var current) && ReferenceEquals(current, cancellation))
                _exits.Remove(node);

            cancellation.Dispose();
        }
    }
}
