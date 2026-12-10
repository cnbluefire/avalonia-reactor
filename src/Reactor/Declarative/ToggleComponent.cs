using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>开关三件套的参数（对应 Compose Material3 <c>Switch</c>/<c>Checkbox</c>/<c>RadioButton</c>）。</summary>
public sealed record ToggleProps(
    ToggleKind Kind,
    bool Checked,
    bool Indeterminate,
    bool Enabled,
    Action<bool>? OnCheckedChange);

/// <summary>
/// 开关三件套组件（Switch/Checkbox/RadioButton 共用一个组件、Kind 区分）：受控模型——
/// Checked/Indeterminate 由外部持有，激活只上报期望值。组装与更新走自组装面（见 <see cref="IAssembledControl"/>），
/// 绘制/动画状态住组装节点侧的 <see cref="ToggleState"/>，本类不持控件状态。
/// </summary>
public sealed class ToggleComponent : Component<ToggleProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.Toggle, Array.Empty<Element>());

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        ToggleControl.Create(
            Props.Kind, Props.Checked, Props.Indeterminate, Props.Enabled, Props.OnCheckedChange, clock);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        ToggleControl.Update(
            node, Props.Kind, Props.Checked, Props.Indeterminate, Props.Enabled, Props.OnCheckedChange);
}
