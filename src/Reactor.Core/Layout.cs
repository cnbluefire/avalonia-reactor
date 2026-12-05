using System;

namespace Reactor.Core;

public enum HorizontalAlignment
{
    Left,
    Center,
    Right,
    Stretch,
}

public enum VerticalAlignment
{
    Top,
    Center,
    Bottom,
    Stretch,
}

/// <summary>
/// 容器的测量/定位算法。它只负责子节点怎么排，不负责画内容。
/// </summary>
public abstract class LayoutBehavior
{
    public abstract Size Measure(Node node, Constraints constraints, MeasureScope scope);

    public abstract void Place(Node node, PlacementScope scope);
}

/// <summary>叶子节点的布局：不测量子节点，尺寸是 0，由具体节点自己决定。</summary>
public sealed class LeafLayout : LayoutBehavior
{
    public static readonly LeafLayout Instance = new();

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope) =>
        constraints.Constrain(Size.Zero);

    public override void Place(Node node, PlacementScope scope)
    {
    }
}

/// <summary>纵向排列。支持间距；子节点按自身期望高度堆叠。</summary>
public sealed class ColumnLayout : LayoutBehavior
{
    public ColumnLayout(double spacing = 0)
    {
        Spacing = spacing;
    }

    public double Spacing { get; set; }

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope)
    {
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            var childSize = scope.MeasureChild(child, Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            width = Math.Max(width, childSize.Width);
            height += childSize.Height;
            if (i > 0)
                height += Spacing;
        }

        return constraints.Constrain(new Size(width, height));
    }

    public override void Place(Node node, PlacementScope scope)
    {
        var y = node.Position.Y;

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            scope.PlaceChild(child, new Point(node.Position.X, y));
            y += child.Size.Height;
            if (i < node.Children.Count - 1)
                y += Spacing;
        }
    }
}

/// <summary>横向排列。支持间距；子节点按自身期望宽度并排。</summary>
public sealed class RowLayout : LayoutBehavior
{
    public RowLayout(double spacing = 0)
    {
        Spacing = spacing;
    }

    public double Spacing { get; set; }

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope)
    {
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            var childSize = scope.MeasureChild(child, Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            width += childSize.Width;
            height = Math.Max(height, childSize.Height);
            if (i > 0)
                width += Spacing;
        }

        return constraints.Constrain(new Size(width, height));
    }

    public override void Place(Node node, PlacementScope scope)
    {
        var x = node.Position.X;

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            scope.PlaceChild(child, new Point(x, node.Position.Y));
            x += child.Size.Width;
            if (i < node.Children.Count - 1)
                x += Spacing;
        }
    }
}

/// <summary>叠放。支持水平和垂直对齐；Stretch 会把子节点拉到可用空间。</summary>
public sealed class BoxLayout : LayoutBehavior
{
    public HorizontalAlignment HorizontalAlignment { get; set; } = HorizontalAlignment.Left;

    public VerticalAlignment VerticalAlignment { get; set; } = VerticalAlignment.Top;

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope)
    {
        var width = 0.0;
        var height = 0.0;

        foreach (var child in node.Children)
        {
            var childConstraints = new Constraints(
                HorizontalAlignment == HorizontalAlignment.Stretch && !double.IsInfinity(constraints.MaxWidth)
                    ? constraints.MaxWidth
                    : 0,
                constraints.MaxWidth,
                VerticalAlignment == VerticalAlignment.Stretch && !double.IsInfinity(constraints.MaxHeight)
                    ? constraints.MaxHeight
                    : 0,
                constraints.MaxHeight);

            var childSize = scope.MeasureChild(child, childConstraints);
            width = Math.Max(width, childSize.Width);
            height = Math.Max(height, childSize.Height);
        }

        return constraints.Constrain(new Size(width, height));
    }

    public override void Place(Node node, PlacementScope scope)
    {
        foreach (var child in node.Children)
        {
            var x = node.Position.X;
            var y = node.Position.Y;

            switch (HorizontalAlignment)
            {
                case HorizontalAlignment.Center:
                    x += (node.Size.Width - child.Size.Width) / 2;
                    break;
                case HorizontalAlignment.Right:
                    x += node.Size.Width - child.Size.Width;
                    break;
            }

            switch (VerticalAlignment)
            {
                case VerticalAlignment.Center:
                    y += (node.Size.Height - child.Size.Height) / 2;
                    break;
                case VerticalAlignment.Bottom:
                    y += node.Size.Height - child.Size.Height;
                    break;
            }

            scope.PlaceChild(child, new Point(x, y));
        }
    }
}

