using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Testing;

/// <summary>
/// 忠实复刻真实呈现器（AvaloniaPopupPresenter）时序契约的内存假呈现器：
/// 显示前同步量测、开窗延后投递（<see cref="Pump"/> 驱动，镜像 Dispatcher.Post）、
/// 内容失效合并跟随同步、两阶段关闭（退场播完才真关、OnClosed 恰一次）、
/// 入场滑动挂载偏移 + 等一帧归零（时钟驱动）、摆放冻结值按打开会话持有（关窗复位）、
/// 最上层轻Dismiss 外点关闭。与真实实现共用摆放估算纯逻辑（PopupNode.EstimateContentFor）。
/// 真实事件源的纯逻辑对应：宿主窗口移动/缩放、屏幕变化（SimulateHostMoved 等 →
/// 合并跟随同步）、宿主窗失活（SimulateHostDeactivation → 最上层外点关闭）、
/// 弹窗窗失活（SimulateDeactivation）、外部关闭（SimulateExternalClose，
/// 镜像 Popup.Closed：窗口已关 → 请求关闭翻声明态，后续 Hide 不再触发 OnClosed）、
/// 原生弹窗窗创建失败（NativeOpenFails → 叠层回退、钳制界改宿主窗口界）、
/// 跨树焦点桥（ExternalFocusProvider，注入内容根 CaptureExternalFocus）。
/// 已知简化（不影响时序断言）：无 Avalonia 窗口/屏幕对象——钳制界由 <see cref="HostRectProvider"/>
/// 或默认屏幕矩形给出；滑动就绪以 <see cref="SlideReadyFrames"/> 帧等待代替真实的视觉平移轮询（≤120 帧）。
/// 异步点全表（与真实逐项对齐）：开窗延后投递、跟随同步合并投递（均 Pump 驱动，镜像 Dispatcher.Post）；
/// 显示前量测、摆放写入、Hide 关窗、RequestDismiss 为同步（同真实）；滑动归零逐帧等待（时钟驱动）。
/// </summary>
public sealed class FakePopupPresenter : IPopupPresenter
{
    private sealed class FakeState
    {
        public bool IsOpen;
        public bool OpenQueued;
        public bool OverlayFallback;
        public bool WasOpen;
        public bool SlideLaunched;
        public bool SlideWaiting;
        public CancellationTokenSource? SlideCts;
        public double? FrozenCenterY;
        public Rect PlacementRect;
        public Action<Node, InvalidationPhase>? FollowHandler;
    }

    private readonly Dictionary<PopupAnchorModifierNode, FakeState> _states = new();
    private readonly List<PopupAnchorModifierNode> _openOrder = new();
    private readonly HashSet<PopupAnchorModifierNode> _syncQueued = new();
    private readonly Queue<Action> _posts = new();
    private readonly MonotonicFrameClock? _clock;
    private bool _syncing;

    public FakePopupPresenter(MonotonicFrameClock? clock = null) => _clock = clock;

    /// <summary>钳制界提供者（宿主坐标系）：独立窗模式返回屏幕工作区在宿主坐标中的矩形；
    /// 返回 null 时回落 <see cref="DefaultScreenRect"/>；Center 模式忽略此值走宿主窗口界。</summary>
    public Func<PopupAnchorModifierNode, Rect>? HostRectProvider { get; set; }

    /// <summary>默认屏幕矩形（宿主坐标；测试多以根节点原点摆放，缺省整屏原点即够）。</summary>
    public Rect DefaultScreenRect { get; set; } = new(0, 0, 1920, 1080);

    /// <summary>宿主窗口界提供者（Center 模式与叠层回退时用）；缺省由锚宿主链顶节点尺寸推导。</summary>
    public Func<PopupAnchorModifierNode, Rect>? HostWindowRectProvider { get; set; }

    /// <summary>模拟原生弹窗窗创建失败（窗口模式分支）：每次开窗尝试先试原生、失败即落叠层回退
    ///（钳制界改宿主窗口界），与真实实现“每次打开复位回退标志再重试”同构。置 false 则原生直开。</summary>
    public bool NativeOpenFails { get; set; }

    /// <summary>跨树焦点桥提供者（镜像真实实现的宿主 FocusOwner 桥接）：建状态时接线到
    /// 内容根状态的 CaptureExternalFocus，每次求值现调本提供者。</summary>
    public Func<Focusable?>? ExternalFocusProvider { get; set; }

    /// <summary>入场滑动就绪所需帧数（镜像真实实现的逐帧轮询视觉平移：就绪前保持挂载偏移、不归零）。
    /// 默认 1（合成器一帧就位）；置大可测“多帧未就绪期间偏移保持、就绪帧才归零”。</summary>
    public int SlideReadyFrames { get; set; } = 1;

