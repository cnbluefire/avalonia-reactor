using System;

namespace Reactor.Core;

/// <summary>
/// 测量约束。MaxWidth / MaxHeight 可以是正无穷，滚动容器需要。
/// </summary>
public readonly record struct Constraints(
    double MinWidth,
    double MaxWidth,
    double MinHeight,
    double MaxHeight)
{
    public static Constraints Loose(double maxWidth, double maxHeight) =>
        new(0, maxWidth, 0, maxHeight);

    public static Constraints Loose(Size max) =>
        Loose(max.Width, max.Height);

    public static Constraints Tight(double width, double height) =>
        new(width, width, height, height);

    public static Constraints Tight(Size size) =>
        Tight(size.Width, size.Height);

    public static readonly Constraints Infinity =
        new(0, double.PositiveInfinity, 0, double.PositiveInfinity);

    public bool HasBoundedWidth => !double.IsInfinity(MaxWidth);

    public bool HasBoundedHeight => !double.IsInfinity(MaxHeight);

    public bool HasFixedWidth => MinWidth.Equals(MaxWidth);

    public bool HasFixedHeight => MinHeight.Equals(MaxHeight);

    /// <summary>Compose 的 Constraints.offset：把 min/max 同时平移。</summary>
    public Constraints Offset(double horizontal, double vertical) =>
        new(MinWidth + horizontal, MaxWidth + horizontal,
            MinHeight + vertical, MaxHeight + vertical);

    public Constraints Copy(
        double? minWidth = null,
        double? maxWidth = null,
        double? minHeight = null,
        double? maxHeight = null) =>
        new(minWidth ?? MinWidth, maxWidth ?? MaxWidth,
            minHeight ?? MinHeight, maxHeight ?? MaxHeight);

    public Size Constrain(Size size) =>
        new(Clamp(size.Width, MinWidth, MaxWidth),
            Clamp(size.Height, MinHeight, MaxHeight));

    /// <summary>减去内边距。负的可用空间会被夹到 0。</summary>
    public Constraints Deflate(Thickness insets) =>
        new(
            Math.Max(0, MinWidth - insets.Horizontal),
            MaxWidth - insets.Horizontal,
            Math.Max(0, MinHeight - insets.Vertical),
            MaxHeight - insets.Vertical);

    public override string ToString() =>
        $"min=({MinWidth:0.###},{MinHeight:0.###}) max=({MaxWidth:0.###},{MaxHeight:0.###})";

    private static double Clamp(double value, double min, double max)
    {
        if (min > max)
            return min;
        if (value < min)
            return min;
        if (value > max)
            return max;
        return value;
    }
}