/// <summary>
/// 内边距布局包装器。测量时把约束减去四边，定位时把子节点整体偏移。
/// 它不是绘制 modifier，因为它必须改变子节点的测量和定位。
/// </summary>
public sealed class Padding : LayoutBehavior
{
    private readonly LayoutBehavior _inner;

    public Padding(Thickness insets, LayoutBehavior? inner = null)
    {
        Insets = insets;
        _inner = inner ?? LeafLayout.Instance;
    }

    public Thickness Insets { get; set; }

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope)
    {
        var content = _inner.Measure(node, constraints.Deflate(Insets), scope);
        return constraints.Constrain(new Size(
            content.Width + Insets.Horizontal,
            content.Height + Insets.Vertical));
    }

    public override void Place(Node node, PlacementScope scope)
    {
        _inner.Place(node, scope.WithOffset(new Point(Insets.Left, Insets.Top)));
    }
}

/// <summary>固定宽高布局包装器。未指定的维度沿用内容尺寸。</summary>
public sealed class FixedSize : LayoutBehavior
{
    private readonly LayoutBehavior _inner;

    public FixedSize(double? width, double? height, LayoutBehavior? inner = null)
    {
        Width = width;
        Height = height;
        _inner = inner ?? LeafLayout.Instance;
    }

    public double? Width { get; set; }

    public double? Height { get; set; }

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope)
    {
        var childConstraints = new Constraints(
            Width ?? constraints.MinWidth,
            Width ?? constraints.MaxWidth,
            Height ?? constraints.MinHeight,
            Height ?? constraints.MaxHeight);

        var content = _inner.Measure(node, childConstraints, scope);
        return constraints.Constrain(new Size(Width ?? content.Width, Height ?? content.Height));
    }

    public override void Place(Node node, PlacementScope scope) => _inner.Place(node, scope);
}

/// <summary>尽量填满父容器给出的最大空间。</summary>
public sealed class FillMax : LayoutBehavior
{
    private readonly LayoutBehavior _inner;

    public FillMax(LayoutBehavior? inner = null)
    {
        _inner = inner ?? LeafLayout.Instance;
    }

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope)
    {
        var width = double.IsInfinity(constraints.MaxWidth) ? constraints.MinWidth : constraints.MaxWidth;
        var height = double.IsInfinity(constraints.MaxHeight) ? constraints.MinHeight : constraints.MaxHeight;

        _inner.Measure(node, Constraints.Tight(width, height), scope);
        return constraints.Constrain(new Size(width, height));
    }

    public override void Place(Node node, PlacementScope scope) => _inner.Place(node, scope);
}

/// <summary>只给子树加一个定位偏移，不改变测量结果。</summary>
public sealed class Offset : LayoutBehavior
{
    private readonly LayoutBehavior _inner;

    public Offset(Point offset, LayoutBehavior? inner = null)
    {
        Value = offset;
        _inner = inner ?? LeafLayout.Instance;
    }

    public Point Value { get; set; }

    public override Size Measure(Node node, Constraints constraints, MeasureScope scope) =>
        _inner.Measure(node, constraints, scope);

    public override void Place(Node node, PlacementScope scope) =>
        _inner.Place(node, scope.WithOffset(Value));
}
