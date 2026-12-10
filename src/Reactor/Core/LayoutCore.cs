using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>文字/布局方向。Compose 的 LayoutDirection 只有 Ltr / Rtl。</summary>
public enum LayoutDirection
{
    Ltr,
    Rtl,
}

/// <summary>密度。布局用 DIP，栅格化时才乘 Density；FontScale 预留给文本。</summary>
public readonly record struct Density(double Value, double FontScale = 1)
{
    public static readonly Density Default = new(1, 1);

    public static implicit operator Density(double value) => new(value);

    public double DpToPx(double dp) => dp * Value;

    public double PxToDp(double px) => Value == 0 ? 0 : px / Value;
}

/// <summary>
/// 对齐线。Compose 用它表达基线、文本顶/底等，让父布局可以按线对齐。
/// 现在只提供最小实现：水平线（例如文本基线）和垂直线。
/// </summary>
public abstract class AlignmentLine
{
    protected AlignmentLine(double defaultValue = double.NaN)
    {
        DefaultValue = defaultValue;
    }

    public double DefaultValue { get; }
}

public sealed class HorizontalAlignmentLine : AlignmentLine
{
    public HorizontalAlignmentLine(double defaultValue = double.NaN)
        : base(defaultValue)
    {
    }
}

public sealed class VerticalAlignmentLine : AlignmentLine
{
    public VerticalAlignmentLine(double defaultValue = double.NaN)
        : base(defaultValue)
    {
    }
}

/// <summary>
/// 可以被测量的东西。Compose 的 IntrinsicMeasurable：父容器可以只问
/// “你在某个高度下最小/最大需要多宽”，而不真正摆放你。
/// </summary>
public interface IntrinsicMeasurable
{
    object? ParentData { get; }

    double MinIntrinsicWidth(double height);

    double MaxIntrinsicWidth(double height);

    double MinIntrinsicHeight(double width);

    double MaxIntrinsicHeight(double width);
}

/// <summary>
/// 可以被父容器测量的东西。Compose 的 Measurable：
/// Measure(constraints) 返回一个 Placeable，父容器之后通过 Placeable.PlaceAt 摆放它。
/// </summary>
public interface Measurable : IntrinsicMeasurable
{
    Placeable Measure(Constraints constraints);
}

/// <summary>
/// 一次测量的结果句柄。Compose 的 Placeable：
/// 父容器只拿到尺寸和对齐线，摆放时调用 PlaceAt；具体怎么摆子节点由它自己负责。
/// </summary>
public abstract class Placeable
{
    public Size MeasuredSize { get; protected set; }

    public double Width => MeasuredSize.Width;

    public double Height => MeasuredSize.Height;

    public virtual double Get(AlignmentLine alignmentLine) => double.NaN;

    public void PlaceAt(Point position) => PlaceAt(position.X, position.Y);

    public abstract void PlaceAt(double x, double y);
}

/// <summary>
/// 一次测量的完整结果。Compose 的 MeasureResult：
/// 宽高 + 对齐线 + 一个“摆放子节点”的闭包。父节点不直接改子节点坐标。
/// </summary>
public sealed class MeasureResult
{
    public MeasureResult(
        double width,
        double height,
        Action<PlacementScope> placeChildren,
        IReadOnlyDictionary<AlignmentLine, double>? alignmentLines = null)
    {
        Width = width;
        Height = height;
        _placeChildren = placeChildren ?? throw new ArgumentNullException(nameof(placeChildren));
        AlignmentLines = alignmentLines ?? EmptyAlignmentLines;
    }

    private static readonly IReadOnlyDictionary<AlignmentLine, double> EmptyAlignmentLines =
        new Dictionary<AlignmentLine, double>();

    private readonly Action<PlacementScope> _placeChildren;

    public double Width { get; }

    public double Height { get; }

    public IReadOnlyDictionary<AlignmentLine, double> AlignmentLines { get; }

    /// <summary>
    /// 执行摆放闭包。调用时把作用域尺寸设为本结果尺寸：闭包属于哪一层内容空间，
    /// 就以该空间尺寸做居中/右对齐等计算，而不是整个节点尺寸。
    /// </summary>
    public void PlaceChildren(PlacementScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        _placeChildren(scope.WithSpaceSize(new Size(Width, Height)));
    }
}

