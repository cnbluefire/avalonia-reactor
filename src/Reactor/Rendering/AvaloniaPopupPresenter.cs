using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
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

        /// <summary>已排队待打开（延后到布局帧后执行，避免在排列中同步开窗重入）。</summary>
        public bool OpenQueued { get; set; }
    }

    private readonly CompositionRoot _hostRoot;
    private readonly AvaloniaTextShaper _shaper;
    private readonly Dictionary<PopupNode, PopupState> _states = new();
    private bool _syncing;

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
                if (node.FocusTrapping && node.HasContent && state.Popup.IsOpen)
                    return true;
            }

            return false;
        }
    }

    public void SyncPopup(PopupNode node)
    {
        if (!node.HasContent)
        {
            Hide(node);
            return;
        }

        var state = GetOrCreate(node);
        // 每次打开都重assert弹窗树标记：Hide 关窗时已清除，复用旧状态（GetOrCreate 命中既有）
        // 不走创建路径，不重assert的话量测分支会把本节点当宿主占位（零尺寸）。
        node.IsPopupRoot = true;
        node.IsTreeRoot = true;
        var popup = state.Popup;
        popup.PlacementTarget = _hostRoot;
        popup.Placement = PlacementMode.AnchorAndGravity;
        var anchor = node.AnchorBounds;
        popup.PlacementRect = new global::Avalonia.Rect(anchor.X, anchor.Y, anchor.Width, anchor.Height);
        (popup.PlacementAnchor, popup.PlacementGravity) = MapPlacement(node.Placement);
        popup.HorizontalOffset = node.OffsetX;
        popup.VerticalOffset = node.OffsetY;
        popup.IsLightDismissEnabled = node.DismissOnOutsideClick;
        popup.TakesFocusFromNativeControl = node.FocusTrapping;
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
                    // 每次打开都先试平台弹窗窗：上次回退置的叠层标志不得粘到下次打开。
                    popup.ShouldUseOverlayLayer = false;
                    popup.IsOpen = true;
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    // 平台弹窗窗创建失败时回退窗口内叠层（内容不溢出窗界）。
                    popup.ShouldUseOverlayLayer = true;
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

    public void ClosePopup(PopupNode node)
    {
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

        node.IsPopupRoot = false;
        node.IsTreeRoot = false;
    }

    private void Hide(PopupNode node)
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

        // 关窗后清弹窗树标记（同步关窗已把内容宿主摘下）：宿主量测回到零占位分支，
        // 下次打开由 SyncPopup 重assert；不清的话宿主量测/拦截会一直按弹窗树模式走。
        node.IsPopupRoot = false;
        node.IsTreeRoot = false;
    }

    private PopupState GetOrCreate(PopupNode node)
    {
        if (_states.TryGetValue(node, out var existing))
            return existing;

        var contentRoot = new CompositionRoot(_shaper) { SizeToContent = true };
        node.IsPopupRoot = true;
        contentRoot.SetRoot(node);
        var popup = new Popup
        {
            Child = contentRoot,
            OverlayDismissEventPassThrough = false,
            // 默认走平台原生弹窗窗（桌面为非激活弹窗窗、可溢出窗界；单窗口平台自动回退叠层）；
            // 建窗失败时打开回调里回退 ShouldUseOverlayLayer=true。
            ShouldUseOverlayLayer = false,
        };
        popup.Closed += (_, _) =>
        {
            // 平台侧关闭（轻Dismiss 外点）同步给声明层翻转打开状态；程序化关闭（_syncing）不重复请求。
            if (!_syncing)
                node.RequestDismiss();
        };
        // 挂到宿主根的逻辑树：PopupRoot 的样式父链经本 Popup 回到宿主窗口，主题（透明背景等）才能生效；
        // 脱离树创建的 Popup 拿不到主题、PopupRoot 背景为默认白色，内容白字白底不可见。
        ((global::Avalonia.Controls.ISetLogicalParent)popup).SetParent(_hostRoot);
        var state = new PopupState { Popup = popup };
        _states[node] = state;
        return state;
    }

    // 内容角对齐（Placement 枚举）到 Avalonia 锚点/弹向：
    // Anchor 取锚点矩形的对应角，Gravity 取内容从该点展开的方向（Gravitate 按此偏移）。
    private static (PopupAnchor Anchor, PopupGravity Gravity) MapPlacement(PopupPlacement placement) => placement switch
    {
        PopupPlacement.TopRight => (PopupAnchor.TopRight, PopupGravity.BottomLeft),
        PopupPlacement.BottomLeft => (PopupAnchor.BottomLeft, PopupGravity.TopRight),
        PopupPlacement.BottomRight => (PopupAnchor.BottomRight, PopupGravity.TopLeft),
        PopupPlacement.Center => (PopupAnchor.None, PopupGravity.None),
        _ => (PopupAnchor.TopLeft, PopupGravity.BottomRight),
    };
}