    /// <summary>指定锚点浮层当前是否已真实打开（延后开窗在 Pump 前恒 false）。</summary>
    public bool IsOpenFor(PopupAnchorModifierNode node) =>
        _states.TryGetValue(node, out var state) && state.IsOpen;

    /// <summary>指定锚点浮层最近一次同步写入的摆放矩形（排除装饰的面板口径回退值，同真实呈现器）。</summary>
    public Rect? PlacementRectFor(PopupAnchorModifierNode node) =>
        _states.TryGetValue(node, out var state) ? state.PlacementRect : null;

    /// <summary>驱动所有延后投递（开窗/跟随同步）直到队列排空——镜像 Dispatcher.RunJobs 的确定性版本。</summary>
    public void Pump()
    {
        while (_posts.TryDequeue(out var work))
            work();
    }

    /// <summary>模拟弹窗窗失活（真实实现由 WindowBase.Deactivated 触发同一段逻辑）。</summary>
    public void SimulateDeactivation(PopupAnchorModifierNode node)
    {
        if (!_syncing && IsOpenFor(node) && node.State.IsLightDismissEnabled)
            node.ContentRoot.RequestDismiss();
    }

    /// <summary>模拟宿主窗口移动（真实实现由 WindowBase.PositionChanged 触发全量跟随同步）。</summary>
    public void SimulateHostMoved() => QueueAllSyncs();

    /// <summary>模拟宿主缩放（真实实现由宿主根 SizeChanged 触发全量跟随同步）。</summary>
    public void SimulateHostResized() => QueueAllSyncs();

    /// <summary>模拟屏幕变化（真实实现由 Screens.Changed 触发全量跟随同步）。</summary>
    public void SimulateScreensChanged() => QueueAllSyncs();

    /// <summary>模拟宿主窗失活（真实实现订阅宿主 Deactivated → 最上层外点关闭同一入口）。</summary>
    public void SimulateHostDeactivation() => RequestDismissFromOutside();

    /// <summary>
    /// 模拟外部关闭（镜像 Popup.Closed：宿主窗关闭等先关窗、事件再同步声明层）：
    /// 窗口立即记为已关并请求关闭翻声明态；退场播完后的 Hide 因窗已关不再触发 OnClosed（真实路径同此）。
    /// 程序同步中（_syncing）不响应，与真实 Closed 处理器守卫一致。
    /// </summary>
    public void SimulateExternalClose(PopupAnchorModifierNode node)
    {
        if (_syncing)
            return;
        if (_states.TryGetValue(node, out var state) && state.IsOpen)
        {
            // 与真实 Closed 处理器同序：先会话硬终止（置位+硬拆除+级联），再请求声明层翻转。
            TerminateSession(node);
            node.ContentRoot.RequestDismiss();
        }
    }

    /// <summary>当前是否有轻Dismiss 浮层打开（镜像真实实现）。</summary>
    public bool HasHoverSuppressingPopup =>
        _states.Any(kv => kv.Key.State.IsLightDismissEnabled && kv.Value.IsOpen);

    public bool HasModalPopup
    {
        get
        {
            foreach (var (node, state) in _states)
            {
                if (state.IsOpen && node.State.FocusTrapping && node.HasContent)
                    return true;
            }

            return false;
        }
    }

