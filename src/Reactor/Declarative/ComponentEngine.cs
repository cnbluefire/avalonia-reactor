using System;
using System.Collections.Generic;
using System.Linq;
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
    private readonly ControlRegistry _controls;
    private readonly ComponentRegistry _components;
    private readonly FrameRegistry _frames;
    private readonly Dictionary<Node, CancellationTokenSource> _exits = new();
    private bool _rootDirty;

    public ComponentEngine(
        Component rootComponent,
        AvaloniaTextShaper? textShaper = null,
        INodeMutator? mutator = null,
        IRecomposerScheduler? scheduler = null,
        MonotonicFrameClock? frameClock = null,
        Func<IClipboard?>? clipboardProvider = null,
        ControlRegistry? controls = null)
    {
        _rootComponent = rootComponent ?? throw new ArgumentNullException(nameof(rootComponent));
        _mutator = mutator ?? new NodeMutator();
        _controls = controls ?? new ControlRegistry();
        _components = new ComponentRegistry(frameClock, MarkComponentDirty, _controls);
        _frames = new FrameRegistry(frameClock, MarkFrameDirty);
        _reconciler = new Reconciler(
            new NodeFactory(textShaper, frameClock, clipboardProvider, _components, _frames),
            onNodeExiting: OnNodeExiting,
            onNodeExitCancelled: OnNodeExitCancelled,
            sweepDetached: () => _components.SweepDetached(Root));
        _context = new RenderContext(RequestRootRender);
        _context.FrameClock = frameClock;
        _context.Registry = _controls;
        _rootComponent.Context = _context;
        _frameClock = frameClock;

        _recomposer = new Recomposer(Compose, scheduler);
        _compositionScope = new CompositionObservationScope(RequestRootRender);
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
        _components.DisposeEffects();
        _frames.DisposeEffects();
    }

    /// <summary>
    /// 一轮组合：根脏（或未挂载）走整树重渲染；仅子组件脏时只重渲染那些组件的子树，
    /// 不触碰其余元素与节点（子组件状态写的代价与子树大小成正比，与整棵树无关）。
    /// </summary>
    private void Compose()
    {
        _frames.BeginGeneration();
        if (!_rootDirty && Root is not null)
        {
            ComposeDirtyComponents();
            ComposeDirtyFrames();
            return;
        }

        _rootDirty = false;
        _context.BeginRender();

        // 组合期间的快照读取（包括动画值）登记到组合作用域：任一被读状态变化就请求重组合。
        using var compositionTracking = _compositionScope.Begin();
        var element = _rootComponent.Render();

        var commit = new Commit(_mutator);
        Root = _reconciler.Reconcile(Root, element, commit);
        LastCommit = commit;
        _components.SweepDetached(Root);
        _frames.SweepDetached(Root);
    }

    /// <summary>按深度浅先深后刷新脏子组件：祖先先渲染会顺带清掉后代的脏标记，后者自动跳过。</summary>
    private void ComposeDirtyComponents()
    {
        var dirty = _components.Records
            .Where(record => record.Dirty)
            .OrderBy(record => DepthOf(record.WrapperNode))
            .ToList();
        if (dirty.Count == 0)
            return;

        var commit = new Commit(_mutator);
        foreach (var record in dirty)
        {
            if (!record.Dirty)
                continue;

            record.Dirty = false;
            var wrapper = record.WrapperNode;
            var access = record.LastAccess;
            if (wrapper is null || access is null)
                continue;

            if (!ReferenceEquals(wrapper, Root) && wrapper.Parent is null)
                continue;

            _components.RenderComponent(record, access);
            _reconciler.ReconcileComponentSubtree(wrapper, access.ElementCore, commit);
        }

        LastCommit = commit;
        _components.SweepDetached(Root);
    }

    /// <summary>按深度浅先深后刷新脏帧（与脏组件同语义；双路径过渡期两者先后各自提交）。</summary>
    private void ComposeDirtyFrames()
    {
        var dirty = _frames.Records
            .Where(record => record.Dirty)
            .OrderBy(record => DepthOf(record.WrapperNode))
            .ToList();
        if (dirty.Count == 0)
            return;

        var commit = new Commit(_mutator);
        foreach (var record in dirty)
        {
            if (!record.Dirty)
                continue;

            record.Dirty = false;
            var wrapper = record.WrapperNode;
            var element = record.LastElement;
            if (wrapper is null || element is null)
                continue;

            if (!ReferenceEquals(wrapper, Root) && wrapper.Parent is null)
                continue;

            record.Context.BeginRender();
            using var scope = record.Scope.Begin();
            using var ambient = FrameAmbient.Push(record.Context);
            var expanded = element.Render(record.Context);
            _reconciler.ReconcileExpansionSubtree(wrapper, element, expanded, record.Identity, commit);
        }

        LastCommit = commit;
        _frames.SweepDetached(Root);
    }

    /// <summary>帧状态写/其组合观察失效时的回调：记录已由注册表标脏，这里只请求下一轮组合。</summary>
    private void MarkFrameDirty(FrameRecord record) => _recomposer.Invalidate();

    static int DepthOf(Node? node)
    {
        var depth = 0;
        for (var current = node?.Parent; current is not null; current = current.Parent)
            depth++;

        return depth;
    }

    /// <summary>子组件状态写/其组合作用域失效时的回调：标脏并请求下一轮组合（只刷子树）。</summary>
    private void MarkComponentDirty(ComponentRecord record)
    {
        record.Dirty = true;
        _recomposer.Invalidate();
    }

    /// <summary>根组件状态写/根组合作用域失效时的回调：标根脏并请求整树重组合。</summary>
    private void RequestRootRender()
    {
        _rootDirty = true;
        _recomposer.Invalidate();
    }

    private void OnDrained()
    {
        if (LastCommit is { } commit)
            Committed?.Invoke(commit);
    }

    // （根状态回调已并入 RequestRootRender。）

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
                // 内容根子树的结构摘除只脏弹窗树（父链到内容根为止）；配对宿主占位链须同步标脏，
                // 否则宿主树同步整树剪枝跳过占位节点，SyncPopup/关窗要等下一次无关布局才执行，
                // 隐形弹窗窗滞留约 1s 吞掉宿主输入（M68 双树拆分后的失效断链，退出完成时补上）。
                for (Node? cursor = parent; cursor is not null; cursor = cursor.Parent)
                {
                    if (cursor is PopupNode { AnchorModifier: { } anchor } && anchor.Host is { } host)
                        host.InvalidateMeasure();
                }

                var commit = new Commit(_mutator);
                commit.RemoveChild(parent, node);
                _reconciler.EvictIdentity(node.Identity);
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
