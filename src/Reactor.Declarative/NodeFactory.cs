using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 把某种 Element 翻译成对应的 Node 和默认布局。它是唯一知道
/// “TextElement 对应 TextNode”的地方；不做新旧对比。
/// </summary>
public sealed class NodeFactory
{
    private readonly ITextShaper _textShaper;
    private readonly MonotonicFrameClock? _frameClock;

    public NodeFactory(ITextShaper textShaper, MonotonicFrameClock? frameClock = null)
    {
        _textShaper = textShaper;
        _frameClock = frameClock;
    }

    public Node Create(Element element)
    {
        Node node = element switch
        {
            TextElement text => new TextNode(_textShaper, text.Text, text.Style, text.MaxWidth),
            ScrollElement scroll => new ScrollNode(scroll.State, scroll.Orientation, _frameClock),
            ContainerElement container => new ContainerNode(CreateLayout(container)),
            _ => throw new NotSupportedException($"Unsupported element type: {element.GetType().Name}"),
        };

        node.Tag = element.Key?.Value;
        node.Modifiers.Set(element.Modifier);
        return node;
    }

    /// <summary>判断一个旧节点能不能代表新元素继续用。</summary>
    public bool CanReuse(Node node, Element element)
    {
        var expectedKind = element.Kind switch
        {
            ElementKind.Text => NodeKind.Text,
            ElementKind.Scroll => NodeKind.Custom,
            _ => NodeKind.Container,
        };
        if (node.Kind != expectedKind)
            return false;

        if (element.Key is { } key)
            return string.Equals(node.Tag as string, key.Value, StringComparison.Ordinal);

        // 没有 Key 的元素只和没有 Key 的旧节点按位置匹配。
        return node.Tag is null;
    }

    /// <summary>更新节点上与结构无关的属性。</summary>
    public void Update(Node node, Element element)
    {
        switch (element)
        {
            case TextElement text when node is TextNode textNode:
                textNode.Text = text.Text;
                textNode.Style = text.Style;
                textNode.MaxWidth = text.MaxWidth;
                break;

            case ContainerElement container when node is ContainerNode containerNode:
                containerNode.MeasurePolicy = CreateLayout(container);
                containerNode.InvalidateMeasure();
                break;

            case ScrollElement scroll when node is ScrollNode scrollNode:
                if (!ReferenceEquals(scrollNode.State, scroll.State) || scrollNode.Orientation != scroll.Orientation)
                {
                    scrollNode.State = scroll.State;
                    scrollNode.Orientation = scroll.Orientation;
                    scrollNode.InvalidateMeasure();
                }

                break;

            default:
                throw new InvalidOperationException(
                    $"Cannot update {node.Kind} with {element.GetType().Name}.");
        }

        node.Modifiers.Set(element.Modifier);
    }

    public MeasurePolicy CreateLayout(ContainerElement element)
    {
        MeasurePolicy layout = element.Layout switch
        {
            LayoutKind.Column => new ColumnLayout(element.Spacing),
            LayoutKind.Row => new RowLayout(element.Spacing),
            LayoutKind.Box => new BoxLayout
            {
                HorizontalAlignment = element.HorizontalAlignment,
                VerticalAlignment = element.VerticalAlignment,
            },
            LayoutKind.None => element.Children.Count == 0
                ? LeafMeasurePolicy.Instance
                : new BoxLayout
                {
                    HorizontalAlignment = element.HorizontalAlignment,
                    VerticalAlignment = element.VerticalAlignment,
                },
            _ => throw new ArgumentOutOfRangeException(nameof(element.Layout)),
        };

        if (element.Padding != Thickness.Zero)
            layout = new Padding(element.Padding, layout);

        return layout;
    }
}
