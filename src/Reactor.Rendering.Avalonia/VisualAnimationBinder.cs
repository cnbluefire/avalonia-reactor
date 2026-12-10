using System;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Reactor.Core;
using CoreEasing = Reactor.Core.Easing;
using AvaloniaVector = Avalonia.Vector;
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

    /// <summary>
    /// 播放入场：先把基础属性钉在自然值（终点），动画以两个显式关键帧从离场态播回自然值。
    /// 起始显式是因为新建节点没有“当前显示值”可继承。规格不支持组合动画时返回 false，
    /// 调用方按立即生效处理（不静默换近似曲线）。
    /// </summary>
    public bool PlayEnter(
        CompositionVisual visual,
        Transition enterTransition,
        AnimationSpec<float>? spec,
        float naturalOpacity,
        AvaloniaVector3D naturalTranslation,
        AvaloniaVector3D naturalScale)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(enterTransition);

        if (!TryResolve(spec, out var resolved) || MapEasing(resolved.Tween.Easing) is not { } easing)
            return false;

        var (opacityFactor, translationDelta, scaleFactor) = Accumulate(enterTransition, entering: true);
        var played = false;

        if (opacityFactor is not null)
        {
            visual.Opacity = naturalOpacity;
            var animation = _compositor.CreateScalarKeyFrameAnimation();
            Configure(animation, resolved);
            animation.InsertKeyFrame(0f, naturalOpacity * opacityFactor.Value, easing);
            animation.InsertKeyFrame(1f, naturalOpacity, easing);
            Replace(ref _opacityAnimation, animation);
            visual.StartAnimation("Opacity", animation);
            _lastOpacity = naturalOpacity;
            played = true;
        }

        if (translationDelta != default)
        {
            visual.AnchorPoint = new AvaloniaVector(0, 0);
            visual.CenterPoint = default;
            visual.Translation = naturalTranslation;
            var animation = _compositor.CreateVector3DKeyFrameAnimation();
            Configure(animation, resolved);
            animation.InsertKeyFrame(0f, naturalTranslation + translationDelta, easing);
            animation.InsertKeyFrame(1f, naturalTranslation, easing);
            Replace(ref _translationAnimation, animation);
            visual.StartAnimation("Translation", animation);
            _lastTranslation = naturalTranslation;
            played = true;
        }

        if (scaleFactor != 1f)
        {
            visual.AnchorPoint = new AvaloniaVector(0, 0);
            visual.CenterPoint = default;
            var initial = new AvaloniaVector3D(
                naturalScale.X * scaleFactor,
                naturalScale.Y * scaleFactor,
                naturalScale.Z);
            visual.Scale = naturalScale;
            var animation = _compositor.CreateVector3DKeyFrameAnimation();
            Configure(animation, resolved);
            animation.InsertKeyFrame(0f, initial, easing);
            animation.InsertKeyFrame(1f, naturalScale, easing);
            Replace(ref _scaleAnimation, animation);
            visual.StartAnimation("Scale", animation);
            _lastScale = naturalScale;
            played = true;
        }

        return played;
    }

    /// <summary>
    /// 播放离场：基础值直接写入离场终值（终值先行约定），动画只给终点关键帧，
    /// 起点由服务端取当前显示值——入场播到一半被打断离场时不跳变；
    /// 播完停在终值，协调器摘除稍晚一帧也不会闪回自然值。
    /// </summary>
    public bool PlayExit(
        CompositionVisual visual,
        Transition exitTransition,
        AnimationSpec<float>? spec,
        float naturalOpacity,
        AvaloniaVector3D naturalTranslation,
        AvaloniaVector3D naturalScale)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(exitTransition);

        if (!TryResolve(spec, out var resolved) || MapEasing(resolved.Tween.Easing) is not { } easing)
            return false;

        var (opacityFactor, translationDelta, scaleFactor) = Accumulate(exitTransition, entering: false);
        var played = false;

        if (opacityFactor is not null)
        {
            var end = naturalOpacity * opacityFactor.Value;
            visual.Opacity = end;
            var animation = _compositor.CreateScalarKeyFrameAnimation();
            Configure(animation, resolved);
            animation.InsertKeyFrame(1f, end, easing);
            Replace(ref _opacityAnimation, animation);
            visual.StartAnimation("Opacity", animation);
            _lastOpacity = end;
            played = true;
        }

        if (translationDelta != default)
        {
            visual.AnchorPoint = new AvaloniaVector(0, 0);
            visual.CenterPoint = default;
            var end = naturalTranslation + translationDelta;
            visual.Translation = end;
            var animation = _compositor.CreateVector3DKeyFrameAnimation();
            Configure(animation, resolved);
            animation.InsertKeyFrame(1f, end, easing);
            Replace(ref _translationAnimation, animation);
            visual.StartAnimation("Translation", animation);
            _lastTranslation = end;
            played = true;
        }

        if (scaleFactor != 1f)
        {
            visual.AnchorPoint = new AvaloniaVector(0, 0);
            visual.CenterPoint = default;
            var end = new AvaloniaVector3D(
                naturalScale.X * scaleFactor,
                naturalScale.Y * scaleFactor,
                naturalScale.Z);
            visual.Scale = end;
            var animation = _compositor.CreateVector3DKeyFrameAnimation();
            Configure(animation, resolved);
            animation.InsertKeyFrame(1f, end, easing);
            Replace(ref _scaleAnimation, animation);
            visual.StartAnimation("Scale", animation);
            _lastScale = end;
            played = true;
        }

        return played;
    }

    /// <summary>
    /// 把一侧过渡描述折叠成“离场态相对自然值”的三项：不透明度乘子（无淡化时为 null）、
    /// 平移增量、缩放乘子。进场从离场态播回、离场播向离场态，共用同一结果。
    /// </summary>
    internal static (float? OpacityFactor, AvaloniaVector3D TranslationDelta, float ScaleFactor) Accumulate(
        Transition transition,
        bool entering)
    {
        ArgumentNullException.ThrowIfNull(transition);

        float? opacityFactor = null;
        var translationDelta = default(AvaloniaVector3D);
        var scaleFactor = 1f;

        void Visit(Transition current)
        {
            switch (current)
            {
                case FadeTransition:
                    opacityFactor = (opacityFactor ?? 1f) * 0f;
                    break;
                case SlideTransition slide:
                    var distance = (float)slide.Distance;
                    translationDelta += slide.Edge switch
                    {
                        TransitionEdge.Left => new AvaloniaVector3D(-distance, 0, 0),
                        TransitionEdge.Top => new AvaloniaVector3D(0, -distance, 0),
                        TransitionEdge.Right => new AvaloniaVector3D(distance, 0, 0),
                        _ => new AvaloniaVector3D(0, distance, 0),
                    };
                    break;
                case ScaleTransition scale:
                    scaleFactor *= scale.From;
                    break;
                case CombinedTransition combined:
                    Visit(combined.First);
                    Visit(combined.Second);
                    break;
                case AsymmetricTransition asymmetric:
                    Visit(entering ? asymmetric.EnterTransition : asymmetric.ExitTransition);
                    break;
                case DirectionalTransition directional:
                    if ((entering ? directional.EnterTransition : directional.ExitTransition) is { } side)
                        Visit(side);
                    break;
                default:
                    throw new NotSupportedException($"不支持的过渡类型：{current.GetType().Name}");
            }
        }

        Visit(transition);
        return (opacityFactor, translationDelta, scaleFactor);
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

    internal static bool TryResolve(AnimationSpec<float>? spec, out Resolved resolved)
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

    internal readonly record struct Resolved(
        TweenSpec<float> Tween,
        int Iterations,
        bool Infinite,
        bool Reverse);

    internal static void Configure(KeyFrameAnimation animation, Resolved resolved)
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
        if (ReferenceEquals(easing, EasingFunctions.ProgressBarIndeterminate))
            return new SplineEasing(0.4, 0, 0.6, 1);

        return null;
    }
}
