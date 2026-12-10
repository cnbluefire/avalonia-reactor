using System;
using System.Collections.Generic;
using Avalonia.Animation;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using AvaloniaVector = global::Avalonia.Vector;
using AvaloniaVector3D = global::Avalonia.Vector3D;

namespace Reactor.Core;

/// <summary>标量属性关键帧（偏移 0..1 → 值）。</summary>
public readonly record struct CompositionKeyframe(float Offset, float Value);

/// <summary>向量属性关键帧（偏移 0..1 → 三维向量值）。</summary>
public readonly record struct CompositionVectorKeyframe(float Offset, AnimationVector3D Value);

/// <summary>
/// 合成动画规格解析共享实现（Core 持有，渲染层绑定器复用）：把 Tween 系规格解析为
/// 时长/迭代/方向并配置到 Avalonia 关键帧动画，缓动按已知静态实例映射。
/// </summary>
internal static class CompositionAnimationSpecs
{
    internal readonly record struct Resolved(
        TweenSpec<float> Tween,
        int Iterations,
        bool Infinite,
        bool Reverse);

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

    /// <summary>把 Core 的静态缓动实例映射到 Avalonia 缓动对象（识别不了返回 null）。</summary>
    internal static global::Avalonia.Animation.Easings.IEasing? MapEasing(Easing easing)
    {
        if (ReferenceEquals(easing, EasingFunctions.Linear))
            return new global::Avalonia.Animation.Easings.LinearEasing();
        if (ReferenceEquals(easing, EasingFunctions.EaseInOut))
            return new global::Avalonia.Animation.Easings.SplineEasing(0.42, 0, 0.58, 1);
        if (ReferenceEquals(easing, EasingFunctions.EaseOut))
            return new global::Avalonia.Animation.Easings.SplineEasing(0, 0, 0.58, 1);
        if (ReferenceEquals(easing, EasingFunctions.EaseIn))
            return new global::Avalonia.Animation.Easings.SplineEasing(0.42, 0, 1, 1);
        if (ReferenceEquals(easing, EasingFunctions.FastOutSlowIn))
            return new global::Avalonia.Animation.Easings.SplineEasing(0.4, 0, 0.2, 1);
        if (ReferenceEquals(easing, EasingFunctions.LinearOutSlowIn))
            return new global::Avalonia.Animation.Easings.SplineEasing(0, 0, 0.2, 1);
        if (ReferenceEquals(easing, EasingFunctions.FastOutLinearIn))
            return new global::Avalonia.Animation.Easings.SplineEasing(0.4, 0, 1, 1);
        if (ReferenceEquals(easing, EasingFunctions.ProgressBarIndeterminate))
            return new global::Avalonia.Animation.Easings.SplineEasing(0.4, 0, 0.6, 1);

        return null;
    }
}

/// <summary>合成引用绑定变化的类型（见 <see cref="CompositionRefChange"/>）。</summary>
public enum CompositionRefUpdateType
{
    /// <summary>绑定到新视觉（<see cref="CompositionRefChange.NewVisual"/>）；挂载时尺寸可能未定（量测前同步），尺寸相关的配置请在 Resized 时做。</summary>
    Mounted,

    /// <summary>已绑定视觉的尺寸变化（含挂载后首次量出尺寸：0 → 真实尺寸）。</summary>
    Resized,

    /// <summary>与视觉解绑（<see cref="CompositionRefChange.OldVisual"/> 为离开的视觉）。</summary>
    Unmounted,
}

/// <summary>
/// 一次合成引用绑定变化的事件载体：回调方据 <see cref="Type"/> 分支，
/// Mounted 时读 NewVisual、Unmounted 时读 OldVisual、Resized 时 OldVisual 与 NewVisual 相同且 OldSize/NewSize 给出变化（也可直接读 NewVisual.Size）。
/// </summary>
public readonly record struct CompositionRefChange(
    CompositionRefUpdateType Type,
    CompositionVisual? OldVisual,
    CompositionVisual? NewVisual,
    AvaloniaVector OldSize,
    AvaloniaVector NewSize);

