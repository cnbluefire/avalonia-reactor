using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>菜单项参数（对应 Compose Material3 <c>DropdownMenuItem</c>）：激活回调 + 项内容。</summary>
public sealed record MenuItemProps(
    Action? OnClick,
    bool Enabled,
    IReadOnlyList<Element> Children);

/// <summary>
/// 菜单项组件（对应 Compose Material3 <c>DropdownMenuItem</c>）：组装与更新走自组装面
/// （见 <see cref="IAssembledControl"/>），内容子元素由协调器照常管理。
/// </summary>
public sealed class MenuItemComponent : Component<MenuItemProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.MenuItem, Props.Children);

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        MenuItemControl.Create(Props.OnClick, Props.Enabled);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        MenuItemControl.Update(node, Props.OnClick, Props.Enabled);
}
