using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>弹窗内容根（量测完成后可读其根节点尺寸，供摆放计算）。</summary>
        public required CompositionRoot ContentRoot { get; init; }

        /// <summary>已排队待打开（延后到布局帧后执行，避免在排列中同步开窗重入）。</summary>
        public bool OpenQueued { get; set; }
    }

    private readonly CompositionRoot _hostRoot;
    private readonly AvaloniaTextShaper _shaper;
    private readonly Dictionary<PopupNode, PopupState> _states = new();
    private bool _syncing;
    private string? _lastPlacementDiag;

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
        var (contentSize, itemHeights, scrollOffset, frozenCenterY) = EstimateContent(state, node, anchor);
        var rect = node.ComputePlacement(
            anchor,
            new Rect(0, 0, _hostRoot.Bounds.Width, _hostRoot.Bounds.Height),
            contentSize, itemHeights, scrollOffset, frozenCenterY);
        // 摆放已在 Core 算好（含翻面/钳位/居中对齐）：以左上角点锚定、内容向右下展开，
        // Avalonia 自身只剩窗口边缘的最终兜底，不再让它重算模式。
        // 内容含阴影预留边距时窗口左上角须后退一个边距，让窗口内 (边距,边距) 处的内容正落计算位置。
        var margin = node.ShadowMargin;
        popup.PlacementRect = new global::Avalonia.Rect(rect.X - margin, rect.Y - margin, 1, 1);
        if (ScrollDiagnostics.Enabled)
        {
            var diag = $"[popup] present center={node.CenterItemIndex} rect=({rect.X:F0},{rect.Y:F0} {rect.Width:F0}x{rect.Height:F0}) frozenCenterY={(node.PlacementItemCenterY?.ToString("F0") ?? "null")} content={contentSize.Width:F0}x{contentSize.Height:F0}";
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
        var state = new PopupState { Popup = popup, ContentRoot = contentRoot };
        _states[node] = state;
        return state;
    }

    /// <summary>
    /// 摆放计算的内容尺寸/逐项高估算：弹窗树量测完成后读根节点真实尺寸与每项高；
    /// 首开未量测时回落锚点尺寸、居中项高按菜单项最小高 36 估算（后续同步会自动修正）。
    /// </summary>
    static (Size ContentSize, double[]? ItemHeights, double ScrollOffset, double? FrozenCenterY) EstimateContent(
        PopupState state, PopupNode node, Rect anchor)
    {
        var root = state.ContentRoot.Root;
        if (root is null || (root.Size.Width <= 0 && root.Size.Height <= 0))
        {
            // 未量测首帧：按已建结构预估最终落位（居中滚偏移同步预估），避免开窗后跳一次。
            if (node.TryEstimateUnmeasuredContent(
                    new Size(anchor.Width, anchor.Height),
                    out var estimatedSize, out var estimatedHeights, out var estimatedOffset))
            {
                return (estimatedSize, estimatedHeights, estimatedOffset, null);
            }

            var estimated = node.CenterItemIndex >= 0
                ? Enumerable.Repeat(36.0, node.CenterItemIndex + 1).ToArray()
                : null;
            return (new Size(anchor.Width, anchor.Height), estimated, 0, null);
        }

        double[]? heights = null;
        if (node.CenterItemIndex >= 0 && root.Children.Count > 0)
        {
            var panel = PopupNode.ItemsPanelOf(root.Children[0]);
            heights = panel.Children.Select(c => c.MeasuredSize.Height).ToArray();
        }

        // 已量测：摆放走打开沿冻结的项中心位置（滚动/选中变化不漂移），见 PopupNode.PlacementItemCenterY。
        return (root.Size, heights, 0, node.PlacementItemCenterY);
    }
}
