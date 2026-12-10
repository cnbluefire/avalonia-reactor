using System;
using System.Collections.Generic;

namespace Reactor.Core;

public enum HorizontalAlignment
{
    /// <summary>绝对左对齐，RTL 下仍是左。</summary>
    Left,

    /// <summary>逻辑起点，RTL 下镜像到右。</summary>
    Start,

    Center,

    /// <summary>绝对右对齐，RTL 下仍是右。</summary>
    Right,

    /// <summary>逻辑终点，RTL 下镜像到左。</summary>
    End,

    Stretch,
}

public enum VerticalAlignment
{
    Top,
    Start,
    Center,
    Bottom,
    End,
    Stretch,
}

/// <summary>什么都不排的叶子策略。没有子节点，尺寸为 0。</summary>
public sealed class LeafMeasurePolicy : MeasurePolicy
{
    public static readonly LeafMeasurePolicy Instance = new();

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        // Compose 的 Layout 默认把空内容约束到 constraints.constrain(Size.Zero)：
        // tight 约束下叶子会撑满，loose 约束下才是 0。
        var size = constraints.Constrain(Size.Zero);
        return scope.Layout(size.Width, size.Height, _ => { });
    }
}

/// <summary>纵向排列。Compose Column 的简化版：间距 + 水平对齐；权重后续再加。</summary>
public sealed class ColumnLayout : MeasurePolicy
{
    public ColumnLayout(double spacing = 0)
    {
        Spacing = spacing;
    }

    public double Spacing { get; set; }

    public HorizontalAlignment HorizontalAlignment { get; set; } = HorizontalAlignment.Left;

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
            var placeable = scope.Measure(
                measurables[i],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            placeables[i] = placeable;
            width = Math.Max(width, placeable.Width);
            height += placeable.Height;
            if (i > 0)
                height += Spacing;
        }

        // Stretch 两趟：子项统一拉到目标宽——约束定宽（Min==Max）时填满约束宽，
        // 否则拉到最宽子项宽（菜单等内容自适应容器：行宽与容器一致、命中区不缩到文字）。
        if (HorizontalAlignment == HorizontalAlignment.Stretch && measurables.Count > 0)
        {
            var definite = !double.IsInfinity(constraints.MaxWidth) &&
                           constraints.MinWidth == constraints.MaxWidth;
            var targetWidth = definite ? constraints.MaxWidth : width;
            if (targetWidth > width)
            {
                width = targetWidth;
                for (var i = 0; i < measurables.Count; i++)
                {
                    placeables[i] = scope.Measure(
                        measurables[i],
                        constraints with { MinWidth = targetWidth, MaxWidth = targetWidth });
                }
            }
        }

        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            var y = 0.0;
            for (var i = 0; i < placeables.Length; i++)
            {
                var placeable = placeables[i];
                var x = HorizontalOffset(s.ParentWidth, placeable.Width, HorizontalAlignment);
                if (HorizontalAlignment is HorizontalAlignment.Start or HorizontalAlignment.End)
                    s.PlaceRelative(placeable, x, y);
                else
                    s.Place(placeable, x, y);

                y += placeable.Height;
                if (i < placeables.Length - 1)
                    y += Spacing;
            }
        });
    }

    public override double MinIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height)
    {
        var width = 0.0;
        foreach (var measurable in measurables)
            width = Math.Max(width, measurable.MinIntrinsicWidth(height));
        return width;
    }

    public override double MaxIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height)
    {
        var width = 0.0;
        foreach (var measurable in measurables)
            width = Math.Max(width, measurable.MaxIntrinsicWidth(height));
        return width;
    }

    public override double MinIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width)
    {
        var height = 0.0;
        for (var i = 0; i < measurables.Count; i++)
        {
            height += measurables[i].MinIntrinsicHeight(width);
            if (i > 0)
                height += Spacing;
        }

        return height;
    }

    public override double MaxIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width)
    {
        var height = 0.0;
        for (var i = 0; i < measurables.Count; i++)
        {
            height += measurables[i].MaxIntrinsicHeight(width);
            if (i > 0)
                height += Spacing;
        }

        return height;
    }

    internal static double HorizontalOffset(double parentWidth, double childWidth, HorizontalAlignment alignment) =>
        alignment switch
        {
            HorizontalAlignment.Center => (parentWidth - childWidth) / 2,
            HorizontalAlignment.Right or HorizontalAlignment.End => parentWidth - childWidth,
            _ => 0,
        };
}

