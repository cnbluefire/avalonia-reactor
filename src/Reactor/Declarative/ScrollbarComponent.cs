using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 滚动条参数（对应 Compose Desktop 的 <c>VerticalScrollbar</c>/<c>HorizontalScrollbar</c>，样式取 WinUI ScrollBar）：
/// 与滚动容器并排放置并共享同一份 <see cref="State"/>。布局约定：沿滚动轴的长度应等于容器视口长度。
/// </summary>
public sealed record ScrollbarProps(
    ScrollState State,
    ScrollOrientation Orientation = ScrollOrientation.Vertical,
    double Thickness = 12,
    Color? ThumbColor = null,
    Color? TrackColor = null,
    ScrollbarVisibility Visibility = ScrollbarVisibility.Visible);

/// <summary>
/// 滚动条组件：组装与更新走自组装面（见 <see cref="IAssembledControl"/>），
/// 状态住组装节点侧的 <see cref="ScrollbarState"/>（其内嵌共享同一份滚动状态）。
/// </summary>
public sealed class ScrollbarComponent : Component<ScrollbarProps>, IAssembledControl
{
    public override Element Render() =>
        new AssembledControlElement(this, NodeKind.Scrollbar, Array.Empty<Element>());

    ContainerNode IAssembledControl.CreateNode(Func<Element, Node> createChild, MonotonicFrameClock? clock) =>
        ScrollbarControl.Create(
            Props.State, Props.Orientation, clock, Props.Thickness, Props.ThumbColor, Props.TrackColor, Props.Visibility);

    void IAssembledControl.UpdateNode(ContainerNode node) =>
        ScrollbarControl.ApplyConfig(
            node, Props.State, Props.Orientation, Props.Thickness, Props.ThumbColor, Props.TrackColor, Props.Visibility);
}