/// <summary>
/// 合成引用（对应 React 的 ref 模式、由 <c>UseCompositionRef</c> 钩子创建）：
/// 经 <c>.CompositionRef(ref)</c> 修饰挂到节点上后，渲染层树同步把该节点的 `CompositionVisual`
/// 直接绑进本引用，绑定/尺寸变化/解绑统一通过一个变化回调（<see cref="CompositionRefChange"/>）报告，
/// 回调里用原始 CompositionVisual 直接操作 Avalonia 组合 API。本类本身不提供动画方法。
/// Core 只使用 Avalonia.Base 的组合原语（约定见 csproj），不碰控件。
/// </summary>
public sealed class CompositionRef
{
    public CompositionRef(Action<CompositionRefChange>? onChange = null)
    {
        ChangeCallback = onChange;
    }

    internal Action<CompositionRefChange>? ChangeCallback { get; set; }

    // 上次已通知的视觉尺寸（挂载时即记录为基线；之后每次变化触发 Resized 并刷新）。
    private AvaloniaVector _lastNotifiedSize;

    internal CompositionVisual? BoundVisual { get; private set; }

    /// <summary>是否已绑定到某个节点的合成视觉对象。</summary>
    public bool IsAttached => BoundVisual is not null;

    /// <summary>
    /// 旋转枢轴比例（分量为视觉尺寸的比例，如中心为 (0.5, 0.5)）：由动画启动方在起播时声明，
    /// 渲染层同步每趟按当前尺寸落回 CenterPoint。挂载时视觉尺寸可能还没量出来（宿主预同步）、
    /// 事后尺寸也可能变化，绝对枢轴会过期，故枢轴以比例形式在引用上声明、由同步统一兑现。
    /// </summary>
    public AvaloniaVector? PivotFraction { get; set; }

    /// <summary>按声明的枢轴比例把当前视觉的 CenterPoint 落回（未声明则无操作）。</summary>
    internal void ApplyPivotFraction(CompositionVisual visual)
    {
        if (PivotFraction is { } fraction)
            visual.CenterPoint = new AvaloniaVector3D(
                fraction.X * visual.Size.X, fraction.Y * visual.Size.Y, 0);
    }

    /// <summary>渲染层绑定：记录视觉并发出 Mounted 变化（同视觉重复绑定忽略）。</summary>
    internal void BindVisual(CompositionVisual visual)
    {
        if (ReferenceEquals(BoundVisual, visual))
            return;

        var old = BoundVisual;
        BoundVisual = visual;
        PivotFraction = null;
        _lastNotifiedSize = visual.Size;
        ChangeCallback?.Invoke(new CompositionRefChange(
            CompositionRefUpdateType.Mounted, old, visual, old?.Size ?? default, visual.Size));
    }

    /// <summary>渲染层解绑：发出 Unmounted 变化并清绑定（在途动画随视觉摘除停播）。</summary>
    internal void UnbindVisual()
    {
        var visual = BoundVisual;
        BoundVisual = null;
        PivotFraction = null;
        if (visual is not null)
        {
            _lastNotifiedSize = default;
            ChangeCallback?.Invoke(new CompositionRefChange(
                CompositionRefUpdateType.Unmounted, visual, null, visual.Size, default));
        }
    }

    /// <summary>
    /// 渲染层尺寸同步后调用：已绑定视觉的尺寸与上次通知不同则发出 Resized 变化。
    /// 挂载时尺寸为 0 的场景，量测出真实尺寸后的首趟同步会在这里补发。
    /// </summary>
    internal void NotifyResized(CompositionVisual visual)
    {
        if (!ReferenceEquals(BoundVisual, visual) || visual.Size.Equals(_lastNotifiedSize))
            return;

        var oldSize = _lastNotifiedSize;
        _lastNotifiedSize = visual.Size;
        ChangeCallback?.Invoke(new CompositionRefChange(
            CompositionRefUpdateType.Resized, visual, visual, oldSize, visual.Size));
    }
}