/// <summary>
/// 测量阶段给 MeasurePolicy 的 API。Compose 的 MeasureScope：
/// 读取密度/方向、测量子节点、产生 MeasureResult。
/// </summary>
public sealed class MeasureScope
{
    public MeasureScope(Density density, LayoutDirection layoutDirection, AvaloniaTextShaper? textShaper = null)
    {
        Density = density;
        LayoutDirection = layoutDirection;
        TextShaper = textShaper;
    }

    public Density Density { get; }

    public LayoutDirection LayoutDirection { get; }

    public AvaloniaTextShaper? TextShaper { get; }

    public Placeable Measure(Measurable measurable, Constraints constraints) =>
        measurable.Measure(constraints);

    public MeasureResult Layout(
        double width,
        double height,
        Action<PlacementScope> placeChildren,
        IReadOnlyDictionary<AlignmentLine, double>? alignmentLines = null) =>
        new(width, height, placeChildren, alignmentLines);
}

/// <summary>
/// 摆放阶段给 MeasureResult 的 API。Compose 的 PlacementScope：
/// Place 是绝对方向，PlaceRelative 会按父节点的 LayoutDirection 做镜像。
/// </summary>
public sealed class PlacementScope
{
    internal PlacementScope(
        Node owner,
        Density density,
        LayoutDirection parentLayoutDirection,
        double offsetX = 0,
        double offsetY = 0)
        : this(owner, density, parentLayoutDirection, offsetX, offsetY, null)
    {
    }

    private PlacementScope(
        Node owner,
        Density density,
        LayoutDirection parentLayoutDirection,
        double offsetX,
        double offsetY,
        Size? spaceSize)
    {
        Owner = owner;
        Density = density;
        ParentLayoutDirection = parentLayoutDirection;
        OffsetX = offsetX;
        OffsetY = offsetY;
        _spaceSize = spaceSize;
    }

    private readonly Size? _spaceSize;

    internal Node Owner { get; }

    /// <summary>
    /// 当前摆放空间的宽：由产生闭包的 <see cref="MeasureResult"/> 尺寸决定；
    /// 没有显式空间尺寸时退回整个节点尺寸。
    /// </summary>
    public double ParentWidth => _spaceSize?.Width ?? Owner.Size.Width;

    public double ParentHeight => _spaceSize?.Height ?? Owner.Size.Height;

    public Density Density { get; }

    public LayoutDirection ParentLayoutDirection { get; }

    /// <summary>Padding/Offset 这类包装策略累积的偏移。</summary>
    public double OffsetX { get; }

    public double OffsetY { get; }

    public void Place(Placeable placeable, double x, double y) =>
        placeable.PlaceAt(x + OffsetX, y + OffsetY);

    public void PlaceRelative(Placeable placeable, double x, double y)
    {
        if (ParentLayoutDirection == LayoutDirection.Rtl)
            x = ParentWidth - x - placeable.Width;

        Place(placeable, x, y);
    }

    public PlacementScope WithOffset(double x, double y) =>
        new(Owner, Density, ParentLayoutDirection, OffsetX + x, OffsetY + y, _spaceSize);

    internal PlacementScope WithSpaceSize(Size size) =>
        new(Owner, Density, ParentLayoutDirection, OffsetX, OffsetY, size);
}

/// <summary>
/// 容器的测量/摆放策略。Compose 的 MeasurePolicy：
/// 拿到子节点的 Measurable 列表和约束，返回 MeasureResult；不直接写子节点坐标。
/// </summary>
public abstract class MeasurePolicy
{
    public abstract MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints);

    public virtual double MinIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height) => 0;

    public virtual double MaxIntrinsicWidth(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double height) => 0;

    public virtual double MinIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width) => 0;

    public virtual double MaxIntrinsicHeight(
        MeasureScope scope,
        IReadOnlyList<IntrinsicMeasurable> measurables,
        double width) => 0;
}