/// <summary>横向排列。Compose Row 的简化版：间距 + 垂直对齐；支持 RTL 镜像。</summary>
public sealed class RowLayout : MeasurePolicy
{
    public RowLayout(double spacing = 0)
    {
        Spacing = spacing;
    }

    public double Spacing { get; set; }

    public VerticalAlignment VerticalAlignment { get; set; } = VerticalAlignment.Top;

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
            var placeable = scope.Measure(
                measurables[i],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            placeables[i] = placeable;
            width += placeable.Width;
            height = Math.Max(height, placeable.Height);
            if (i > 0)
                width += Spacing;
        }

        // Stretch 两趟：与 ColumnLayout 横向对称（定高填满、否则最高子项高）。
        if (VerticalAlignment == VerticalAlignment.Stretch && measurables.Count > 0)
        {
            var definite = !double.IsInfinity(constraints.MaxHeight) &&
                           constraints.MinHeight == constraints.MaxHeight;
            var targetHeight = definite ? constraints.MaxHeight : height;
            if (targetHeight > height)
            {
                height = targetHeight;
                for (var i = 0; i < measurables.Count; i++)
                {
                    placeables[i] = scope.Measure(
                        measurables[i],
                        constraints with { MinHeight = targetHeight, MaxHeight = targetHeight });
                }
            }
        }

        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            var x = 0.0;
            for (var i = 0; i < placeables.Length; i++)
            {
                var placeable = placeables[i];
                var y = VerticalOffset(s.ParentHeight, placeable.Height, VerticalAlignment);
                s.PlaceRelative(placeable, x, y);
                x += placeable.Width;
                if (i < placeables.Length - 1)
                    x += Spacing;
            }
        });
    }

    public override double MinIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height)
    {
        var width = 0.0;
        for (var i = 0; i < measurables.Count; i++)
        {
            width += measurables[i].MinIntrinsicWidth(height);
            if (i > 0)
                width += Spacing;
        }

        return width;
    }

    public override double MaxIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height)
    {
        var width = 0.0;
        for (var i = 0; i < measurables.Count; i++)
        {
            width += measurables[i].MaxIntrinsicWidth(height);
            if (i > 0)
                width += Spacing;
        }

        return width;
    }

    public override double MinIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width)
    {
        var height = 0.0;
        foreach (var measurable in measurables)
            height = Math.Max(height, measurable.MinIntrinsicHeight(width));
        return height;
    }

    public override double MaxIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width)
    {
        var height = 0.0;
        foreach (var measurable in measurables)
            height = Math.Max(height, measurable.MaxIntrinsicHeight(width));
        return height;
    }

    internal static double VerticalOffset(double parentHeight, double childHeight, VerticalAlignment alignment) =>
        alignment switch
        {
            VerticalAlignment.Center => (parentHeight - childHeight) / 2,
            VerticalAlignment.Bottom or VerticalAlignment.End => parentHeight - childHeight,
            _ => 0,
        };
}

/// <summary>叠放。Compose Box 的简化版：默认不传递 min 约束；支持对齐和 Stretch。</summary>
public sealed class BoxLayout : MeasurePolicy
{
    public HorizontalAlignment HorizontalAlignment { get; set; } = HorizontalAlignment.Left;

    public VerticalAlignment VerticalAlignment { get; set; } = VerticalAlignment.Top;

