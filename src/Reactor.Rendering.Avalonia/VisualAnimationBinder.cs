using System;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Reactor.Core;
using CoreEasing = Reactor.Core.Easing;
using AvaloniaVector3D = Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把图层的纯视觉属性（不透明度、平移、缩放、旋转）以显式组合动画执行。
///
/// 约定（终值先行）：先把基础值写到动画结束点、再启动关键帧动画从当前显示值插向目标，
/// 因此动画完成/停止后都停在结束点、无缝衔接；重定向直接再发一段动画（服务端以当前显示值为起点），不回跳。
/// 支持的规格：Tween 及其 Repeatable/InfiniteRepeatable 包装；Spring 与未知缓动按立即生效处理。
/// 不画布局值（宽度/高度等由 Core 逐帧写），同一属性禁止双驱动。
/// </summary>
internal sealed class VisualAnimationBinder
{
    private readonly Compositor _compositor;

    private ScalarKeyFrameAnimation? _opacityAnimation;
    private Vector3DKeyFrameAnimation? _translationAnimation;
    private Vector3DKeyFrameAnimation? _scaleAnimation;
    private ScalarKeyFrameAnimation? _rotationAnimation;

    private float? _lastOpacity;
    private AvaloniaVector3D? _lastTranslation;
    private AvaloniaVector3D? _lastScale;
    private float? _lastRotation;

    public VisualAnimationBinder(Compositor compositor)
    {
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
    }

