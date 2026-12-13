using System;
using System.Collections.Generic;
using System.Threading;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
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

        /// <summary>入场滑动是否已发射（挂载偏移已归零、通道过渡播完或进行中；开窗沿/关窗复位）。</summary>
        public bool SlideLaunched;

        /// <summary>上一趟同步时窗口是否已开（开窗沿检测：false→true 时复位发射标志并重写挂载偏移）。</summary>
        public bool WasOpen;

        /// <summary>本次打开的摆放冻结中心位置（首次摆放时按当时估算/偏移算出后钉住，关窗复位）：
        /// 用户滚动/选中变化不让面板漂移。虚拟面板在 EstimateContent 内计算；全量面板不使用。</summary>
        public double? FrozenCenterY;

        /// <summary>等待视觉就绪的滑动等待循环是否在跑。</summary>
        public bool SlideWaiting;

        /// <summary>等待循环取消源（关窗/重开时取消）。</summary>
        public CancellationTokenSource? SlideCts;

        /// <summary>弹窗窗失活订阅登记（窗体实例+处理器；窗体变化时重订阅，关窗解绑）。</summary>
        public WindowBase? DeactivationWindow;
        public EventHandler? DeactivationHandler;
    }


    private readonly CompositionRoot _hostRoot;
    private readonly AvaloniaTextShaper _shaper;
    private readonly Dictionary<PopupAnchorModifierNode, PopupState> _states = new();
    private bool _syncing;
    private string? _lastPlacementDiag;
    private readonly HashSet<PopupAnchorModifierNode> _syncQueued = new();

    /// <summary>打开序（外点关闭找最上层用；开窗时入列、真正关窗/摘除时出列）。</summary>
    private readonly List<PopupAnchorModifierNode> _openOrder = new();
    private bool _followSubscribed;

    public AvaloniaPopupPresenter(CompositionRoot hostRoot, AvaloniaTextShaper shaper)
    {
        _hostRoot = hostRoot ?? throw new ArgumentNullException(nameof(hostRoot));
        _shaper = shaper ?? throw new ArgumentNullException(nameof(shaper));
    }

    /// <summary>测试对照 seam：指定锚点浮层当前是否已真实打开（与测试假呈现器 FakePopupPresenter 同名 API 对照时序）。</summary>
    internal bool IsOpenFor(PopupAnchorModifierNode node) =>
        _states.TryGetValue(node, out var state) && state.Popup.IsOpen;

    /// <summary>测试对照 seam：指定锚点浮层最近一次同步写入的摆放矩形（Avalonia Popup 口径，含装饰原点回退）。</summary>
    internal Rect? PlacementRectFor(PopupAnchorModifierNode node)
    {
        if (!_states.TryGetValue(node, out var state) || state.Popup.PlacementRect is not { } rect)
            return null;
        return new Rect(rect.X, rect.Y, rect.Width, rect.Height);
    }


    /// <summary>当前是否有轻Dismiss 浮层打开（供宿主根抑制底层悬停，见 IPopupPresenter.HasHoverSuppressingPopup）。</summary>
    public bool HasHoverSuppressingPopup =>
        _states.Any(kv => kv.Key.State.IsLightDismissEnabled && kv.Value.Popup.IsOpen);

    /// <summary>当前是否有模态浮层（焦点陷阱型）打开，供宿主根拦截输入。</summary>
    public bool HasModalPopup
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

    // 模态遮罩（ContentDialog 模板 SmokeFill）：焦点陷阱浮层打开时在宿主窗上盖一层 SmokeFillColorDefault。
    // 独立窗模式下用一扇无装饰顶置窗承载（先于弹窗窗显示，保证弹窗在罩上）；叠层回退模式不另盖
    //（内容与宿主同窗，遮罩留待叠层内绘制）。宿主移动/缩放经跟随订阅同步遮罩界，宿主关闭时随之关闭。
    private global::Avalonia.Controls.Window? _smokeWindow;

    bool ShouldShowSmoke(PopupAnchorModifierNode? opening = null)
    {
        foreach (var (node, state) in _states)
        {
            if (node.State.FocusTrapping && !state.OverlayFallback && (state.Popup.IsOpen || state.OpenQueued))
                return true;
        }

        return opening is not null
            && opening.State.FocusTrapping
            && !(_states.TryGetValue(opening, out var openingState) && openingState.OverlayFallback);
    }

    void RefreshSmoke(PopupAnchorModifierNode? opening = null)
    {
        try
        {
            if (!ShouldShowSmoke(opening))
            {
                CloseSmoke();
                return;
            }

            if (TopLevel.GetTopLevel(_hostRoot) is not global::Avalonia.Controls.Window host)
            {
                CloseSmoke();
                return;
            }

            if (_smokeWindow is null)
            {
                _smokeWindow = new global::Avalonia.Controls.Window
                {
                    WindowDecorations = global::Avalonia.Controls.WindowDecorations.None,
                    CanResize = false,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Topmost = true,
                    IsHitTestVisible = false,
                };
                SyncSmokeBounds(host);
                _smokeWindow.Show();
            }
            else
            {
                SyncSmokeBounds(host);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            CloseSmoke();
        }
    }

    void SyncSmokeBounds(global::Avalonia.Controls.Window? host = null)
    {
        if (_smokeWindow is null)
            return;

        host ??= TopLevel.GetTopLevel(_hostRoot) as global::Avalonia.Controls.Window;
        if (host is null)
            return;

        var smoke = ThemeAmbient.Current.SmokeFillColorDefault;
        _smokeWindow.Background = new global::Avalonia.Media.SolidColorBrush(
            global::Avalonia.Media.Color.FromArgb(smoke.A, smoke.R, smoke.G, smoke.B));
        _smokeWindow.Position = host.Position;
        _smokeWindow.Width = host.ClientSize.Width;
        _smokeWindow.Height = host.ClientSize.Height;
    }

    void CloseSmoke()
    {
        if (_smokeWindow is not { } window)
            return;

        _smokeWindow = null;
        try
        {
            window.Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
        }
    }

    public void SyncPopup(PopupAnchorModifierNode node)
    {
        try
        {
            SyncPopupCore(node);
        }
        finally
        {
            RefreshSmoke();
        }
    }

    private void SyncPopupCore(PopupAnchorModifierNode node)
    {
        // 硬终止会话只收口不再开（双通道关闭之二）：声明层真实重开同步会清零硬终止位。
        if (node.State.HardClosed)
        {
            TerminateSession(node);
            return;
        }

        // 入参是锚点节点的 popup modifier：开闭看其内容根是否有内容，锚矩形由它按定义解析。
        if (!node.HasContent)
        {
            // 子树仍有退场保留时等其播完（任意深度）再关窗；内容根无子时该判定恒假，
            // 留此显式闸门保证「退场播完才真正关窗」不依赖子节点数巧合。
            if (!node.HasExitingDescendant)
                Hide(node);
            return;
        }

        EnsureFollowSubscriptions();
        var state = GetOrCreate(node);

        // 父级归属登记：宿主链顶为弹窗树根时其配对锚即父级（级联终止按此找后代，
        // 不依赖关窗时的树形——脱离子树顶非弹窗根时保留旧归属不清）。
        if (node.HostTreeTop() is PopupNode popupTop && popupTop.AnchorModifier is { } owner)
            node.State.OwnerAnchor = owner;

        var popup = state.Popup;
        var (placementTarget, hostRect) = ResolvePlacementSpace(node, state);
        popup.PlacementTarget = placementTarget;
        popup.Placement = PlacementMode.AnchorAndGravity;
        var anchor = node.ResolveAnchorBounds();
        // 锚完全离开宿主窗界（滚出视口/移出窗界）：关闭本级（声明层翻转关态），不再按残留几何摆放。
        if (node.IsAnchorOutsideWindow())
        {
            if (popup.IsOpen || state.OpenQueued)
                node.ContentRoot.RequestDismiss();
            return;
        }

        // 显示前测量：内容根量测失效时先同步量测一遍（界尺寸作可用空间），摆放永远吃真实尺寸，
        // 不再编造估算（首帧窗口尺寸亦由量测结果经 SizeToContent 得出）。失效条件（含内容换尺寸）
        // 而非零尺寸条件——已排列尺寸会跨失效保留，只判零会让重开会话吃上一会话的残留尺寸。
        if (!node.ContentRoot.IsMeasureValid)
        {
            state.ContentRoot.Measure(new global::Avalonia.Size(
                Math.Max(1, hostRect.Width), Math.Max(1, hostRect.Height)));
        }

        var (contentSize, itemHeights, scrollOffset, frozenCenterY) =
            PopupNode.EstimateContentFor(node, anchor, state.FrozenCenterY);
        state.FrozenCenterY = frozenCenterY;
        var rect = node.ComputePlacement(
            anchor, hostRect,
            contentSize, itemHeights, scrollOffset, frozenCenterY);

        // 入场滑动（声明式 VisualProperties 平移通道）：窗口固定在最终岛屿矩形，元素在窗内滑动
        //（窗边天然裁剪溢出部分，与 WinUI PopupThemeTransition 在岛内平移元素一致）。
        // 方向始终纵向：WinUI 所有浮层入场都是上下滑入（含子菜单），无左右滑动。
        // 挂载值必须在首次布局前到位：每趟同步先把偏移写进装饰层的 VisualProperties 节点，
        // 视觉就位（变换已按偏移显示）后由等待循环归零，逐通道过渡插值即滑动动画本身。
        if (node.State.EntranceSlide && node.State.PlacementStrategy is null && node.ContentRoot.Children.Count > 0)
        {
            // 开窗沿复位发射标志：不依赖关窗回调（父级关闭时子级 Hide 可能不再被同步到，标志会粘住导致不再播）。
            if (popup.IsOpen && !state.WasOpen)
            {
                CancelSlide(state);
                state.WasOpen = true;
            }
            else if (!popup.IsOpen)
            {
                state.WasOpen = false;
            }

            var decorated = node.ContentRoot.Children[0];
            if (decorated.Modifiers.Find<VisualProperties>() is { } visualProps)
            {
                var delta = PopupNode.VerticalSlideDeltaFor(rect, anchor);
                if (!state.SlideLaunched && delta != Point.Zero)
                {
                    if (visualProps.TranslationX != delta.X || visualProps.TranslationY != delta.Y)
                    {
                        visualProps.TranslationX = delta.X;
                        visualProps.TranslationY = delta.Y;
                        // 字段直写不走声明层失效：必须显式触发绘制同步，绑定器才会应用新偏移。
                        // 尤其开窗后同步由 Dispatcher 投递驱动（不在排列趟内），无后续趟跟进时
                        // 翻面改写的偏移永远到不了视觉（等待循环盯旧靶 → 面板卡在偏移处空白）。
                        // 只在偏移真变化时写+失效：锚点节点每趟刷新必同步，无条件失效会自激成
                        // 刷新永动循环（同步→失效→刷新→同步…）饿死消息泵。
                        decorated.InvalidateDraw();
                        if (Diag.Popup.Enabled)
                        {
                            var vis = state.ContentRoot.GetNodeVisual(decorated);
                            Diag.Popup.LogInfo(
                                "slide write delta=({DX:F0},{DY:F0}) open={Open} waiting={Waiting} visualT={Visual}",
                                delta.X, delta.Y, popup.IsOpen, state.SlideWaiting,
                                vis is null ? "null" : $"({vis.Translation.X:F0},{vis.Translation.Y:F0})");
                        }
                    }

                    if (popup.IsOpen)
                        StartSlideWaitLoop(node, state, decorated, delta);
                }
            }
        }

        // 摆放已在 Core 按上述界算好（含翻面/钳位/居中对齐/自定义策略）：以左上角点锚定、内容向右下展开。
        // Popup 的 PlacementConstraintAdjustment 已置 None（见 GetOrCreate），Avalonia 不再按屏幕
        // 二次翻转/滑动/缩放——Core 的界已包含屏幕工作区，二次干预只会让面板偏离锚点并裁阴影。
        // 矩形是排除装饰的面板矩形（定位口径）；窗口含装饰空间，原点回退左上边距落到含装饰的量测框。
        var insets = node.State.DecorationInsets;
        popup.PlacementRect = new global::Avalonia.Rect(rect.X - insets.Left, rect.Y - insets.Top, 1, 1);
        if (Diag.Popup.Enabled)
        {
            var diag = $"[popup] present node={System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(node)} center={node.State.CenterItemIndex} rect=({rect.X:F0},{rect.Y:F0} {rect.Width:F0}x{rect.Height:F0}) frozenCenterY={(frozenCenterY?.ToString("F0") ?? "null")} content={contentSize.Width:F0}x{contentSize.Height:F0}";
            if (diag != _lastPlacementDiag)
            {
                _lastPlacementDiag = diag;
                Diag.Popup.LogInfo("{Message}", diag);
            }
        }
        popup.PlacementAnchor = PopupAnchor.TopLeft;
        popup.PlacementGravity = PopupGravity.BottomRight;
        popup.HorizontalOffset = 0;
        popup.VerticalOffset = 0;
        // 关窗所有权在 Core：Avalonia 轻Dismiss 恒关（开启时平台先关窗、Core 的退场保留失去舞台，
        // 外点关闭不播淡出）；外点由宿主根转发 / 窗失活检测后经 RequestDismiss 走声明层翻转。
        popup.IsLightDismissEnabled = false;
        if (popup.IsOpen)
        {
            if (!_openOrder.Contains(node))
                _openOrder.Add(node);
            EnsurePopupDeactivationSubscription(node, state);
        }
        popup.TakesFocusFromNativeControl = node.State.FocusTrapping;
        if (!popup.IsOpen && !state.OpenQueued)
        {
            // 延后到当前布局帧之后再打开：同步开窗发生在宿主排列中（UpdateTree 调用自 ArrangeOverride），
            // 会与新窗的量测/排列重入冲突（建窗失败或内容错位）。
            state.OpenQueued = true;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                state.OpenQueued = false;
                if (!_states.ContainsKey(node) || !node.HasContent || popup.IsOpen || node.State.HardClosed)
                {
                    if (Diag.Popup.Enabled)
                    {
                        Diag.Popup.LogInfo(
                            "diag-popup open-post-skip hasState={HasState} hasContent={HasContent} isOpen={IsOpen} overlay={Overlay}",
                            _states.ContainsKey(node), node.HasContent, popup.IsOpen, popup.ShouldUseOverlayLayer);
                    }

                    return;
                }

                // 模态遮罩必须先于弹窗窗出现（z 序在罩下会被罩盖住）。
                RefreshSmoke(node);
                _syncing = true;
                try
                {
                    // 每次打开都先试平台弹窗窗：上次回退置的叠层标志不得粘到下次打开（钳制界同步复位）。
                    popup.ShouldUseOverlayLayer = false;
                    state.OverlayFallback = false;
                    popup.IsOpen = true;
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
                {
                    // 平台弹窗窗创建失败时回退窗口内叠层（内容不溢出宿主窗界）：后续同步改按宿主界钳制。
                    // 无原生弹窗实现的平台（如 headless）抛 InvalidOperationException，同理回退。
                    popup.ShouldUseOverlayLayer = true;
                    state.OverlayFallback = true;
                    popup.IsOpen = false;
                    popup.IsOpen = true;
                }
                finally
                {
                    _syncing = false;
                }

                // 回退叠层时收回遮罩（ShouldShowSmoke 经 OverlayFallback 判否）。
                RefreshSmoke();

                if (Diag.Popup.Enabled)
                {
                    Diag.Popup.LogInfo(
                        "diag-popup open-post-done isOpen={IsOpen} overlayFallback={OverlayFallback} contentChildren={Children} contentSize={W:F0}x{H:F0}",
                        popup.IsOpen, state.OverlayFallback, node.ContentRoot.Children.Count,
                        node.ContentRoot.Size.Width, node.ContentRoot.Size.Height);
                }

                // 入场滑动必须在开沿立即启动：开窗后宿主不再自动重排，迟到一趟 SyncPopup 才起步动画就丢了。
                if (popup.IsOpen)
                {
                    SyncPopup(node);

                    // 需要键盘的浮层把 Avalonia 焦点放到内容宿主：独立弹窗窗激活后无人聚焦时
                    // 键盘事件进不了任何 CompositionRoot（对话框里按 Tab/Enter 无反应）。
                    FocusContentRoot(node, state);
                }
            });
        }
    }

    /// <summary>
    /// 外点关闭（宿主根转发/宿主失活时调用）：对最上层打开中且允许轻Dismiss 的浮层发请求关闭。
    /// 只翻声明状态——退场保留与真正关窗由后续同步收尾（见 SyncPopup/Hide），不直接关窗。
    /// 返回是否命中（命中时宿主吞掉此次输入，行为与模态守卫一致）。
    /// </summary>
    public bool RequestDismissFromOutside()
    {
        for (var i = _openOrder.Count - 1; i >= 0; i--)
        {
            var candidate = _openOrder[i];
            if (!_states.TryGetValue(candidate, out var state) || !state.Popup.IsOpen)
                continue;
            if (!candidate.State.IsLightDismissEnabled)
                continue;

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
            if (!state.Popup.IsOpen)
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

    /// <summary>弹窗窗失活订阅（开窗后取到窗体挂一次，窗体实例变化时重订阅）：窗失活即点到了浮层之外，发请求关闭。</summary>
    void EnsurePopupDeactivationSubscription(PopupAnchorModifierNode node, PopupState state)
    {
        // 弹窗窗体在窗口模式下是 WindowBase（叠层模式无独立窗体、靠宿主转发）；取不到则跳过，
        // 宿主按下转发与宿主失活仍覆盖主路径。窗体每次开窗可能新建实例，按实例比对重订阅。
        if (TopLevel.GetTopLevel(state.ContentRoot) is not WindowBase popupWindow)
            return;
        if (ReferenceEquals(state.DeactivationWindow, popupWindow))
            return;

        if (state.DeactivationWindow is { } oldWindow && state.DeactivationHandler is { } oldHandler)
            oldWindow.Deactivated -= oldHandler;

        EventHandler handler = (_, _) =>
        {
            if (!_syncing && state.Popup.IsOpen && node.State.IsLightDismissEnabled)
                node.ContentRoot.RequestDismiss();
        };
        popupWindow.Deactivated += handler;
        state.DeactivationWindow = popupWindow;
        state.DeactivationHandler = handler;
    }

    static void UnsubscribeDeactivation(PopupState state)
    {
        if (state.DeactivationWindow is { } window && state.DeactivationHandler is { } handler)
            window.Deactivated -= handler;
        state.DeactivationWindow = null;
        state.DeactivationHandler = null;
    }

    /// <summary>
    /// 节点离开宿主树（或调用方要求释放）：会话硬终止（见 <see cref="TerminateSession"/>）。
    /// 内容根实例本身不回写标记（角色终生不变），下次经声明层真实重开同步清零硬终止位后复用。
    /// </summary>
    public void ClosePopup(PopupAnchorModifierNode node) => TerminateSession(node);

    /// <summary>
    /// 会话硬终止收口（双通道关闭之二）：外部关窗 / 锚点离树 / 所在树消亡 / 父窗级联统一走此路——
    /// 置硬终止位、硬拆除声明层内容（组件效应同趟销毁）、真机关窗、摘状态、级联终止内容树内后代锚点。
    /// 内部关闭（声明翻转→退场播完→Hide）不走此路，配对直接复用下一会话。幂等可重复调用。
    /// </summary>
    private void TerminateSession(PopupAnchorModifierNode node, bool restoreAvaloniaFocus = true)
    {
        // 关窗后 Avalonia 焦点回锚点所在树的根宿主（主树回主宿主、级联回父弹窗内容宿主），
        // 须在硬拆除前解析（拆完树形不在）；级联后代不还：最外层关窗者统一还，避免还给正在关的父窗。
        var returnRoot = restoreAvaloniaFocus && _states.ContainsKey(node)
            ? ResolveFocusReturnRoot(node)
            : null;

        node.State.HardClosed = true;
        _openOrder.Remove(node);
        _syncQueued.Remove(node);

        // 先硬拆除声明层内容：窗还开着，效应清理需要的视觉/节点状态最完整。
        node.ForceTeardownContent?.Invoke();

        if (_states.TryGetValue(node, out var state))
        {
            CancelSlide(state);
            UnsubscribeDeactivation(state);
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

        node.ContentRoot.RestoreCapturedFocus();
        if (returnRoot is not null)
            FocusRoot(returnRoot);
        CloseDescendantAnchors(node);
        RefreshSmoke();
    }

    /// <summary>
    /// 级联终止：登记归属指向本锚点的后代（子浮层）一并硬终止——父窗关闭后其树无人再驱动，
    /// 后代状态留着会被后续跟随同步当活窗复活（双窗叠盖空白的根源）。按状态表归属扫描
    /// （不走内容子树的遍历：真关时声明层可能已把内容摘空，树形届时已不在）。
    /// </summary>
    private void CloseDescendantAnchors(PopupAnchorModifierNode node)
    {
        var descendants = new List<PopupAnchorModifierNode>();
        foreach (var anchor in _states.Keys.ToArray())
        {
            if (!ReferenceEquals(anchor, node) && ReferenceEquals(anchor.State.OwnerAnchor, node))
                descendants.Add(anchor);
        }

        foreach (var descendant in descendants)
            TerminateSession(descendant, restoreAvaloniaFocus: false);
    }

    /// <summary>焦点归还目标：锚点在弹窗树内（级联）且父窗尚开时回父弹窗的内容宿主，否则回主宿主根。</summary>
    CompositionRoot ResolveFocusReturnRoot(PopupAnchorModifierNode node)
    {
        if (node.HostTreeTop() is PopupNode popupTop && popupTop.AnchorModifier is { } owner
            && _states.TryGetValue(owner, out var ownerState) && ownerState.Popup.IsOpen)
            return ownerState.ContentRoot;

        return _hostRoot;
    }

    static void FocusRoot(CompositionRoot root)
    {
        if (!root.IsFocused)
            root.Focus();
    }

    /// <summary>需要键盘才能用的浮层（陷阱对话框 / 轻Dismiss 菜单·下拉·Flyout）开窗要落 Avalonia 焦点；
    /// 纯悬停浮层（Tooltip：两者皆关）不抢焦点。级联子菜单自身轻Dismiss 关闭、靠父窗内容宿主已聚焦承接键盘。</summary>
    static bool WantsKeyboardFocus(PopupAnchorModifierNode node) =>
        node.State.FocusTrapping || node.State.IsLightDismissEnabled;

    void FocusContentRoot(PopupAnchorModifierNode node, PopupState state)
    {
        if (!WantsKeyboardFocus(node) || state.ContentRoot.IsFocused)
            return;

        if (state.ContentRoot.Focus())
            return;

        // 刚开窗时内容可能尚未挂树（Focus 被拒）：下一调度趟补一次，窗已关则放弃。
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (state.Popup.IsOpen && !state.ContentRoot.IsFocused)
                state.ContentRoot.Focus();
        });
    }

    private void Hide(PopupAnchorModifierNode node)
    {
        // 关窗后 Avalonia 焦点回锚点树的根宿主（仅本窗真开过时还，重复 Hide 不抢焦点）；须在关窗前解析。
        var returnRoot = ResolveFocusReturnRoot(node);

        // 关窗复位入场滑动发射标志：下次打开重新写挂载偏移（声明值此时为 0，不复位就永不再播）。
        if (_states.TryGetValue(node, out var closingState))
        {
            CancelSlide(closingState);
            closingState.FrozenCenterY = null;
        }

        PopupState? openState = null;
        if (_states.TryGetValue(node, out var found) && found.Popup.IsOpen)
            openState = found;

        if (openState is not null)
        {
            _syncing = true;
            try
            {
                openState.Popup.IsOpen = false;
            }
            finally
            {
                _syncing = false;
            }
        }

        _openOrder.Remove(node);

        // 真正关窗完成（退场播完后走到这里）：通知声明层做关闭收尾（与请求关闭成对，恰一次）。
        if (openState is not null)
            node.State.OnClosed?.Invoke();

        // 焦点回打开前位置（量测沿恢复在原生窗关后轮不到，关窗收口必须在此确定性触发）；
        // Avalonia 焦点同步回该位置所在树的根宿主，否则逻辑焦点已回、键盘却无人接收。
        node.ContentRoot.RestoreCapturedFocus();
        if (openState is not null)
            FocusRoot(returnRoot);

        if (Diag.Popup.Enabled)
        {
            Diag.Popup.LogInfo(
                "diag-popup hide node={Node} wasOpen={WasOpen} contentChildren={Children}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(node),
                openState is not null, node.ContentRoot.Children.Count);
        }

        // 内容根实例保持弹窗树根角色不动（下次打开复用同一状态直接重开窗，无需重assert）。
        // 后代锚点级联硬终止：父窗已关，其内容树内的子浮层状态随之失效（见 TerminateSession）。
        CloseDescendantAnchors(node);
        RefreshSmoke();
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
        // 全窗共享同一呈现器实例（宿主根的）：状态表跨弹窗窗统一——外点/Escape 兜底才能看见
        // 整条链并选中最深级；弹窗窗各自惰性新建呈现器会让状态按窗分裂（宿主侧只看得见链根）。
        contentRoot.PopupPresenterOverride = this;
        contentRoot.IsPopupContentRoot = true;
        // 一窗一焦点所有者：弹窗树与宿主树共用宿主根的所有者（遍历展开在 FocusOwner 收集侧）。
        contentRoot.SharedFocusOwner = _hostRoot.FocusOwner;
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
            if (Diag.Popup.Enabled)
            {
                Diag.Popup.LogInfo(
                    "diag-popup avalonia-closed node={Node} syncing={Syncing}",
                    System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(node), _syncing);
            }

            // 外部关闭（宿主窗关闭等）：会话硬终止（置位+硬拆除内容与组件效应+级联后代），
            // 再请求声明层翻转打开状态保持组件状态一致；程序化关闭（_syncing）两样都不重复做。
            // 平台轻Dismiss 已恒关，外点不再从这里关窗。
            if (!_syncing)
            {
                TerminateSession(node);
                popupRoot.RequestDismiss();
            }
        };
        // 挂到宿主根的逻辑树：PopupRoot 的样式父链经本 Popup 回到宿主窗口，主题（透明背景等）才能生效；
        // 脱离树创建的 Popup 拿不到主题、PopupRoot 背景为默认白色，内容白字白底不可见。
        ((global::Avalonia.Controls.ISetLogicalParent)popup).SetParent(_hostRoot);
        var state = new PopupState { Popup = popup, ContentRoot = contentRoot };
        _states[node] = state;
        if (Diag.Popup.Enabled)
        {
            Diag.Popup.LogInfo(
                "diag-popup popup-created node={Node} contentChildren={Children} contentSize={W:F0}x{H:F0}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(node),
                popupRoot.Children.Count, popupRoot.Size.Width, popupRoot.Size.Height);
        }

        return state;
    }

    void StartSlideWaitLoop(
        PopupAnchorModifierNode node, PopupState state, Node decorated, Point delta)
    {
        if (state.SlideWaiting)
            return;
        state.SlideWaiting = true;
        state.SlideCts?.Cancel();
        state.SlideCts?.Dispose();
        var cts = new CancellationTokenSource();
        state.SlideCts = cts;
        _ = SlideWaitLoopAsync(node, state, decorated, delta, cts.Token);
    }

    async System.Threading.Tasks.Task SlideWaitLoopAsync(
        PopupAnchorModifierNode node, PopupState state, Node decorated, Point delta, CancellationToken token)
    {
        try
        {
            for (var attempt = 0; attempt < 120 && !token.IsCancellationRequested; attempt++)
            {
                // 先等一帧再判定：同步栈内 attempt=0 命中只代表基值已写入、偏移帧未必呈现过，
                // 立刻归零会让服务端动画从旧呈现值（0）起步、滑动看不见（时好时坏的根因）。
                await _hostRoot.FrameClock.WithFrameNanos(time => time, token);

                var visual = state.ContentRoot.GetNodeVisual(decorated);

                // 目标取实时字段值而非启动时的 delta：两次同步间摆放翻面（锚点移动/宿主移位）
                // 会改写字段（如 −50→+50），盯旧靶永远等不到（面板卡在偏移处空白）。
                var liveProps = decorated.Modifiers.Find<VisualProperties>();
                var wantX = liveProps?.TranslationX ?? delta.X;
                var wantY = liveProps?.TranslationY ?? delta.Y;
                if (visual is not null &&
                    System.Math.Abs(visual.Translation.X - wantX) < 0.5 &&
                    System.Math.Abs(visual.Translation.Y - wantY) < 0.5)
                {
                    if (liveProps is { } visualProps)
                    {
                        visualProps.TranslationX = 0;
                        visualProps.TranslationY = 0;
                    }

                    // 字段直写不走声明层失效，必须显式触发绘制同步，绑定器才会把归零播成插值动画。
                    decorated.InvalidateDraw();
                    state.SlideLaunched = true;
                    if (Diag.Popup.Enabled)
                        Diag.Popup.LogInfo("slide LAUNCH attempt={Attempt}", attempt);
                    return;
                }

                if (Diag.Popup.IsEnabled(DiagLevel.Verbose) && attempt is 0 or 1 or 2 or 5 or 30 or 60 or 90)
                {
                    var visNow = state.ContentRoot.GetNodeVisual(decorated);
                    var vpNow = decorated.Modifiers.Find<VisualProperties>();
                    Diag.Popup.LogVerbose(
                        "slide wait attempt={Attempt} visualT={Visual} field={Field} want=({WantX:F0},{WantY:F0})",
                        attempt,
                        visNow is null ? "null" : $"({visNow.Translation.X:F0},{visNow.Translation.Y:F0})",
                        vpNow is null ? "null" : $"({vpNow.TranslationX:F0},{vpNow.TranslationY:F0})",
                        delta.X, delta.Y);
                }
            }

            if (!token.IsCancellationRequested)
            {
                // 放弃等待也要恢复：滞留挂载偏移会把面板顶出窗口（空白卡住），
                // 归零后由绑定器播为滑入，至少面板可见。
                if (Diag.Popup.Enabled)
                    Diag.Popup.LogInfo("slide GIVEUP-RECOVER zeroing mount offset");

                if (decorated.Modifiers.Find<VisualProperties>() is { } giveUpProps)
                {
                    giveUpProps.TranslationX = 0;
                    giveUpProps.TranslationY = 0;
                }

                decorated.InvalidateDraw();
                state.SlideLaunched = true;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            state.SlideWaiting = false;
        }
    }

    void CancelSlide(PopupState state)
    {
        state.SlideCts?.Cancel();
        state.SlideLaunched = false;
        state.WasOpen = false;
    }

    /// <summary>
    /// 摆放坐标系解析：锚点在主树时目标为主宿主根；在某弹窗树内（级联）时目标为该弹窗的内容宿主根，
    /// 锚矩形（该树本地坐标）与钳制界（按目标根换算的屏幕工作区/窗口界）同系。
    /// 全窗共享呈现器后若一律按主根坐标系摆放，级联窗口会按主窗原点错位漂移。
    /// 钳制界按呈现形态选：独立弹窗窗按屏幕工作区（可溢出宿主窗口，与 WinUI 独立浮层窗一致）；
    /// 叠层回退与 Center 对话框按目标窗口界；取不到屏幕信息时回落目标窗口界。
    /// </summary>
    (CompositionRoot Target, Rect HostRect) ResolvePlacementSpace(PopupAnchorModifierNode node, PopupState state)
    {
        var target = _hostRoot;
        if (node.HostTreeTop() is PopupNode popupTop && popupTop.AnchorModifier is { } owner
            && _states.TryGetValue(owner, out var ownerState))
        {
            target = ownerState.ContentRoot;
        }

        var hostRect = node.State.PlacementMode == FlyoutPlacementMode.Center || state.OverlayFallback
            ? new Rect(0, 0, target.Bounds.Width, target.Bounds.Height)
            : ScreenWorkingAreaInHostCoords(target) ?? new Rect(0, 0, target.Bounds.Width, target.Bounds.Height);
        return (target, hostRect);
    }

    /// <summary>屏幕工作区换算成目标根客户端逻辑坐标矩形（设备像素 ÷ 屏幕缩放，再减目标根原点）。</summary>
    Rect? ScreenWorkingAreaInHostCoords(CompositionRoot relativeTo)
    {
        var top = TopLevel.GetTopLevel(relativeTo);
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
            relativeTo, new global::Avalonia.Point(0, 0));
        var area = screen.WorkingArea;
        return new Rect(
            (area.X - origin.X) / scale,
            (area.Y - origin.Y) / scale,
            area.Width / scale,
            area.Height / scale);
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
            windowBase.PositionChanged += (_, _) => { QueueAllSyncs(); SyncSmokeBounds(); };
        // 宿主窗失活（切换到其它应用/窗口）：打开中的轻Dismiss 浮层请求关闭（镜像 Avalonia 自身信号，
        // 平台轻Dismiss 已关、关闭统一走声明层翻转 + 退场保留）。top 为 WindowBase 时可用公共事件。
        if (top is WindowBase hostWindow)
            hostWindow.Deactivated += (_, _) => RequestDismissFromOutside();
        if (top is global::Avalonia.Controls.Window hostWin)
            hostWin.Closed += (_, _) => CloseSmoke();
        _hostRoot.SizeChanged += (_, _) => { QueueAllSyncs(); SyncSmokeBounds(); };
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
