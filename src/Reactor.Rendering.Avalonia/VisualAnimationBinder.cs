using System;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using CoreEasing = Reactor.Core.Easing;
using AvaloniaVector = Avalonia.Vector;
using AvaloniaVector3D = Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把图层的纯视觉属性（不透明度、平移、缩放、旋转）以显式组合动画执行�?///
/// 约定（终值先行）：属性变化时先把基础值写到终点、再启动一段关键帧动画从当前显示值插向终点，
/// 因此动画完成/停止后都停在终值、无缝衔接；重定向直接再发一段动画（服务端以当前显示值为起点），不回跳�?/// 不画布局值（宽度/高度等由 Core 逐帧写），同一属性禁止双驱动：本绑定器接管的属性不再走逐帧写�?/// </summary>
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

    public void ApplyOpacity(CompositionVisual visual, float value, TweenSpec<float>? tween)
    {
        if (tween is null || MapEasing(tween.Easing) is not { } easing)
        {
            Stop(visual, "Opacity", ref _opacityAnimation);
            visual.Opacity = value;
            _lastOpacity = value;
            return;
        }

        if (_lastOpacity == value)
            return;

        visual.Opacity = value;
        var animation = _compositor.CreateScalarKeyFrameAnimation();
        Configure(animation, tween);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _opacityAnimation, animation);
        visual.StartAnimation("Opacity", animation);
        _lastOpacity = value;
    }

    public void ApplyTranslation(CompositionVisual visual, AvaloniaVector3D value, TweenSpec<float>? tween)
    {
        if (tween is null || MapEasing(tween.Easing) is not { } easing)
        {
            Stop(visual, "Translation", ref _translationAnimation);
            visual.Translation = value;
            _lastTranslation = value;
            return;
        }

        if (_lastTranslation == value)
            return;

        visual.Translation = value;
        var animation = _compositor.CreateVector3DKeyFrameAnimation();
        Configure(animation, tween);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _translationAnimation, animation);
        visual.StartAnimation("Translation", animation);
        _lastTranslation = value;
    }

    public void ApplyScale(CompositionVisual visual, AvaloniaVector3D value, TweenSpec<float>? tween)
    {
        if (tween is null || MapEasing(tween.Easing) is not { } easing)
        {
            Stop(visual, "Scale", ref _scaleAnimation);
            visual.Scale = value;
            _lastScale = value;
            return;
        }

        if (_lastScale == value)
            return;

        visual.Scale = value;
        var animation = _compositor.CreateVector3DKeyFrameAnimation();
        Configure(animation, tween);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _scaleAnimation, animation);
        visual.StartAnimation("Scale", animation);
        _lastScale = value;
    }

    public void ApplyRotation(CompositionVisual visual, float value, TweenSpec<float>? tween)
    {
        if (tween is null || MapEasing(tween.Easing) is not { } easing)
        {
            Stop(visual, "RotationAngle", ref _rotationAnimation);
            visual.RotationAngle = value;
            _lastRotation = value;
            return;
        }

        if (_lastRotation == value)
            return;

        visual.RotationAngle = value;
        var animation = _compositor.CreateScalarKeyFrameAnimation();
        Configure(animation, tween);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _rotationAnimation, animation);
        visual.StartAnimation("RotationAngle", animation);
        _lastRotation = value;
    }

    /// <summary>停止本绑定器启动过的所有动画并释放其对象（基础值保持终值，停播无缝）�?/summary>
    public void StopAll(CompositionVisual visual)
    {
        Stop(visual, "Opacity", ref _opacityAnimation);
        Stop(visual, "Translation", ref _translationAnimation);
        Stop(visual, "Scale", ref _scaleAnimation);
        Stop(visual, "RotationAngle", ref _rotationAnimation);
    }

    private static void Configure(
        global::Avalonia.Rendering.Composition.Animations.KeyFrameAnimation animation,
        TweenSpec<float> tween)
    {
        // 关键帧动画最�?1ms�? 时长按瞬时处理（时长钳到下限，视觉上等价于立刻到达）�?        animation.Duration = TimeSpan.FromMilliseconds(Math.Max(1, tween.DurationMillis));
        animation.DelayTime = TimeSpan.FromMilliseconds(tween.DelayMillis);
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
    /// �?Core 的静态缓动实例映射到 Avalonia 缓动对象。静态实例按引用识别�?    /// 识别不了（自定义委托曲线）时返回 null，绑定器据此走立即生效（不静默换近似曲线）�?    /// </summary>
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
