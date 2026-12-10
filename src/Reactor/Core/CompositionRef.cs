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

/// <summary>
/// 合成引用（对应 React 的 ref 模式、由 <c>UseCompositionRef</c> 钩子创建）：
/// 经 <c>.CompositionRef(ref)</c> 修饰挂到节点上后，渲染层树同步把该节点的 `CompositionVisual`
/// 直接绑进本引用；此后动画调用直达视觉对象（动画在合成线程执行、不通知 UI 更新），
/// 挂载/卸载时分别回调注册时传入的 mount/unmount（参数即原始 CompositionVisual）。
/// 未绑定时所有动画调用为无操作。Core 只使用 Avalonia.Base 的组合原语（约定见 csproj），不碰控件。
/// </summary>
public sealed class CompositionRef
{
    public CompositionRef(
        Action<CompositionVisual>? mount = null,
        Action<CompositionVisual>? unmount = null)
    {
        MountCallback = mount;
        UnmountCallback = unmount;
    }

    internal Action<CompositionVisual>? MountCallback { get; set; }

    internal Action<CompositionVisual>? UnmountCallback { get; set; }

    internal CompositionVisual? BoundVisual { get; private set; }

    /// <summary>已启动并存活的属性名集合（内部维护；测试与旋转中心恢复用）。</summary>
    internal HashSet<string> ActiveProperties { get; } = new();

    internal bool IsRotationActive => ActiveProperties.Contains("RotationAngle");

    internal bool IsTranslationActive => ActiveProperties.Contains("Translation");

    /// <summary>是否已绑定到某个节点的合成视觉对象。</summary>
    public bool IsAttached => BoundVisual is not null;

    /// <summary>渲染层绑定：记录视觉并触发挂载回调（同视觉重复绑定忽略）。</summary>
    internal void BindVisual(CompositionVisual visual)
    {
        if (ReferenceEquals(BoundVisual, visual))
            return;

        BoundVisual = visual;
        MountCallback?.Invoke(visual);
    }

    /// <summary>渲染层解绑：触发卸载回调并清绑定（在途动画随视觉摘除停播）。</summary>
    internal void UnbindVisual()
    {
        var visual = BoundVisual;
        BoundVisual = null;
        ActiveProperties.Clear();
        if (visual is not null)
            UnmountCallback?.Invoke(visual);
    }

    /// <summary>旋转动画存活时把中心点重设到视觉中心（树同步的常规变换复位会清零它）。</summary>
    internal void ReapplyRotationPivot()
    {
        if (BoundVisual is null)
            return;

        BoundVisual.AnchorPoint = new AvaloniaVector(0, 0);
        BoundVisual.CenterPoint = new AvaloniaVector3D(BoundVisual.Size.X / 2, BoundVisual.Size.Y / 2, 0);
    }

    /// <summary>对标量属性（`Opacity`/`RotationAngle`）播关键帧动画；无规格时按关键帧时长 0 立即落位到最后一帧。</summary>
    public void StartAnimation(string property, IReadOnlyList<CompositionKeyframe> keyframes, AnimationSpec<float>? spec = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(keyframes);
        if (BoundVisual is null)
            return;

        if (property is not ("Opacity" or "RotationAngle"))
            throw new ArgumentException($"不支持的标量合成属性“{property}”（支持：Opacity、RotationAngle）。", nameof(property));
        var easing = ResolveEasing(spec);
        if (property == "RotationAngle")
            ReapplyRotationPivot();

        var animation = BoundVisual.Compositor.CreateScalarKeyFrameAnimation();
        if (spec is not null && CompositionAnimationSpecs.TryResolve(spec, out var resolved))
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
            animation.InsertKeyFrame(keyframe.Offset, keyframe.Value, easing);

        BoundVisual.StartAnimation(property, animation);
        ActiveProperties.Add(property);
    }

    /// <summary>对向量属性（`Translation`/`Scale`）播关键帧动画。</summary>
    public void StartVectorAnimation(string property, IReadOnlyList<CompositionVectorKeyframe> keyframes, AnimationSpec<float>? spec = null)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(keyframes);
        if (BoundVisual is null)
            return;

        if (property is not ("Translation" or "Scale"))
            throw new ArgumentException($"不支持的向量合成属性“{property}”（支持：Translation、Scale）。", nameof(property));
        var easing = ResolveEasing(spec);

        var animation = BoundVisual.Compositor.CreateVector3DKeyFrameAnimation();
        if (spec is not null && CompositionAnimationSpecs.TryResolve(spec, out var resolved))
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

        BoundVisual.StartAnimation(property, animation);
        ActiveProperties.Add(property);
    }

    public void StopAnimation(string property)
    {
        ArgumentNullException.ThrowIfNull(property);
        BoundVisual?.StopAnimation(property);
        ActiveProperties.Remove(property);
    }

    public void StopAllAnimations()
    {
        if (BoundVisual is not null)
        {
            BoundVisual.StopAnimation("Opacity");
            BoundVisual.StopAnimation("Translation");
            BoundVisual.StopAnimation("Scale");
            BoundVisual.StopAnimation("RotationAngle");
        }

        ActiveProperties.Clear();
    }

    /// <summary>直接写入标量基础属性值（停播后复位用，如 `RotationAngle` 归零）。</summary>
    public void SetProperty(string property, float value)
    {
        if (BoundVisual is null)
            return;

        switch (property)
        {
            case "Opacity":
                BoundVisual.Opacity = value;
                break;
            case "RotationAngle":
                BoundVisual.RotationAngle = value;
                break;
            default:
                throw new ArgumentException($"不支持的标量合成属性“{property}”（支持：Opacity、RotationAngle）。", nameof(property));
        }
    }

    /// <summary>
    /// 无限旋转（转圈）：绕视觉中心顺时针无限重复，进度环等场景的现成入口。
    /// Avalonia 的 RotationAngle 正值在屏幕上是逆时针，顺时针需负的关键帧值（0→-360）。
    /// </summary>
    public void StartInfiniteRotation(double durationMs = 2000, Easing? easing = null) =>
        StartAnimation(
            "RotationAngle",
            new[] { new CompositionKeyframe(0f, 0f), new CompositionKeyframe(1f, -360f) },
            new InfiniteRepeatableSpec<float>(
                new TweenSpec<float>((int)Math.Max(1, durationMs), easing: easing ?? EasingFunctions.Linear),
                RepeatMode.Restart));

    static global::Avalonia.Animation.Easings.IEasing ResolveEasing(AnimationSpec<float>? spec)
    {
        if (spec is null)
            return new global::Avalonia.Animation.Easings.LinearEasing();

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