    public void SyncPopup(PopupAnchorModifierNode node)
    {
        // 硬终止会话只收口不再开（与真实实现同口径，见 AvaloniaPopupPresenter.TerminateSession）。
        if (node.State.HardClosed)
        {
            TerminateSession(node);
            return;
        }

        if (!node.HasContent)
        {
            if (!node.HasExitingDescendant)
                Hide(node);
            return;
        }

        var state = GetOrCreate(node);

        // 父级归属登记（与真实实现同口径）。
        if (node.HostTreeTop() is PopupNode popupTop && popupTop.AnchorModifier is { } owner)
            node.State.OwnerAnchor = owner;

        var anchor = node.ResolveAnchorBounds();
        var hostRect = ComputeHostRect(node, state);

        // 锚完全离开宿主窗界（与真实实现同口径）：关闭本级，不再按残留几何摆放。
        if (node.IsAnchorOutsideWindow())
        {
            if (state.IsOpen || state.OpenQueued)
                node.ContentRoot.RequestDismiss();
            return;
        }

        // 显示前测量（与真实实现同口径：界尺寸作可用空间，摆放永远吃真实尺寸；量测失效即重测，不只判零尺寸）。
        if (!node.ContentRoot.IsMeasureValid)
        {
            node.ContentRoot.Measure(
                Constraints.Loose(Math.Max(1, hostRect.Width), Math.Max(1, hostRect.Height)),
                new MeasureContext());
        }

        var (contentSize, itemHeights, scrollOffset, frozenCenterY) =
            PopupNode.EstimateContentFor(node, anchor, state.FrozenCenterY);
        state.FrozenCenterY = frozenCenterY;
        var rect = node.ComputePlacement(anchor, hostRect, contentSize, itemHeights, scrollOffset, frozenCenterY);

        // 入场滑动（与真实实现同时序）：开窗沿复位、挂载偏移先写、开窗后由等待循环归零。
        if (node.State.EntranceSlide && node.State.PlacementStrategy is null && node.ContentRoot.Children.Count > 0)
        {
            if (state.IsOpen && !state.WasOpen)
            {
                CancelSlide(state);
                state.WasOpen = true;
            }
            else if (!state.IsOpen)
            {
                state.WasOpen = false;
            }

            var decorated = node.ContentRoot.Children[0];
            if (decorated.Modifiers.Find<VisualProperties>() is { } visualProps)
            {
                var delta = PopupNode.VerticalSlideDeltaFor(rect, anchor);
                if (!state.SlideLaunched && delta != Point.Zero)
                {
                    visualProps.TranslationX = delta.X;
                    visualProps.TranslationY = delta.Y;
                    if (state.IsOpen)
                        StartSlideWaitLoop(node, state, decorated);
                }
            }
        }

        var insets = node.State.DecorationInsets;
        state.PlacementRect = new Rect(rect.X - insets.Left, rect.Y - insets.Top, 1, 1);

        if (state.IsOpen && !_openOrder.Contains(node))
            _openOrder.Add(node);

        if (!state.IsOpen && !state.OpenQueued)
        {
            // 延后到当前布局帧之后再打开（镜像真实实现的 Dispatcher 投递语义）。
            state.OpenQueued = true;
            _posts.Enqueue(() =>
            {
                state.OpenQueued = false;
                if (!_states.ContainsKey(node) || !node.HasContent || state.IsOpen || node.State.HardClosed)
                    return;

                _syncing = true;
                try
                {
                    // 每次打开先试原生：回退标志先复位，NativeOpenFails 时本轮落叠层回退；
                    // 声明强制叠层（UseOverlayLayer）恒叠层，与真实实现同口径。
                    state.OverlayFallback = NativeOpenFails || node.State.UseOverlayLayer;
                    state.IsOpen = true;
                }
                finally
                {
                    _syncing = false;
                }

                if (state.IsOpen)
                    SyncPopup(node);
            });
        }
    }

    public bool RequestDismissFromOutside(Point? hostPosition = null)
    {
        for (var i = _openOrder.Count - 1; i >= 0; i--)
        {
            var candidate = _openOrder[i];
            if (!_states.TryGetValue(candidate, out var state) || !state.IsOpen)
                continue;
            if (!candidate.State.IsLightDismissEnabled)
                continue;

            // 锚点本体不算外点（与真实实现同口径，见 AvaloniaPopupPresenter）。
            if (hostPosition is { } point &&
                candidate.HostTreeTop() is not PopupNode &&
                candidate.ResolveAnchorBounds().Contains(point))
                return false;

            candidate.ContentRoot.RequestDismiss();
            return true;
        }

        return false;
    }

    public bool RequestDismissDeepest()
    {
        PopupAnchorModifierNode? best = null;
        var bestDepth = -1;
        foreach (var (candidate, state) in _states)
        {
            if (!state.IsOpen)
                continue;

            var depth = 0;
            var qualifies = candidate.State.IsLightDismissEnabled;
            for (var owner = candidate.State.OwnerAnchor; owner is not null; owner = owner.State.OwnerAnchor)
            {
                depth++;
                qualifies |= owner.State.IsLightDismissEnabled;
            }

            if (qualifies && depth > bestDepth)
            {
                best = candidate;
                bestDepth = depth;
            }
        }

        if (best is null)
            return false;

        best.ContentRoot.RequestDismiss();
        return true;
    }

    /// <summary>锚点离树/释放：会话硬终止（与真实实现同一收口）。</summary>
    public void ClosePopup(PopupAnchorModifierNode node) => TerminateSession(node);

    /// <summary>
    /// 会话硬终止收口（镜像真实实现）：置硬终止位、硬拆除声明层内容、摘状态、级联后代锚点。
    /// 内部关闭（Hide）不走此路。幂等可重复调用。
    /// </summary>
    private void TerminateSession(PopupAnchorModifierNode node)
    {
        node.State.HardClosed = true;
        node.DetachedFromHost = null;
        _openOrder.Remove(node);

        node.ForceTeardownContent?.Invoke();

        if (_states.TryGetValue(node, out var state))
        {
            CancelSlide(state);
            UnsubscribeFollow(node, state);
            _states.Remove(node);
            state.IsOpen = false;
        }

        node.ContentRoot.RestoreCapturedFocus();
        CloseDescendantAnchors(node);
    }

