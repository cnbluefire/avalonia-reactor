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
    private readonly IVisualAnimationFactory _animations;

    private IVisualAnimation? _opacityAnimation;
    private IVisualAnimation? _translationAnimation;
    private IVisualAnimation? _scaleAnimation;
    private IVisualAnimation? _rotationAnimation;

    private float? _lastOpacity;
    private AvaloniaVector3D? _lastTranslation;
    private AvaloniaVector3D? _lastScale;
    private float? _lastRotation;

    public VisualAnimationBinder(IVisualAnimationFactory animations)
    {
        _animations = animations ?? throw new ArgumentNullException(nameof(animations));
    }

    public void ApplyOpacity(IAnimatedVisual visual, float value, AnimationSpec<float>? spec)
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
        var animation = _animations.CreateScalar();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _opacityAnimation, animation);
        visual.StartAnimation("Opacity", animation);
        _lastOpacity = value;
    }

    public void ApplyTranslation(IAnimatedVisual visual, AvaloniaVector3D value, AnimationSpec<float>? spec)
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
        var animation = _animations.CreateVector3D();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _translationAnimation, animation);
        visual.StartAnimation("Translation", animation);
        _lastTranslation = value;
    }

    public void ApplyScale(IAnimatedVisual visual, AvaloniaVector3D value, AnimationSpec<float>? spec)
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
        var animation = _animations.CreateVector3D();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _scaleAnimation, animation);
        visual.StartAnimation("Scale", animation);
        _lastScale = value;
    }

    public void ApplyRotation(IAnimatedVisual visual, float value, AnimationSpec<float>? spec)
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
        var animation = _animations.CreateScalar();
        Configure(animation, resolved);
        animation.InsertKeyFrame(1f, value, easing);
        Replace(ref _rotationAnimation, animation);
        visual.StartAnimation("RotationAngle", animation);
        _lastRotation = value;
    }

    /// <summary>双轴向量（平移）逐轴插值器入口：见 <see cref="ApplyVectorAxes"/> 合成规则。</summary>
    public void ApplyTranslationAxes(
        IAnimatedVisual visual, AvaloniaVector3D value,
        AnimationSpec<float>? specX, AnimationSpec<float>? specY) =>
        ApplyVectorAxes(visual, "Translation", value, specX, specY,
            ref _translationAnimation, ref _lastTranslation);

    /// <summary>双轴向量（缩放）逐轴插值器入口：见 <see cref="ApplyVectorAxes"/> 合成规则。</summary>
    public void ApplyScaleAxes(
        IAnimatedVisual visual, AvaloniaVector3D value,
        AnimationSpec<float>? specX, AnimationSpec<float>? specY) =>
        ApplyVectorAxes(visual, "Scale", value, specX, specY,
            ref _scaleAnimation, ref _lastScale);

    /// <summary>
    /// 双轴规格能否合成出组合动画（供过渡压制判定的逐通道查询）：
    /// 任一轴规格可解析即真；双轴都可解析但迭代/无限不一致时合成不出、按立即生效处理（返回 false）。
    /// </summary>
    internal static bool SupportsAxis(AnimationSpec<float>? specX, AnimationSpec<float>? specY)
    {
        var hasX = TryResolve(specX, out var rx) && MapEasing(rx.Tween.Easing) is not null;
        var hasY = TryResolve(specY, out var ry) && MapEasing(ry.Tween.Easing) is not null;
        if (!hasX && !hasY)
            return false;

        if (hasX && hasY && !rx.Equals(ry))
            return IsFiniteOnce(rx) && IsFiniteOnce(ry);

        return true;
    }

    static bool IsFiniteOnce(Resolved resolved) => !resolved.Infinite && resolved.Iterations == 1;

    /// <summary>
    /// 双轴向量属性的逐轴插值合成：
    /// 双轴无规格立即写入；双轴规格等值走单动画；单轴可播时另一轴在起始帧直接落终点（关键帧 0 即终点）；
    /// 双轴有限单次但规格不同时按各自延迟/时长合成多关键帧（总时长取较晚结束，逐帧值由 Core 缓动委托求值，延迟取较小者作起始延迟）。
    /// 双轴含重复/无限且不完全一致时合成不出，按立即生效处理。
    /// </summary>
    private void ApplyVectorAxes(
        IAnimatedVisual visual, string property, AvaloniaVector3D value,
        AnimationSpec<float>? specX, AnimationSpec<float>? specY,
        ref IVisualAnimation? slot, ref AvaloniaVector3D? last)
    {
        IEasing? easingX = null;
        IEasing? easingY = null;
        var hasX = TryResolve(specX, out var rx) && (easingX = MapEasing(rx.Tween.Easing)) is not null;
        var hasY = TryResolve(specY, out var ry) && (easingY = MapEasing(ry.Tween.Easing)) is not null;
        if (!hasX && !hasY)
        {
            Stop(visual, property, ref slot);
            SetVector(visual, property, value);
            last = value;
            return;
        }

        if (last == value)
            return;

        var start = last ?? value;
        if (start == value)
        {
            SetVector(visual, property, value);
            last = value;
            return;
        }

        // 双轴同规格或单轴可播：走单动画路径。
        if (hasX && hasY && rx.Equals(ry) || hasX ^ hasY)
        {
            var resolved = hasX ? rx : ry;
            var easing = hasX ? easingX! : easingY!;
            var baseValue = hasX && hasY
                ? EndValue(value, last, resolved)
                : new AvaloniaVector3D(
                    hasX ? EndValue((float)value.X, last is { } lx ? (float)lx.X : null, resolved) : value.X,
                    hasY ? EndValue((float)value.Y, last is { } ly ? (float)ly.Y : null, resolved) : value.Y,
                    value.Z);
            SetVector(visual, property, baseValue);
            var animation = _animations.CreateVector3D();
            Configure(animation, resolved);
            if (hasX && hasY)
            {
                animation.InsertKeyFrame(1f, value, easing);
            }
            else
            {
                var from = new AvaloniaVector3D(
                    hasX ? start.X : value.X,
                    hasY ? start.Y : value.Y,
                    value.Z);
                animation.InsertKeyFrame(0f, from, easing);
                animation.InsertKeyFrame(1f, value, easing);
            }

            Replace(ref slot, animation);
            visual.StartAnimation(property, animation);
            last = value;
            return;
        }

        // 双轴有限单次异规格：关键帧合成。
        if (!IsFiniteOnce(rx) || !IsFiniteOnce(ry))
        {
            Stop(visual, property, ref slot);
            SetVector(visual, property, value);
            last = value;
            return;
        }

        var delayX = rx.Tween.DelayMillis;
        var delayY = ry.Tween.DelayMillis;
        var durX = rx.Tween.DurationMillis;
        var durY = ry.Tween.DurationMillis;
        var globalDelay = Math.Min(delayX, delayY);
        var total = Math.Max(delayX + durX, delayY + durY) - globalDelay;
        if (total <= 0)
        {
            Stop(visual, property, ref slot);
            SetVector(visual, property, value);
            last = value;
            return;
        }

        SetVector(visual, property, value);
        var synth = _animations.CreateVector3D();
        synth.Duration = TimeSpan.FromMilliseconds(Math.Max(1, total));
        synth.DelayTime = TimeSpan.FromMilliseconds(globalDelay);
        synth.DelayBehavior = globalDelay > 0
            ? global::Avalonia.Rendering.Composition.Animations.AnimationDelayBehavior.SetInitialValueBeforeDelay
            : default;
        synth.IterationBehavior = global::Avalonia.Rendering.Composition.Animations.AnimationIterationBehavior.Count;
        synth.IterationCount = 1;

        var times = new SortedSet<int>
        {
            0, delayX - globalDelay, delayX + durX - globalDelay,
            delayY - globalDelay, delayY + durY - globalDelay, total,
        };
        foreach (var time in times)
        {
            var global = time + globalDelay;
            var vx = AxisValueAt(start.X, value.X, delayX, durX, rx.Tween.Easing, global);
            var vy = AxisValueAt(start.Y, value.Y, delayY, durY, ry.Tween.Easing, global);
            var easing = time + globalDelay == delayY + durY && time + globalDelay != delayX + durX
                ? easingY!
                : easingX!;
            synth.InsertKeyFrame(total == 0 ? 1f : time / (float)total,
                new AvaloniaVector3D(vx, vy, value.Z), easing);
        }

        Replace(ref slot, synth);
        visual.StartAnimation(property, synth);
        last = value;
    }

    static double AxisValueAt(double start, double target, int delayMs, int durationMs, CoreEasing easing, int globalMs)
    {
        var local = globalMs - delayMs;
        if (local <= 0)
            return start;
        if (durationMs <= 0 || local >= durationMs)
            return target;
        return start + (target - start) * easing(local / (float)durationMs);
    }

    static void SetVector(IAnimatedVisual visual, string property, AvaloniaVector3D value)
    {
        switch (property)
        {
            case "Translation": visual.Translation = value; break;
            case "Scale": visual.Scale = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(property), property, null);
        }
    }

    /// <summary>
    /// 播放入场：先把基础属性钉在自然值（终点），动画以两个显式关键帧从离场态播回自然值。
    /// 起始显式是因为新建节点没有“当前显示值”可继承。规格不支持组合动画时返回 false，
    /// 调用方按立即生效处理（不静默换近似曲线）。
    /// </summary>
    public bool PlayEnter(
        IAnimatedVisual visual,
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

        var (opacityFactor, translationDelta, scaleFactor, scaleFactorY, splitPivot) = Accumulate(enterTransition, entering: true);
        var played = false;

        if (opacityFactor is not null)
        {
            visual.Opacity = naturalOpacity;
            var animation = _animations.CreateScalar();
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
            var animation = _animations.CreateVector3D();
            Configure(animation, resolved);
            animation.InsertKeyFrame(0f, naturalTranslation + translationDelta, easing);
            animation.InsertKeyFrame(1f, naturalTranslation, easing);
            Replace(ref _translationAnimation, animation);
            visual.StartAnimation("Translation", animation);
            _lastTranslation = naturalTranslation;
            played = true;
        }

        if (scaleFactor != 1f || scaleFactorY != 1f)
        {
            visual.AnchorPoint = new AvaloniaVector(0, 0);
            // 裂开过渡以枢轴行为不动点竖直缩放；普通缩放以视觉中心为不动点
            //（WinUI 模板 RenderTransformOrigin=0.5,0.5，等价 CenterPoint=Size/2）。
            // CenterPoint 按当前视觉尺寸换算，须在播放入场前已同步尺寸。
            visual.CenterPoint = ScaleCenter(visual, splitPivot);
            var initial = new AvaloniaVector3D(
                naturalScale.X * scaleFactor,
                naturalScale.Y * scaleFactor * scaleFactorY,
                naturalScale.Z);
            visual.Scale = naturalScale;
            var animation = _animations.CreateVector3D();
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
        IAnimatedVisual visual,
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

        var (opacityFactor, translationDelta, scaleFactor, scaleFactorY, splitPivot) = Accumulate(exitTransition, entering: false);
        var played = false;

        if (opacityFactor is not null)
        {
            var end = naturalOpacity * opacityFactor.Value;
            visual.Opacity = end;
            var animation = _animations.CreateScalar();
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
            var animation = _animations.CreateVector3D();
            Configure(animation, resolved);
            animation.InsertKeyFrame(1f, end, easing);
            Replace(ref _translationAnimation, animation);
            visual.StartAnimation("Translation", animation);
            _lastTranslation = end;
            played = true;
        }

        if (scaleFactor != 1f || scaleFactorY != 1f)
        {
            visual.AnchorPoint = new AvaloniaVector(0, 0);
            visual.CenterPoint = ScaleCenter(visual, splitPivot);
            var end = new AvaloniaVector3D(
                naturalScale.X * scaleFactor,
                naturalScale.Y * scaleFactor * scaleFactorY,
                naturalScale.Z);
            visual.Scale = end;
            var animation = _animations.CreateVector3D();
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
    /// 把一侧过渡描述折叠成“离场态相对自然值”的五项：不透明度乘子（无淡化时为 null）、
    /// 平移增量、缩放乘子、竖向缩放乘子（裂开）、裂开枢轴行占比（无裂开时为 null）。
    /// 进场从离场态播回、离场播向离场态，共用同一结果。
    /// </summary>
    internal static (float? OpacityFactor, AvaloniaVector3D TranslationDelta, float ScaleFactor, float ScaleFactorY, double? SplitPivotFractionY) Accumulate(
        Transition transition,
        bool entering)
    {
        ArgumentNullException.ThrowIfNull(transition);

        float? opacityFactor = null;
        var translationDelta = default(AvaloniaVector3D);
        var scaleFactor = 1f;
        var scaleFactorY = 1f;
        double? splitPivot = null;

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
                case SplitTransition split:
                    scaleFactorY *= split.FromScaleY;
                    splitPivot = split.PivotFractionY;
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
        return (opacityFactor, translationDelta, scaleFactor, scaleFactorY, splitPivot);
    }

    /// <summary>停止本绑定器启动过的所有动画（基础值保持终值，停播无缝）；终值记录一并清掉，下次同步按当前基值重建。</summary>
    public void StopAll(IAnimatedVisual visual)
    {
        Stop(visual, "Opacity", ref _opacityAnimation);
        Stop(visual, "Translation", ref _translationAnimation);
        Stop(visual, "Scale", ref _scaleAnimation);
        Stop(visual, "RotationAngle", ref _rotationAnimation);
        _lastOpacity = null;
        _lastTranslation = null;
        _lastScale = null;
        _lastRotation = null;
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
        // 解析逻辑与 Core 的 CompositionRef 共用一份实现（CompositionAnimationSpecs），此处仅转接类型。
        if (!CompositionAnimationSpecs.TryResolve(spec, out var coreResolved))
        {
            resolved = default;
            return false;
        }

        resolved = new Resolved(coreResolved.Tween, coreResolved.Iterations, coreResolved.Infinite, coreResolved.Reverse);
        return true;
    }

    internal readonly record struct Resolved(
        TweenSpec<float> Tween,
        int Iterations,
        bool Infinite,
        bool Reverse);

    internal static void Configure(IVisualAnimation animation, Resolved resolved)
    {
        var timing = CompositionAnimationSpecs.Describe(
            new CompositionAnimationSpecs.Resolved(
                resolved.Tween, resolved.Iterations, resolved.Infinite, resolved.Reverse));
        animation.Duration = timing.Duration;
        animation.DelayTime = timing.Delay;
        animation.DelayBehavior = timing.DelayHoldsInitial
            ? global::Avalonia.Rendering.Composition.Animations.AnimationDelayBehavior.SetInitialValueBeforeDelay
            : default;
        animation.IterationBehavior = timing.Infinite
            ? global::Avalonia.Rendering.Composition.Animations.AnimationIterationBehavior.Forever
            : global::Avalonia.Rendering.Composition.Animations.AnimationIterationBehavior.Count;
        animation.IterationCount = timing.Iterations;
        animation.Direction = timing.Reverse
            ? global::Avalonia.Animation.PlaybackDirection.Alternate
            : global::Avalonia.Animation.PlaybackDirection.Normal;
    }

    static AvaloniaVector3D ScaleCenter(IAnimatedVisual visual, double? splitPivot) =>
        splitPivot is { } pivot
            ? new AvaloniaVector3D(0, (float)(pivot * visual.Size.Y), 0)
            : new AvaloniaVector3D((float)(visual.Size.X / 2), (float)(visual.Size.Y / 2), 0);

    private static void Replace<T>(ref T? slot, T animation)
        where T : class
    {
        // 旧动画对象直接摘引用：服务端对象随客户端引用释放，不需要显式 Dispose。
        slot = animation;
    }

    private static void Stop<T>(IAnimatedVisual visual, string property, ref T? slot)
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
    internal static IEasing? MapEasing(CoreEasing easing) =>
        CompositionAnimationSpecs.MapEasing(easing);
}
