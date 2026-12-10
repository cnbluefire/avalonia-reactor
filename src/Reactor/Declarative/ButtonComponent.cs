using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>按钮参数（对应 Compose Material3 <c>Button</c>）：变体 + 激活回调 + 内容子元素。</summary>
public sealed record ButtonProps(
    ButtonVariant Variant,
    Action? OnClick,
    bool Enabled,
    bool IsDefault,
    IReadOnlyList<Element> Children);

/// <summary>
/// 按钮组件（对应 Compose Material3 <c>Button</c>）：组装与更新走自组装面（见 <see cref="IAssembledControl"/>），
/// 内容子元素由协调器照常管理。句柄状态住组装节点侧。
/// </summary>
public sealed class ButtonComponent : Component<ButtonProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.Button, Props.Children);

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        ButtonControl.Create(Props.Variant, Props.OnClick, Props.Enabled, Props.IsDefault);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        ButtonControl.Update(node, Props.Variant, Props.OnClick, Props.Enabled, Props.IsDefault);
}