    /// <summary>级联终止登记归属指向本锚点的后代（镜像真实实现：按状态表归属扫描，不走树遍历）。</summary>
    private void CloseDescendantAnchors(PopupAnchorModifierNode node)
    {
        var descendants = new List<PopupAnchorModifierNode>();
        foreach (var anchor in _states.Keys.ToArray())
        {
            if (!ReferenceEquals(anchor, node) && ReferenceEquals(anchor.State.OwnerAnchor, node))
                descendants.Add(anchor);
        }

        foreach (var descendant in descendants)
            TerminateSession(descendant);
    }

    private void Hide(PopupAnchorModifierNode node)
    {
        if (_states.TryGetValue(node, out var state))
        {
            CancelSlide(state);
            state.FrozenCenterY = null;
        }

        var wasOpen = state is not null && state.IsOpen;
        if (wasOpen)
            state!.IsOpen = false;

        _openOrder.Remove(node);

        if (wasOpen)
            node.State.OnClosed?.Invoke();

        // 焦点回打开前位置（镜像真实实现，在真关收口触发，不等下一次量测）。
        node.ContentRoot.RestoreCapturedFocus();

        // 后代锚点级联硬终止（镜像真实实现）：父窗已关，子浮层状态随之失效。
        CloseDescendantAnchors(node);
    }

    private FakeState GetOrCreate(PopupAnchorModifierNode node)
    {
        if (_states.TryGetValue(node, out var existing))
            return existing;

        var state = new FakeState();
        node.DetachedFromHost = ClosePopup;
        Action<Node, InvalidationPhase> handler = (_, _) => QueueSync(node);
        state.FollowHandler = handler;
        _states[node] = state;
        node.ContentRoot.Invalidated += handler;
        node.ContentRoot.State.CaptureExternalFocus = () => ExternalFocusProvider?.Invoke();
        return state;
    }

    private static void UnsubscribeFollow(PopupAnchorModifierNode node, FakeState state)
    {
        if (state.FollowHandler is { } handler)
            node.ContentRoot.Invalidated -= handler;
        state.FollowHandler = null;
    }

    private Rect ComputeHostRect(PopupAnchorModifierNode node, FakeState state)
    {
        if (node.State.PlacementMode == FlyoutPlacementMode.Center || state.OverlayFallback)
            return HostWindowRect(node);

        return HostRectProvider?.Invoke(node) ?? DefaultScreenRect;
    }

    private Rect HostWindowRect(PopupAnchorModifierNode node)
    {
        if (HostWindowRectProvider is { } provider)
            return provider(node);

        var top = node.Host;
        while (top?.Parent is { } parent && !parent.IsTreeRoot)
            top = parent;

        var size = top?.Size ?? new Size(1920, 1080);
        return new Rect(0, 0, size.Width, size.Height);
    }

    private void QueueAllSyncs()
    {
        foreach (var anchor in _states.Keys.ToArray())
            QueueSync(anchor);
    }

    private void QueueSync(PopupAnchorModifierNode anchor)
    {
        if (!_syncQueued.Add(anchor))
            return;

        _posts.Enqueue(() =>
        {
            _syncQueued.Remove(anchor);
            if (_states.ContainsKey(anchor))
                SyncPopup(anchor);
        });
    }

    private void StartSlideWaitLoop(PopupAnchorModifierNode node, FakeState state, Node decorated)
    {
        if (state.SlideWaiting)
            return;
        state.SlideWaiting = true;
        state.SlideCts?.Cancel();
        state.SlideCts?.Dispose();
        var cts = new CancellationTokenSource();
        state.SlideCts = cts;
        _ = SlideWaitLoopAsync(state, decorated, cts.Token);
    }

    private async Task SlideWaitLoopAsync(FakeState state, Node decorated, CancellationToken token)
    {
        try
        {
            // 逐帧等待就绪：真实实现轮询视觉平移（≤120 帧）命中才归零；假实现无视觉树，
            // 以 SlideReadyFrames 帧的等待等价代偿——就绪前挂载偏移保持不变（与真实可观察行为一致）。
            for (var frame = 0; frame < SlideReadyFrames; frame++)
            {
                if (token.IsCancellationRequested)
                    return;

                if (_clock is not null)
                    await _clock.WithFrameNanos(time => time, token);
                else
                    await Task.Yield();
            }

            if (token.IsCancellationRequested)
                return;

            if (decorated.Modifiers.Find<VisualProperties>() is { } visualProps)
            {
                visualProps.TranslationX = 0;
                visualProps.TranslationY = 0;
            }

            decorated.InvalidateDraw();
            state.SlideLaunched = true;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            state.SlideWaiting = false;
        }
    }

    private static void CancelSlide(FakeState state)
    {
        state.SlideCts?.Cancel();
        state.SlideCts?.Dispose();
        state.SlideCts = null;
        state.SlideLaunched = false;
        state.WasOpen = false;
        state.SlideWaiting = false;
    }
}