    public void ApplyOpacity(CompositionVisual visual, float value, AnimationSpec<float>? spec)
    {
        if (!TryResolve(spec, out var resolved) || MapEasing(resolved.Tween.Easing) is not { } easing)
        {
            Stop(visual, "Opacity", ref _opacityAnimation);
            visual.Opacity = value;
            _lastOpacity = value;
            return;
        }

        if (_lastOpacity == value)
            return;

        visual.Opacity = EndValue(value, _lastOpacity, resolved);
        var animation = _compositor.CreateScalarKeyFrameAnimation();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _opacityAnimation, animation);
        visual.StartAnimation("Opacity", animation);
        _lastOpacity = value;
    }

    public void ApplyTranslation(CompositionVisual visual, AvaloniaVector3D value, AnimationSpec<float>? spec)
    {
        if (!TryResolve(spec, out var resolved) || MapEasing(resolved.Tween.Easing) is not { } easing)
        {
            Stop(visual, "Translation", ref _translationAnimation);
            visual.Translation = value;
            _lastTranslation = value;
            return;
        }

        if (_lastTranslation == value)
            return;

        visual.Translation = EndValue(value, _lastTranslation, resolved);
        var animation = _compositor.CreateVector3DKeyFrameAnimation();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _translationAnimation, animation);
        visual.StartAnimation("Translation", animation);
        _lastTranslation = value;
    }

    public void ApplyScale(CompositionVisual visual, AvaloniaVector3D value, AnimationSpec<float>? spec)
    {
        if (!TryResolve(spec, out var resolved) || MapEasing(resolved.Tween.Easing) is not { } easing)
        {
            Stop(visual, "Scale", ref _scaleAnimation);
            visual.Scale = value;
            _lastScale = value;
            return;
        }

        if (_lastScale == value)
            return;

        visual.Scale = EndValue(value, _lastScale, resolved);
        var animation = _compositor.CreateVector3DKeyFrameAnimation();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _scaleAnimation, animation);
        visual.StartAnimation("Scale", animation);
        _lastScale = value;
    }

    public void ApplyRotation(CompositionVisual visual, float value, AnimationSpec<float>? spec)
    {
        if (!TryResolve(spec, out var resolved) || MapEasing(resolved.Tween.Easing) is not { } easing)
        {
            Stop(visual, "RotationAngle", ref _rotationAnimation);
            visual.RotationAngle = value;
            _lastRotation = value;
            return;
        }

        if (_lastRotation == value)
            return;

        visual.RotationAngle = EndValue(value, _lastRotation, resolved);
        var animation = _compositor.CreateScalarKeyFrameAnimation();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _rotationAnimation, animation);
        visual.StartAnimation("RotationAngle", animation);
        _lastRotation = value;
    }

    /// <summary>停止本绑定器启动过的所有动画（基础值保持终值，停播无缝）。</summary>
    public void StopAll(CompositionVisual visual)
    {
        Stop(visual, "Opacity", ref _opacityAnimation);
        Stop(visual, "Translation", ref _translationAnimation);
        Stop(visual, "Scale", ref _scaleAnimation);
        Stop(visual, "RotationAngle", ref _rotationAnimation);
    }

    /// <summary>该规格能否走组合动画（Tween 系 + 已知缓动）。</summary>
    internal static bool Supports(AnimationSpec<float>? spec) =>
        TryResolve(spec, out var resolved) && MapEasing(resolved.Tween.Easing) is not null;

    private static float EndValue(float value, float? last, Resolved resolved) =>
        resolved.Reverse && !resolved.Infinite && resolved.Iterations % 2 == 0
            ? last ?? value
            : value;

    private static AvaloniaVector3D EndValue(AvaloniaVector3D value, AvaloniaVector3D? last, Resolved resolved) =>
        resolved.Reverse && !resolved.Infinite && resolved.Iterations % 2 == 0
            ? last ?? value
            : value;

    private static bool TryResolve(AnimationSpec<float>? spec, out Resolved resolved)
    {
        switch (spec)
        {
            case TweenSpec<float> tween:
                resolved = new Resolved(tween, 1, false, false);
                return true;
            case RepeatableSpec<float> repeatable when repeatable.Animation is TweenSpec<float> tween:
                resolved = new Resolved(tween, repeatable.Iterations, false, repeatable.RepeatMode == RepeatMode.Reverse);
                return true;
            case InfiniteRepeatableSpec<float> infinite when infinite.Animation is TweenSpec<float> tween:
                resolved = new Resolved(tween, 0, true, infinite.RepeatMode == RepeatMode.Reverse);
                return true;
            default:
                resolved = default;
                return false;
        }
    }

    private readonly record struct Resolved(
        TweenSpec<float> Tween,
        int Iterations,
        bool Infinite,
        bool Reverse);

    private static void Configure(KeyFrameAnimation animation, Resolved resolved)
    {
        // 关键帧动画最短 1ms；0 时长按瞬时处理（时长钳到下限，视觉上等价于立刻到达）。
        animation.Duration = TimeSpan.FromMilliseconds(Math.Max(1, resolved.Tween.DurationMillis));
        animation.DelayTime = TimeSpan.FromMilliseconds(resolved.Tween.DelayMillis);
        animation.IterationBehavior = resolved.Infinite
            ? AnimationIterationBehavior.Forever
            : AnimationIterationBehavior.Count;
        animation.IterationCount = resolved.Infinite ? 1 : Math.Max(1, resolved.Iterations);
        animation.Direction = resolved.Reverse ? PlaybackDirection.Alternate : PlaybackDirection.Normal;
    }

    private static void Replace<T>(ref T? slot, T animation)
        where T : class
    {
        // 旧动画对象直接摘引用：服务端对象随客户端引用释放，不需要显式 Dispose。
        slot = animation;
    }

    private static void Stop<T>(CompositionVisual visual, string property, ref T? slot)
        where T : class
    {
        if (slot is null)
            return;

        visual.StopAnimation(property);
        slot = null;
    }

    /// <summary>
    /// 把 Core 的静态缓动实例映射到 Avalonia 缓动对象。静态实例按引用识别；
    /// 识别不了（自定义委托曲线）时返回 null，绑定器据此走立即生效（不静默换近似曲线）。
    /// </summary>
    internal static IEasing? MapEasing(CoreEasing easing)
    {
        if (ReferenceEquals(easing, EasingFunctions.Linear))
            return new LinearEasing();
        if (ReferenceEquals(easing, EasingFunctions.EaseInOut))
            return new SplineEasing(0.42, 0, 0.58, 1);
        if (ReferenceEquals(easing, EasingFunctions.EaseOut))
            return new SplineEasing(0, 0, 0.58, 1);
        if (ReferenceEquals(easing, EasingFunctions.EaseIn))
            return new SplineEasing(0.42, 0, 1, 1);
        if (ReferenceEquals(easing, EasingFunctions.FastOutSlowIn))
            return new SplineEasing(0.4, 0, 0.2, 1);
        if (ReferenceEquals(easing, EasingFunctions.LinearOutSlowIn))
            return new SplineEasing(0, 0, 0.2, 1);
        if (ReferenceEquals(easing, EasingFunctions.FastOutLinearIn))
            return new SplineEasing(0.4, 0, 1, 1);

        return null;
    }
}
