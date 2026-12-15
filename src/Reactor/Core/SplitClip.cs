using System;

namespace Reactor.Core;

/// <summary>
/// 裂开裁剪动画状态（对应 WinUI <c>SplitOpenThemeAnimation</c> 的真实做法：不是缩放内容，
/// 而是动画裁剪窗高度——溯源 ThemeAnimations.cpp:596：背景目标 ClipScaleY 从闭合比值长到满值、
/// 裁剪原点恒为高度 0.5、内容不缩放）。
/// 本实现以快照路径等价复现：动画进度每帧改面板 <see cref="Clip.Insets"/> 的上下内缩
///（同步时几何按新内缩重建），裁剪窗从枢轴行上下对称长出；内容形状不变、只被窗揭示。
/// 关闭不播收拢：WinUI 选中后直接跳变切除（SplitClose 在组合框上实际不可见），这里保持全开、
/// 由面板的短淡出离场过渡负责消失（见协调器 Exit(Fade)）。无绑定帧钟时按既有空钟契约直接到位。
/// </summary>
public sealed class SplitClipState
{
    /// <summary>裂开时长（毫秒，对齐 WinUI SplitOpen s_OpenDuration=250；离场无收拢）。</summary>
    public const int DurationMillis = 250;

    /// <summary>闭合时裁剪窗高占面板高的比例（WinUI 未设 ClosedLength 时的 closedRatio=0.50）。</summary>
    public const double ClosedRatio = 0.5;

    // 缓动 CubicBezier(0,0,0,1)：WinUI SplitOpen 同款（快入后缓停）。
    private static readonly AnimationSpec<float> Spec =
        new TweenSpec<float>(DurationMillis, 0, EasingFunctions.CubicBezier(0f, 0f, 0f, 1f));

    private readonly Animatable<float, AnimationVector1D> _progress;
    private readonly int _centerItemIndex;
    private readonly double? _pivotYFromTop;
    private int _target = -1;
    private double? _pivotFractionY;

    /// <summary>居中项枢轴（ComboBox）：枢轴行按居中项在面板中的实际位置于首绘时算出并缓存。</summary>
    public SplitClipState(MonotonicFrameClock? clock, int centerItemIndex)
    {
        _centerItemIndex = centerItemIndex;
        _progress = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
    }

    /// <summary>显式枢轴 Y（距裁剪节点顶的像素偏移）：Date/Time 飞层等带中心恒定的面板用——
    /// 与 ComboBox 共用同一动画组件，仅枢轴来源不同（首绘时按节点高换算占比并缓存）。</summary>
    public SplitClipState(MonotonicFrameClock? clock, double pivotYFromTop)
    {
        _centerItemIndex = -1;
        _pivotYFromTop = pivotYFromTop;
        _progress = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
    }

    /// <summary>
    /// 裂开枢轴行：居中项中心在面板视口高中的占比，首帧按实际几何算出后缓存
    ///（量测已先行完成、打开沿的居中滚偏移就位，此刻算才准；合成期估算用的是上次滚动的过期偏移）。
    /// 无滚动视口/项表时回落 0.5。
    /// </summary>
    public double PivotFractionY => _pivotFractionY ?? 0.5;

    double ResolvePivot(Node panelNode, double viewportHeight)
    {
        if (_pivotFractionY is { } cached)
            return cached;

        if (_pivotYFromTop is { } pivotY)
        {
            var explicitPivot = viewportHeight > 0 ? Math.Clamp(pivotY / viewportHeight, 0, 1) : 0.5;
            _pivotFractionY = explicitPivot;
            return explicitPivot;
        }

        var pivot = ComputePivot(panelNode, viewportHeight, _centerItemIndex);
        _pivotFractionY = pivot;
        return pivot;
    }