/// <summary>
/// 内部动画助手（进度等 Core 控件用）：直接对 CompositionVisual 启停关键帧动画。
/// 用户侧不需要它——UseCompositionRef 的变化回调直接拿 CompositionVisual 自行操作即可。
/// </summary>
internal static class CompositionAnimations
{
    internal static void SetRotationPivot(CompositionVisual visual)
    {
        visual.AnchorPoint = new AvaloniaVector(0, 0);
        visual.CenterPoint = new AvaloniaVector3D(visual.Size.X / 2, visual.Size.Y / 2, 0);
    }

    /// <summary>
    /// 绕视觉中心顺时针无限旋转。注意 RotationAngle 的单位是弧度（同 WinUI Composition），一圈是 2π 不是 360。
    /// </summary>
    internal static void StartRotation(CompositionVisual visual, double durationMs)
    {
        SetRotationPivot(visual);
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(Math.Max(1, durationMs));
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        animation.IterationCount = 1;
        animation.Direction = PlaybackDirection.Normal;
        var easing = new global::Avalonia.Animation.Easings.LinearEasing();
        animation.InsertKeyFrame(0f, 0f, easing);
        animation.InsertKeyFrame(1f, (float)(2 * Math.PI), easing);
        visual.StartAnimation("RotationAngle", animation);
    }

    internal static void StartTranslation(
        CompositionVisual visual,
        IReadOnlyList<CompositionVectorKeyframe> keyframes,
        AnimationSpec<float> spec)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(keyframes);
        ArgumentNullException.ThrowIfNull(spec);
        var easing = ResolveEasing(spec);
        var animation = visual.Compositor.CreateVector3DKeyFrameAnimation();
        if (CompositionAnimationSpecs.TryResolve(spec, out var resolved))
        {
            CompositionAnimationSpecs.Configure(animation, resolved);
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

        visual.StartAnimation("Translation", animation);
    }

    internal static void Stop(CompositionVisual visual, string property) =>
        visual.StopAnimation(property);

    static global::Avalonia.Animation.Easings.IEasing ResolveEasing(AnimationSpec<float> spec)
    {
        if (!CompositionAnimationSpecs.TryResolve(spec, out var resolved))
            throw new NotSupportedException("仅 Tween 系规格（含重复包装）可走合成动画；Spring 等请在 UI 线程用 Animatable 驱动。");

        return CompositionAnimationSpecs.MapEasing(resolved.Tween.Easing)
            ?? throw new NotSupportedException("该缓动曲线无法映射到合成动画（仅支持已知静态缓动）。");
    }
}

/// <summary>
/// 合成引用绑定节点：把 <see cref="CompositionRef"/> 挂到宿主节点上，渲染层同步时把该节点的合成视觉绑进引用。
/// 本身不绘制、不处理输入，纯粹是绑定通道。
/// </summary>
public sealed class CompositionRefModifierNode : ModifierNode
{
    public CompositionRefModifierNode(CompositionRef reference) =>
        Ref = reference ?? throw new ArgumentNullException(nameof(reference));

    public CompositionRef Ref { get; set; }
}

/// <summary><see cref="CompositionRefModifierNode"/> 的不可变描述符。</summary>
public sealed class CompositionRefElement : ModifierNodeElement<CompositionRefModifierNode>
{
    public CompositionRefElement(CompositionRef reference) =>
        Ref = reference ?? throw new ArgumentNullException(nameof(reference));

    public CompositionRef Ref { get; }

    protected override CompositionRefModifierNode Create() => new(Ref);

    protected override void Update(CompositionRefModifierNode node) => node.Ref = Ref;

    public override bool Equals(object? obj) =>
        obj is CompositionRefElement other && ReferenceEquals(other.Ref, Ref);

    public override int GetHashCode() => Ref.GetHashCode();
}