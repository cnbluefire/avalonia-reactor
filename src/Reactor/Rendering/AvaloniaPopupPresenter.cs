using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Platform;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 浮层呈现器（渲染层默认实现，<see cref="IPopupPresenter"/>）：用 Avalonia 的 <see cref="Popup"/> 托管浮层内容。
/// 默认 ShouldUseOverlayLayer=false：桌面平台为单独的非激活弹窗窗（可溢出宿主窗界），单窗口平台
/// （移动/WASM 等不允许多窗口的平台）由 Avalonia 自动回退为窗口内叠层；弹窗窗创建失败时回退叠层重试。
/// 内容是嵌套的 <see cref="CompositionRoot"/>，其根就是浮层节点本身的弹窗树模式。
/// 键盘经 Avalonia 焦点系统路由到弹窗树（焦点陷阱仍由 Core 的浮层节点逻辑负责）。
/// </summary>
internal sealed class AvaloniaPopupPresenter : IPopupPresenter
{
    private sealed class PopupState
    {
        public required Popup Popup { get; init; }

        /// <summary>弹窗内容根（量测完成后可读其根节点尺寸，供摆放计算）。</summary>
        public required CompositionRoot ContentRoot { get; init; }

        /// <summary>已排队待打开（延后到布局帧后执行，避免在排列中同步开窗重入）。</summary>
        public bool OpenQueued { get; set; }

        /// <summary>平台弹窗窗创建失败已回退窗口内叠层（本轮打开内按宿主窗口界钳制）。</summary>
        public bool OverlayFallback { get; set; }
    }

    private readonly CompositionRoot _hostRoot;
    private readonly AvaloniaTextShaper _shaper;
    private readonly Dictionary<PopupAnchorModifierNode, PopupState> _states = new();
    private bool _syncing;
    private string? _lastPlacementDiag;
    private readonly HashSet<PopupAnchorModifierNode> _syncQueued = new();
    private bool _followSubscribed;

    public AvaloniaPopupPresenter(CompositionRoot hostRoot, AvaloniaTextShaper shaper)
    {
        _hostRoot = hostRoot ?? throw new ArgumentNullException(nameof(hostRoot));
        _shaper = shaper ?? throw new ArgumentNullException(nameof(shaper));
    }

    /// <summary>当前是否有模态浮层（焦点陷阱型）打开，供宿主根拦截输入。</summary>
    internal bool HasModalPopup
    {
        get
        {
            foreach (var (node, state) in _states)
            {
                if (node.State.FocusTrapping && node.HasContent && state.Popup.IsOpen)
                    return true;
            }

            return false;
        }
    }

