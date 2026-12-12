using System;
using System.Collections.Generic;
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
/// 已知简化（不影响时序断言）：无 Avalonia 窗口/屏幕对象——钳制界由 <see cref="HostRectProvider"/>
/// 或默认屏幕矩形给出；失活关闭经 <see cref="SimulateDeactivation"/> 显式触发；
/// 滑动就绪判定以“一帧后”代替真实的视觉平移核对；跨树焦点桥不接线（回落本树搜索）。
/// </summary>
public sealed class FakePopupPresenter : IPopupPresenter
{
    private sealed class FakeState
    {
        public bool IsOpen;
        public bool OpenQueued;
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

    /// <summary>宿主窗口界提供者（Center 模式用）；缺省由锚宿主链顶节点尺寸推导。</summary>
    public Func<PopupAnchorModifierNode, Rect>? HostWindowRectProvider { get; set; }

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
        if (!node.HasContent)
        {
            if (!node.HasExitingDescendant)
                Hide(node);
            return;
        }

        var state = GetOrCreate(node);
        var anchor = node.ResolveAnchorBounds();
        var hostRect = ComputeHostRect(node, state);

        // 显示前测量（与真实实现同口径：界尺寸作可用空间，摆放永远吃真实尺寸）。
        if (node.ContentRoot.Size.Width <= 0 && node.ContentRoot.Size.Height <= 0)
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
                if (!_states.ContainsKey(node) || !node.HasContent || state.IsOpen)
                    return;

                _syncing = true;
                try
                {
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

    public bool RequestDismissFromOutside()
    {
        for (var i = _openOrder.Count - 1; i >= 0; i--)
        {
            var candidate = _openOrder[i];
            if (!_states.TryGetValue(candidate, out var state) || !state.IsOpen)
                continue;
            if (!candidate.State.IsLightDismissEnabled)
                continue;

            candidate.ContentRoot.RequestDismiss();
            return true;
        }

        return false;
    }

    public void ClosePopup(PopupAnchorModifierNode node)
    {
        _openOrder.Remove(node);
        if (_states.TryGetValue(node, out var state))
        {
            CancelSlide(state);
            UnsubscribeFollow(node, state);
            _states.Remove(node);
            state.IsOpen = false;
        }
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
    }

    private FakeState GetOrCreate(PopupAnchorModifierNode node)
    {
        if (_states.TryGetValue(node, out var existing))
            return existing;

        var state = new FakeState();
        Action<Node, InvalidationPhase> handler = (_, _) => QueueSync(node);
        state.FollowHandler = handler;
        _states[node] = state;
        node.ContentRoot.Invalidated += handler;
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
        if (node.State.PlacementMode == FlyoutPlacementMode.Center)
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
            // 一帧后归零：真实实现在此核对视觉平移已就位；假实现无视觉树，以一帧时序等价代偿。
            if (_clock is not null)
                await _clock.WithFrameNanos(time => time, token);
            else
                await Task.Yield();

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
