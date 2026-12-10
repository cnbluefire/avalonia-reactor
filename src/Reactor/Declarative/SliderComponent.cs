using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>滑杆参数（对应 Compose Material3 <c>Slider</c>）：受控值 + 变化/完成回调，Steps 大于 0 时值吸附到等分档位。</summary>
public sealed record SliderProps(
    float Value,
    Action<float>? OnValueChange,
    float Min = 0f,
    float Max = 1f,
    int Steps = 0,
    Action? OnValueChangeFinished = null,
    bool Enabled = true);

/// <summary>双端滑杆参数（对应 Compose Material3 <c>RangeSlider</c>）：受控区间两端 + 变化/完成回调。</summary>
public sealed record RangeSliderProps(
    float StartValue,
    float EndValue,
    Action<float, float>? OnValueChange,
    float Min = 0f,
    float Max = 1f,
    int Steps = 0,
    Action? OnValueChangeFinished = null,
    bool Enabled = true);

/// <summary>
/// 滑杆组件（对应 Compose Material3 <c>Slider</c>）：组装与更新走自组装面（见 <see cref="IAssembledControl"/>），
/// 状态住组装节点侧的 <see cref="SliderState"/>。
/// </summary>
public sealed class SliderComponent : Component<SliderProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.Slider, Array.Empty<Element>());

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        SliderControl.Create(
            Props.Value, Props.OnValueChange, Props.Min, Props.Max, Props.Steps,
            Props.OnValueChangeFinished, Props.Enabled, clock);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        SliderControl.Update(
            node, Props.Value, Props.OnValueChange, Props.Min, Props.Max, Props.Steps,
            Props.OnValueChangeFinished, Props.Enabled);
}

/// <summary>
/// 双端滑杆组件（对应 Compose Material3 <c>RangeSlider</c>）：拇指子容器是组装自持子层（不归元素树协调）。
/// </summary>
public sealed class RangeSliderComponent : Component<RangeSliderProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.RangeSlider, Array.Empty<Element>(), ownsChildNodes: true);

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        RangeSliderControl.Create(
            Props.StartValue, Props.EndValue, Props.OnValueChange, Props.Min, Props.Max, Props.Steps,
            Props.OnValueChangeFinished, Props.Enabled, clock);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        RangeSliderControl.Update(
            node, Props.StartValue, Props.EndValue, Props.OnValueChange, Props.Min, Props.Max, Props.Steps,
            Props.OnValueChangeFinished, Props.Enabled);
}