    public void SyncPopup(PopupAnchorModifierNode node)
    {
        // 入参是锚点节点的 popup modifier：开闭看其内容根是否有内容，锚矩形由它按定义解析。
        if (!node.HasContent)
        {
            Hide(node);
            return;
        }

        EnsureFollowSubscriptions();
        var state = GetOrCreate(node);
        var popup = state.Popup;
        popup.PlacementTarget = _hostRoot;
        popup.Placement = PlacementMode.AnchorAndGravity;
        var anchor = node.ResolveAnchorBounds();
        // 钳制界按呈现形态选：独立弹窗窗按屏幕工作区（可溢出宿主窗口，Avalonia 自身的
        // ManagedPopupPositioner 也是按屏幕 WorkingArea 翻转/滑动）；窗口内叠层回退按宿主窗口界；
        // Center 对话框按宿主窗口居中（与屏幕无关）。
        var hostRect = ComputeHostRect(node, state);
        // 显示前测量：内容根未量测时先同步量测一遍（界尺寸作可用空间），摆放永远吃真实尺寸，
        // 不再编造估算（首帧窗口尺寸亦由量测结果经 SizeToContent 得出）。
        if (node.ContentRoot.Size.Width <= 0 && node.ContentRoot.Size.Height <= 0)
        {
            state.ContentRoot.Measure(new global::Avalonia.Size(
                Math.Max(1, hostRect.Width), Math.Max(1, hostRect.Height)));
        }

        var (contentSize, itemHeights, scrollOffset, frozenCenterY) = EstimateContent(state, node, anchor);
        var rect = node.ComputePlacement(
            anchor, hostRect,
            contentSize, itemHeights, scrollOffset, frozenCenterY);
        // 摆放已在 Core 按上述界算好（含翻面/钳位/居中对齐/自定义策略）：以左上角点锚定、内容向右下展开。
        // Popup 的 PlacementConstraintAdjustment 已置 None（见 GetOrCreate），Avalonia 不再按屏幕
        // 二次翻转/滑动/缩放——Core 的界已包含屏幕工作区，二次干预只会让面板偏离锚点并裁阴影。
        // 矩形是排除装饰的面板矩形（定位口径）；窗口含装饰空间，原点回退左上边距落到含装饰的量测框。
        var insets = node.State.DecorationInsets;
        popup.PlacementRect = new global::Avalonia.Rect(rect.X - insets.Left, rect.Y - insets.Top, 1, 1);
        if (ScrollDiagnostics.Enabled)
        {
            var diag = $"[popup] present center={node.State.CenterItemIndex} rect=({rect.X:F0},{rect.Y:F0} {rect.Width:F0}x{rect.Height:F0}) frozenCenterY={(node.State.PlacementItemCenterY?.ToString("F0") ?? "null")} content={contentSize.Width:F0}x{contentSize.Height:F0}";
            if (diag != _lastPlacementDiag)
            {
                _lastPlacementDiag = diag;
                ScrollDiagnostics.Log(diag);
            }
        }
        popup.PlacementAnchor = PopupAnchor.TopLeft;
        popup.PlacementGravity = PopupGravity.BottomRight;
        popup.HorizontalOffset = 0;
        popup.VerticalOffset = 0;
        popup.IsLightDismissEnabled = node.State.IsLightDismissEnabled;
        popup.TakesFocusFromNativeControl = node.State.FocusTrapping;
        if (!popup.IsOpen && !state.OpenQueued)
        {
            // 延后到当前布局帧之后再打开：同步开窗发生在宿主排列中（UpdateTree 调用自 ArrangeOverride），
            // 会与新窗的量测/排列重入冲突（建窗失败或内容错位）。
            state.OpenQueued = true;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                state.OpenQueued = false;
                if (!_states.ContainsKey(node) || !node.HasContent || popup.IsOpen)
                    return;

                _syncing = true;
                try
                {
                    // 每次打开都先试平台弹窗窗：上次回退置的叠层标志不得粘到下次打开（钳制界同步复位）。
                    popup.ShouldUseOverlayLayer = false;
                    state.OverlayFallback = false;
                    popup.IsOpen = true;
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    // 平台弹窗窗创建失败时回退窗口内叠层（内容不溢出宿主窗界）：后续同步改按宿主界钳制。
                    popup.ShouldUseOverlayLayer = true;
                    state.OverlayFallback = true;
                    popup.IsOpen = false;
                    popup.IsOpen = true;
                }
                finally
                {
                    _syncing = false;
                }
            });
        }
    }

    public void ClosePopup(PopupAnchorModifierNode node)
    {
        // 节点离开宿主树：关窗并释放呈现对象。内容根实例本身不回写任何标记（角色终生不变），
        // 其弹窗树随内容宿主关闭而无人再驱动；下次由新配对实例重新建树。
        if (_states.TryGetValue(node, out var state))
        {
            _states.Remove(node);
            _syncing = true;
            try
            {
                state.Popup.IsOpen = false;
                ((global::Avalonia.Controls.ISetLogicalParent)state.Popup).SetParent(null);
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    private void Hide(PopupAnchorModifierNode node)
    {
        if (_states.TryGetValue(node, out var state) && state.Popup.IsOpen)
        {
            _syncing = true;
            try
            {
                state.Popup.IsOpen = false;
            }
            finally
            {
                _syncing = false;
            }
        }

        // 内容根实例保持弹窗树根角色不动（下次打开复用同一状态直接重开窗，无需重assert）。
    }

    private PopupState GetOrCreate(PopupAnchorModifierNode node)
    {
        if (_states.TryGetValue(node, out var existing))
            return existing;

        var contentRoot = new CompositionRoot(_shaper) { SizeToContent = true };
        // 弹窗树根是配对的内容根实例（锚点节点只作宿主树内的定位元素，不入此树）；
        // 跨树焦点桥接线到宿主焦点域（每次求值现取宿主当前 FocusOwner）。
        var popupRoot = node.ContentRoot;
        popupRoot.State.CaptureExternalFocus = () => _hostRoot.FocusOwner?.Focused;
        contentRoot.SetRoot(popupRoot);
        // 内容尺寸变化跟随：内容根任一失效（量测/绘制变化冒泡到根）即合并投递一次重新同步，
        // 按策略重算位置（不依赖宿主重排趟）。
        popupRoot.Invalidated += (_, _) => QueueSync(node);
        var popup = new Popup
        {
            Child = contentRoot,
            OverlayDismissEventPassThrough = false,
            // 默认走平台原生弹窗窗（桌面为非激活弹窗窗、可溢出窗界；单窗口平台自动回退叠层）；
            // 建窗失败时打开回调里回退 ShouldUseOverlayLayer=true。
            ShouldUseOverlayLayer = false,
            // 摆放边界由 Core 按呈现形态算好（屏幕工作区/宿主窗口），禁止 Avalonia 的
            // ManagedPopupPositioner 再翻转/滑动/缩放（其 Resize 会把阴影裁掉、Slide 会拉离锚点）。
            PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None,
        };
        popup.Closed += (_, _) =>
        {
            // 平台侧关闭（轻Dismiss 外点）同步给声明层翻转打开状态；程序化关闭（_syncing）不重复请求。
            if (!_syncing)
                popupRoot.RequestDismiss();
        };
        // 挂到宿主根的逻辑树：PopupRoot 的样式父链经本 Popup 回到宿主窗口，主题（透明背景等）才能生效；
        // 脱离树创建的 Popup 拿不到主题、PopupRoot 背景为默认白色，内容白字白底不可见。
        ((global::Avalonia.Controls.ISetLogicalParent)popup).SetParent(_hostRoot);
        var state = new PopupState { Popup = popup, ContentRoot = contentRoot };
        _states[node] = state;
        return state;
    }

    /// <summary>
    /// 摆放钳制界（宿主坐标系）：独立弹窗窗按屏幕工作区（可溢出宿主窗口，与 WinUI 独立浮层窗一致）；
    /// 叠层回退与 Center 对话框按宿主窗口界；取不到屏幕信息时回落宿主窗口界。
    /// </summary>
    Rect ComputeHostRect(PopupAnchorModifierNode node, PopupState state)
    {
        var hostBounds = new Rect(0, 0, _hostRoot.Bounds.Width, _hostRoot.Bounds.Height);
        if (node.State.PlacementMode == FlyoutPlacementMode.Center || state.OverlayFallback)
            return hostBounds;

        return ScreenWorkingAreaInHostCoords() ?? hostBounds;
    }

    /// <summary>屏幕工作区换算成宿主客户端逻辑坐标矩形（设备像素 ÷ 屏幕缩放，再减宿主原点）。</summary>
    Rect? ScreenWorkingAreaInHostCoords()
    {
        var top = TopLevel.GetTopLevel(_hostRoot);
        if (top is null || top.PlatformImpl is null)
            return null;

        Screen? screen = null;
        try
        {
            screen = top is WindowBase windowBase
                ? top.Screens?.ScreenFromWindow(windowBase)
                : top.Screens?.ScreenFromTopLevel(top);
        }
        catch (ObjectDisposedException)
        {
            return null;
        }

        screen ??= top.Screens?.Primary;
        if (screen is null)
            return null;

        var scale = screen.Scaling > 0 ? screen.Scaling : top.RenderScaling;
        if (scale <= 0)
            return null;

        var origin = global::Avalonia.VisualExtensions.PointToScreen(
            _hostRoot, new global::Avalonia.Point(0, 0));
        var area = screen.WorkingArea;
        return new Rect(
            (area.X - origin.X) / scale,
            (area.Y - origin.Y) / scale,
            area.Width / scale,
            area.Height / scale);
    }

    /// <summary>
    /// 摆放计算的内容尺寸/逐项高：SyncPopup 已先行同步量测内容根，这里读真实尺寸；
    /// 仍为零（空内容等异常形态）时回落锚尺寸兜底，避免零尺寸摆放。
    /// </summary>
    static (Size ContentSize, double[]? ItemHeights, double ScrollOffset, double? FrozenCenterY) EstimateContent(
        PopupState state, PopupAnchorModifierNode node, Rect anchor)
    {
        var root = node.ContentRoot;
        if (root.Size.Width <= 0 && root.Size.Height <= 0)
        {
            var estimated = node.State.CenterItemIndex >= 0
                ? Enumerable.Repeat(36.0, node.State.CenterItemIndex + 1).ToArray()
                : null;
            return (new Size(anchor.Width, anchor.Height), estimated, 0, null);
        }

        double[]? heights = null;
        if (node.State.CenterItemIndex >= 0 && root.Children.Count > 0)
        {
            var panel = PopupNode.ItemsPanelOf(root.Children[0]);
            heights = panel.Children.Select(c => c.MeasuredSize.Height).ToArray();
        }

        // 已量测：摆放走打开沿冻结的项中心位置（滚动/选中变化不漂移），见 PopupState.PlacementItemCenterY。
        return (root.Size, heights, 0, node.State.PlacementItemCenterY);
    }

    /// <summary>
    /// 跟随订阅（一次性，顶层可达时）：宿主窗口移动/缩放与屏幕变化时全部打开的浮层重新同步位置
    ///（自定义策略亦在此重invoke）。窗口移动不会触发宿主布局趟，必须靠事件补。
    /// </summary>
    void EnsureFollowSubscriptions()
    {
        if (_followSubscribed)
            return;

        var top = TopLevel.GetTopLevel(_hostRoot);
        if (top is null)
            return;

        if (top is WindowBase windowBase)
            windowBase.PositionChanged += (_, _) => QueueAllSyncs();
        _hostRoot.SizeChanged += (_, _) => QueueAllSyncs();
        if (top.Screens is { } screens)
            screens.Changed += (_, _) => QueueAllSyncs();
        _followSubscribed = true;
    }

    void QueueAllSyncs()
    {
        foreach (var anchor in _states.Keys.ToArray())
            QueueSync(anchor);
    }

    /// <summary>合并投递一次重新同步（失效事件在量测途中触发，同步重入会打架，故只排队）。</summary>
    void QueueSync(PopupAnchorModifierNode anchor)
    {
        if (!_syncQueued.Add(anchor))
            return;

        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _syncQueued.Remove(anchor);
            if (_states.ContainsKey(anchor))
                SyncPopup(anchor);
        });
    }
}