    /// <summary>
    /// 按当前几何算居中项在本裁剪节点高度中的占比：项中心（视口坐标）+ 视口在本节点中的顶偏移，再除以本节点高。
    /// 裁剪节点可以是面板本体（视口顶偏移 0）或最外装饰层（顶偏移 = 装饰边距），两种口径由此统一。
    /// </summary>
    static double ComputePivot(Node panelNode, double viewportHeight, int centerIndex)
    {
        var pivot = 0.5;
        // 虚拟化面板（无全量项表）：居中项中心按数据索引估算（与 PopupNode 居中滚同口径）。
        if (PopupNode.FindLazyListNode(panelNode) is { } lazy &&
            centerIndex >= 0 && centerIndex < lazy.State.LastItemCount)
        {
            var itemHeight = PopupNode.EstimateVirtualItemHeight(lazy.State, centerIndex);
            // 列表视口坐标（包装内边距在视口外，不重复计；与下方 scroll 分支的视口口径一致）。
            var centerInViewport = lazy.State.EstimateItemStartPx(centerIndex) + itemHeight / 2 - lazy.State.Offset;
            var viewportTopInNode = lazy.Position.Y - panelNode.Position.Y;
            if (viewportHeight > 0)
                pivot = Math.Clamp((viewportTopInNode + centerInViewport) / viewportHeight, 0, 1);

            return pivot;
        }

        var scroll = PopupNode.FindScrollNode(panelNode);
        var itemsNode = PopupNode.ItemsPanelOf(panelNode);
        var items = itemsNode.Children;
        if (scroll is not null && centerIndex >= 0 && centerIndex < items.Count)
        {
            // 与 PopupNode 居中滚同一口径：累计高含列容器上内边距。
            var above = PaddingLookup.TopOf(itemsNode);
            for (var i = 0; i < centerIndex; i++)
                above += items[i].MeasuredSize.Height;

            var centerInViewport = above + items[centerIndex].MeasuredSize.Height / 2 - scroll.State.Offset;
            var viewportTopInNode = scroll.Position.Y - panelNode.Position.Y;
            if (viewportHeight > 0)
                pivot = Math.Clamp((viewportTopInNode + centerInViewport) / viewportHeight, 0, 1);
        }

        return pivot;
    }

    /// <summary>当前展开进度（0 闭合、1 全开；测试用）。</summary>
    public float Progress => _progress.Value;

    /// <summary>
    /// 面板绘制同步委托（实例方法引用保持描述符相等）：按节点离场态定目标值，
    /// 再按当前进度写 Clip 上下内缩。进度读取建立快照观察，动画期间逐帧自动重绘。
    /// </summary>
    public void SyncClip(DrawScope scope)
    {
        var node = scope.Node;
        var clip = node.Modifiers.Find<Clip>();
        if (clip is null)
            return;

        // 离场不收拢：进度恒定在全开（淡出由面板 Exit(Fade) 过渡负责），避免收拢期内容/窗心相对运动。
        if (_target != 1)
        {
            _target = 1;
            _ = _progress.AnimateTo(1, Spec);
        }

        var height = scope.SpaceBounds.Height;
        if (height <= 0)
            return;

        var progress = _progress.Value;
        var centerY = ResolvePivot(node, height) * height;
        // 窗高从闭合比长到“以枢轴为中心覆盖全高”（WinUI finalClipScaleY 按偏移放大同理）：
        // 枢轴偏离中线时全开窗高 2×max(到顶,到底)，保证播完内缩归零、不留残裁。
        var fullHeight = 2 * Math.Max(centerY, height - centerY);
        var clipHeight = height * ClosedRatio + (fullHeight - height * ClosedRatio) * progress;
        var top = Math.Clamp(centerY - clipHeight / 2, 0, height);
        var bottom = Math.Clamp(centerY + clipHeight / 2, 0, height);
        var insets = new Thickness(0, top, 0, height - bottom);
        if (clip.Insets != insets)
            clip.Insets = insets;
    }
}