    /// <summary>Compose Box 的 propagateMinConstraints。默认 false。</summary>
    public bool PropagateMinConstraints { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
            var childConstraints = new Constraints(
                PropagateMinConstraints ? constraints.MinWidth : 0,
                constraints.MaxWidth,
                PropagateMinConstraints ? constraints.MinHeight : 0,
                constraints.MaxHeight);

            if (HorizontalAlignment == HorizontalAlignment.Stretch && !double.IsInfinity(constraints.MaxWidth))
                childConstraints = childConstraints with { MinWidth = constraints.MaxWidth };

            if (VerticalAlignment == VerticalAlignment.Stretch && !double.IsInfinity(constraints.MaxHeight))
                childConstraints = childConstraints with { MinHeight = constraints.MaxHeight };

            var placeable = scope.Measure(measurables[i], childConstraints);
            placeables[i] = placeable;
            width = Math.Max(width, placeable.Width);
            height = Math.Max(height, placeable.Height);
        }

        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            foreach (var placeable in placeables)
            {
                var x = ColumnLayout.HorizontalOffset(s.ParentWidth, placeable.Width, HorizontalAlignment);
                var y = RowLayout.VerticalOffset(s.ParentHeight, placeable.Height, VerticalAlignment);

                if (HorizontalAlignment is HorizontalAlignment.Start or HorizontalAlignment.End)
                    s.PlaceRelative(placeable, x, y);
                else
                    s.Place(placeable, x, y);
            }
        });
    }

    public override double MinIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height)
    {
        var width = 0.0;
        foreach (var measurable in measurables)
            width = Math.Max(width, measurable.MinIntrinsicWidth(height));
        return width;
    }

    public override double MaxIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height)
    {
        var width = 0.0;
        foreach (var measurable in measurables)
            width = Math.Max(width, measurable.MaxIntrinsicWidth(height));
        return width;
    }

    public override double MinIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width)
    {
        var height = 0.0;
        foreach (var measurable in measurables)
            height = Math.Max(height, measurable.MinIntrinsicHeight(width));
        return height;
    }

    public override double MaxIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width)
    {
        var height = 0.0;
        foreach (var measurable in measurables)
            height = Math.Max(height, measurable.MaxIntrinsicHeight(width));
        return height;
    }
}

/// <summary>
/// 内边距策略包装器。它把内层策略的约束减去四边，摆放时把整个内层结果偏移。
/// 这不是 modifier 链里的顺序语义；顺序语义要在后续的 LayoutModifierNode 里做。
/// </summary>
public sealed class Padding : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public Padding(Thickness insets, MeasurePolicy? inner = null)
    {
        Insets = insets;
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public Thickness Insets { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var contentConstraints = constraints.Deflate(Insets);
        var content = _inner.Measure(scope, measurables, contentConstraints);

        var width = content.Width + Insets.Horizontal;
        var height = content.Height + Insets.Vertical;
        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
            content.PlaceChildren(s.WithOffset(Insets.Left, Insets.Top)));
    }

    public override double MinIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height) =>
        _inner.MinIntrinsicWidth(scope, measurables, Math.Max(0, height - Insets.Vertical)) + Insets.Horizontal;

    public override double MaxIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height) =>
        _inner.MaxIntrinsicWidth(scope, measurables, Math.Max(0, height - Insets.Vertical)) + Insets.Horizontal;

    public override double MinIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width) =>
        _inner.MinIntrinsicHeight(scope, measurables, Math.Max(0, width - Insets.Horizontal)) + Insets.Vertical;

    public override double MaxIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width) =>
        _inner.MaxIntrinsicHeight(scope, measurables, Math.Max(0, width - Insets.Horizontal)) + Insets.Vertical;
}

/// <summary>固定宽高策略包装器。未指定的维度沿用内容尺寸。</summary>
public sealed class FixedSize : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public FixedSize(double? width, double? height, MeasurePolicy? inner = null)
    {
        Width = width;
        Height = height;
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public double? Width { get; set; }

    public double? Height { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var childConstraints = new Constraints(
            Width ?? constraints.MinWidth,
            Width ?? constraints.MaxWidth,
            Height ?? constraints.MinHeight,
            Height ?? constraints.MaxHeight);

        var content = _inner.Measure(scope, measurables, childConstraints);
        var size = constraints.Constrain(new Size(
            Width ?? content.Width,
            Height ?? content.Height));

        return scope.Layout(size.Width, size.Height, content.PlaceChildren);
    }
}

/// <summary>尽量填满父容器给出的最大空间。</summary>
public sealed class FillMax : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public FillMax(MeasurePolicy? inner = null)
    {
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var width = double.IsInfinity(constraints.MaxWidth) ? constraints.MinWidth : constraints.MaxWidth;
        var height = double.IsInfinity(constraints.MaxHeight) ? constraints.MinHeight : constraints.MaxHeight;

        var content = _inner.Measure(scope, measurables, Constraints.Tight(width, height));
        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, content.PlaceChildren);
    }
}

/// <summary>只给子树加一个摆放偏移，不改变测量结果。</summary>
public sealed class Offset : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public Offset(Point offset, MeasurePolicy? inner = null)
    {
        Value = offset;
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public Point Value { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var content = _inner.Measure(scope, measurables, constraints);
        return scope.Layout(
            content.Width,
            content.Height,
            s => content.PlaceChildren(s.WithOffset(Value.X, Value.Y)));
    }
}
