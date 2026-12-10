using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>标量属性关键帧（偏移 0..1 → 值）。</summary>
public readonly record struct CompositionKeyframe(float Offset, float Value);

/// <summary>向量属性关键帧（偏移 0..1 → 三维向量值）。</summary>
public readonly record struct CompositionVectorKeyframe(float Offset, AnimationVector3D Value);

/// <summary>
/// 合成目标（渲染层实现）：对单个节点的合成视觉对象直接启动/停止关键帧动画，
/// 动画在合成线程执行、不产生 UI 线程通知（不走快照状态、不触发重组）。
/// 属性名为合成器属性名：标量 `Opacity`/`RotationAngle`，向量 `Translation`/`Scale`。
/// </summary>
public interface ICompositionTarget
{
    void StartAnimation(string property, IReadOnlyList<CompositionKeyframe> keyframes, AnimationSpec<float>? spec = null);

    void StartVectorAnimation(string property, IReadOnlyList<CompositionVectorKeyframe> keyframes, AnimationSpec<float>? spec = null);

    void StopAnimation(string property);

    void StopAllAnimations();

    /// <summary>直接写入标量基础属性值（`Opacity`/`RotationAngle`）。</summary>
    void SetProperty(string property, float value);
}

/// <summary>
/// 合成引用（对应 React 的 ref 模式、由 <c>UseCompositionRef</c> 钩子创建）：
/// 经 <c>.CompositionRef(ref)</c> 修饰挂到节点上后，渲染层把该节点的合成视觉对象绑到这里；
/// 之后可直接启动无限循环等合成动画（如转圈），全程不经过快照状态、不通知 UI 更新。
/// 未挂载（未绑定或已摘除）时所有动画调用为无操作。
/// </summary>
public sealed class CompositionRef
{
    internal ICompositionTarget? Target { get; set; }

    /// <summary>是否已绑定到某个节点的合成视觉对象。</summary>
    public bool IsAttached => Target is not null;

    /// <summary>对标量属性（`Opacity`/`RotationAngle`）播关键帧动画；无规格时按关键帧时长 0 立即落位到最后一帧。</summary>
    public void StartAnimation(string property, IReadOnlyList<CompositionKeyframe> keyframes, AnimationSpec<float>? spec = null) =>
        Target?.StartAnimation(property, keyframes, spec);

    /// <summary>对向量属性（`Translation`/`Scale`）播关键帧动画。</summary>
    public void StartVectorAnimation(string property, IReadOnlyList<CompositionVectorKeyframe> keyframes, AnimationSpec<float>? spec = null) =>
        Target?.StartVectorAnimation(property, keyframes, spec);

    public void StopAnimation(string property) => Target?.StopAnimation(property);

    public void StopAllAnimations() => Target?.StopAllAnimations();

    /// <summary>直接写入标量基础属性值（停播后复位用，如 `RotationAngle` 归零）。</summary>
    public void SetProperty(string property, float value) => Target?.SetProperty(property, value);

    /// <summary>无限旋转（转圈）：0→360° 线性无限重复，绕视觉中心旋转。进度环等场景的现成入口。</summary>
    public void StartInfiniteRotation(double durationMs = 2000, Easing? easing = null) =>
        StartAnimation(
            "RotationAngle",
            new[] { new CompositionKeyframe(0f, 0f), new CompositionKeyframe(1f, 360f) },
            new InfiniteRepeatableSpec<float>(
                new TweenSpec<float>((int)Math.Max(1, durationMs), easing: easing ?? EasingFunctions.Linear),
                RepeatMode.Restart));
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
