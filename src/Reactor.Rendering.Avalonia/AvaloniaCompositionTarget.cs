using System;
using System.Collections.Generic;
using Avalonia.Animation;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Reactor.Core;
using AvaloniaVector = global::Avalonia.Vector;
using AvaloniaVector3D = global::Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 合成目标（<see cref="ICompositionTarget"/> 的 Avalonia 实现）：对单个节点的合成视觉对象直接启停关键帧动画，
/// 动画在服务端（合成线程）推进，不经过 UI 线程、不产生失效通知。支持 Tween 系规格（含无限重复）；
/// Spring/未知缓动与未知属性名快速失败（不静默换近似曲线）。
/// </summary>
internal sealed class AvaloniaCompositionTarget : ICompositionTarget
{
    private readonly CompositionVisual _visual;
    private readonly Compositor _compositor;
    private readonly HashSet<string> _activeProperties = new();

    internal AvaloniaCompositionTarget(CompositionVisual visual, Compositor compositor)
    {
        _visual = visual ?? throw new ArgumentNullException(nameof(visual));
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
    }

    /// <summary>目标视觉对象（绑定重置/测试断言用）。</summary>
    internal CompositionVisual Visual => _visual;

    internal bool IsRotationActive => _activeProperties.Contains("RotationAngle");

    internal bool IsTranslationActive => _activeProperties.Contains("Translation");

    public void StartAnimation(string property, IReadOnlyList<CompositionKeyframe> keyframes, AnimationSpec<float>? spec = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(keyframes);
        if (property is not ("Opacity" or "RotationAngle"))
            throw new ArgumentException($"不支持的标量合成属性“{property}”（支持：Opacity、RotationAngle）。", nameof(property));
        var easing = ResolveEasing(spec);
        if (property == "RotationAngle")
            ReapplyRotationPivot();

        var animation = _compositor.CreateScalarKeyFrameAnimation();
        if (spec is not null && VisualAnimationBinder.TryResolve(spec, out var resolved))
        {
            VisualAnimationBinder.Configure(animation, resolved);
        }
        else
        {
            animation.Duration = TimeSpan.FromMilliseconds(1);
            animation.IterationBehavior = AnimationIterationBehavior.Count;
            animation.IterationCount = 1;
            animation.Direction = PlaybackDirection.Normal;
        }

        foreach (var keyframe in keyframes)
            animation.InsertKeyFrame(keyframe.Offset, keyframe.Value, easing);

        _visual.StartAnimation(property, animation);
        _activeProperties.Add(property);
    }

    public void StartVectorAnimation(string property, IReadOnlyList<CompositionVectorKeyframe> keyframes, AnimationSpec<float>? spec = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(keyframes);
        if (property is not ("Translation" or "Scale"))
            throw new ArgumentException($"不支持的向量合成属性“{property}”（支持：Translation、Scale）。", nameof(property));
        var easing = ResolveEasing(spec);

        var animation = _compositor.CreateVector3DKeyFrameAnimation();
        if (spec is not null && VisualAnimationBinder.TryResolve(spec, out var resolved))
        {
            VisualAnimationBinder.Configure(animation, resolved);
        }
        else
        {
            animation.Duration = TimeSpan.FromMilliseconds(1);
            animation.IterationBehavior = AnimationIterationBehavior.Count;
            animation.IterationCount = 1;
            animation.Direction = PlaybackDirection.Normal;
        }

        foreach (var keyframe in keyframes)
        {
            var v = keyframe.Value;
            animation.InsertKeyFrame(keyframe.Offset, new AvaloniaVector3D(v.X, v.Y, v.Z), easing);
        }

        _visual.StartAnimation(property, animation);
        _activeProperties.Add(property);
    }

    public void StopAnimation(string property)
    {
        ArgumentNullException.ThrowIfNull(property);
        _visual.StopAnimation(property);
        _activeProperties.Remove(property);
    }

    public void StopAllAnimations()
    {
        _visual.StopAnimation("Opacity");
        _visual.StopAnimation("Translation");
        _visual.StopAnimation("Scale");
        _visual.StopAnimation("RotationAngle");
        _activeProperties.Clear();
    }

    /// <summary>
    /// 旋转动画存活时把中心点重设到视觉中心。树同步的常规变换复位会把 CenterPoint 清零，
    /// 因此每次同步后由树调用本方法恢复，保证旋转绕中心而不是绕左上角公转。
    /// </summary>
    internal void ReapplyRotationPivot()
    {
        _visual.AnchorPoint = new AvaloniaVector(0, 0);
        _visual.CenterPoint = new AvaloniaVector3D(_visual.Size.X / 2, _visual.Size.Y / 2, 0);
    }

    public void SetProperty(string property, float value)
    {
        switch (property)
        {
            case "Opacity":
                _visual.Opacity = value;
                break;
            case "RotationAngle":
                _visual.RotationAngle = value;
                break;
            default:
                throw new ArgumentException($"不支持的标量合成属性“{property}”（支持：Opacity、RotationAngle）。", nameof(property));
        }
    }

    static global::Avalonia.Animation.Easings.IEasing ResolveEasing(AnimationSpec<float>? spec)
    {
        if (spec is null)
            return new global::Avalonia.Animation.Easings.LinearEasing();

        if (!VisualAnimationBinder.TryResolve(spec, out var resolved))
            throw new NotSupportedException("仅 Tween 系规格（含重复包装）可走合成动画；Spring 等请在 UI 线程用 Animatable 驱动。");

        return VisualAnimationBinder.MapEasing(resolved.Tween.Easing)
            ?? throw new NotSupportedException("该缓动曲线无法映射到合成动画（仅支持已知静态缓动）。");
    }
}
