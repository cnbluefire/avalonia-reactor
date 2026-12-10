using System;

namespace Reactor.Core;

/// <summary>
/// 裂开裁剪动画状态（对应 WinUI <c>SplitOpenThemeAnimation</c> 的真实做法：不是缩放内容，
/// 而是动画裁剪窗高度——溯源 ThemeAnimations.cpp:596：背景目标 ClipScaleY 从闭合比值长到满值、
/// 裁剪原点恒为高度 0.5、内容不缩放）。
/// 本实现以快照路径等价复现：动画进度每帧改面板 <see cref="Clip.Insets"/> 的上下内缩
///（同步时几何按新内缩重建），裁剪窗从枢轴行上下对称长出；内容形状不变、只被窗揭示。
/// 关闭时反向收拢（节点离场期间继续绘制）。无绑定帧钟时按既有空钟契约直接到位。
/// </summary>
public sealed class SplitClipState
{
    /// <summary>裂开/收拢时长（毫秒，对齐 WinUI SplitOpen s_OpenDuration=250）。</summary>
    public const int DurationMillis = 250;

    /// <summary>闭合时裁剪窗高占面板高的比例（WinUI 未设 ClosedLength 时的 closedRatio=0.50）。</summary>
    public const double ClosedRatio = 0.5;

    // 缓动 CubicBezier(0,0,0,1)：WinUI SplitOpen 同款（快入后缓停）。
    private static readonly AnimationSpec<float> Spec =
        new TweenSpec<float>(DurationMillis, 0, EasingFunctions.CubicBezier(0f, 0f, 0f, 1f));

    private readonly Animatable<float, AnimationVector1D> _progress;
    private int _target = -1;

    public SplitClipState(MonotonicFrameClock? clock, double pivotFractionY)
    {
        PivotFractionY = Math.Clamp(pivotFractionY, 0, 1);
        _progress = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
    }

    /// <summary>裂开枢轴行：面板选中项中心在面板高中的占比（裁剪窗以此为中心生长）。</summary>
    public double PivotFractionY { get; }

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

        var target = node.Exiting ? 0 : 1;
        if (target != _target)
        {
            _target = target;
            _ = _progress.AnimateTo(target, Spec);
        }

        var height = scope.SpaceBounds.Height;
        if (height <= 0)
            return;

        var progress = _progress.Value;
        var clipHeight = height * (ClosedRatio + (1 - ClosedRatio) * progress);
        var centerY = PivotFractionY * height;
        var top = Math.Clamp(centerY - clipHeight / 2, 0, height);
        var bottom = Math.Clamp(centerY + clipHeight / 2, 0, height);
        var insets = new Thickness(0, top, 0, height - bottom);
        if (clip.Insets != insets)
            clip.Insets = insets;
    }
}
