using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>标签参数（对应 Compose Material3 <c>Tab</c>）：受控选中态 + 点击激活回调 + 标签内容。</summary>
public sealed record TabProps(
    bool Selected,
    Action? OnClick,
    bool Enabled,
    IReadOnlyList<Element> Children);

/// <summary>标签行参数（对应 Compose Material3 <c>TabRow</c>）：行排标签并组成选择组，Children 应为标签组件元素。</summary>
public sealed record TabRowProps(
    double Spacing,
    IReadOnlyList<Element> Children);

/// <summary>
/// 标签组件（对应 Compose Material3 <c>Tab</c>）：组装与更新走自组装面（见 <see cref="IAssembledControl"/>），
/// 内容子元素由协调器照常管理。
/// </summary>
public sealed class TabComponent : Component<TabProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.Tab, Props.Children);

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        TabControl.Create(Props.Selected, Props.OnClick, Props.Enabled);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        TabControl.Update(node, Props.Selected, Props.OnClick, Props.Enabled);
}

/// <summary>
/// 标签行组件（对应 Compose Material3 <c>TabRow</c>）：仅组装行容器与选择组语义，
/// 标签子元素由协调器照常管理。
/// </summary>
public sealed class TabRowComponent : Component<TabRowProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.TabRow, Props.Children);

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        TabRowControl.Create(Props.Spacing);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        TabRowControl.Update(node, Props.Spacing);
}
