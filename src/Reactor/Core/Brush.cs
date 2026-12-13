using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>
/// 渐变域外行为（对应 Compose 的 <c>TileMode</c>）。
/// </summary>
public enum TileMode
{
    /// <summary>钳制（默认）：域外取端点色。</summary>
    Clamp,

    /// <summary>重复域内渐变。</summary>
    Repeated,

    /// <summary>镜像重复。</summary>
    Mirror,

    /// <summary>域外透明（后端无此模式时近似为 Clamp，见回放层说明）。</summary>
    Decal,
}

/// <summary>
/// 画刷（对应 Compose 的 <c>Brush</c>）：不可变的填充/描边数据描述，本身不绘制——
/// 回放时按被填形状的 bounds 把坐标解析成平台渐变。
///
/// 坐标约定（形状本地）:渐变端点/圆心为相对被填形状 bounds 左上角的像素偏移；
/// 分量为正无穷时解析为该维 bounds 尺寸；圆心分量为 NaN 时解析为该维中心；
/// 径向半径为正无穷时解析为 bounds 短边之半（与 Compose 一致）。
/// </summary>
public abstract record Brush
{
    /// <summary>把全部颜色的透明度乘以 <paramref name="alpha"/>（钳制 0..1）返回新画刷。</summary>
    public abstract Brush WithAlpha(double alpha);

    /// <summary>纯色画刷。</summary>
    public static SolidColor Solid(Color color) => new(color);

    /// <summary>纯色可直接当画刷用（隐式包一层 <see cref="SolidColor"/>）。</summary>
    public static implicit operator Brush(Color color) => new SolidColor(color);

    /// <summary>
    /// 线性渐变。<paramref name="start"/> 为空取 (0,0)，<paramref name="end"/> 为空取 (+∞, +∞)，
    /// 即默认沿主对角线铺满被填形状。
    /// </summary>
    public static LinearGradientBrush LinearGradient(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops = null,
        Point? start = null,
        Point? end = null,
        TileMode tileMode = TileMode.Clamp) =>
        new(colors, stops, start ?? Point.Zero, end ?? InfinitePoint, tileMode);

    /// <summary>水平线性渐变（方向约定：左 → 右，沿 y 方向域为 [startY, endY]）。</summary>
    public static LinearGradientBrush HorizontalGradient(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops = null,
        double startY = 0,
        double endY = double.PositiveInfinity,
        TileMode tileMode = TileMode.Clamp) =>
        new(colors, stops, new Point(0, startY), new Point(double.PositiveInfinity, endY), tileMode);

    /// <summary>竖直线性渐变（方向约定：上 → 下，沿 x 方向域为 [startX, endX]）。</summary>
    public static LinearGradientBrush VerticalGradient(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops = null,
        double startX = 0,
        double endX = double.PositiveInfinity,
        TileMode tileMode = TileMode.Clamp) =>
        new(colors, stops, new Point(startX, 0), new Point(endX, double.PositiveInfinity), tileMode);

    /// <summary>
    /// 径向渐变。<paramref name="center"/> 为空（NaN,NaN）取被填形状中心，
    /// <paramref name="radius"/> 为正无穷取短边之半。
    /// </summary>
    public static RadialGradientBrush RadialGradient(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops = null,
        Point? center = null,
        double radius = double.PositiveInfinity,
        TileMode tileMode = TileMode.Clamp) =>
        new(colors, stops, center ?? UnspecifiedPoint, radius, tileMode);

    /// <summary>扫掠渐变（自 3 点钟方向顺时针扫一周，中心为空取被填形状中心）。</summary>
    public static SweepGradientBrush SweepGradient(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops = null,
        Point? center = null) =>
        new(colors, stops, center ?? UnspecifiedPoint);

    internal static readonly Point InfinitePoint = new(double.PositiveInfinity, double.PositiveInfinity);
    internal static readonly Point UnspecifiedPoint = new(double.NaN, double.NaN);

    internal static Color[] ValidateColors(IReadOnlyList<Color> colors, IReadOnlyList<double>? stops)
    {
        ArgumentNullException.ThrowIfNull(colors);
        if (colors.Count < 2)
            throw new ArgumentException("A gradient brush needs at least two colors (use Solid for one).", nameof(colors));

        if (stops is not null)
        {
            if (stops.Count != colors.Count)
                throw new ArgumentException("Stops count must match colors count.", nameof(stops));

            var previous = double.NegativeInfinity;
            foreach (var stop in stops)
            {
                if (double.IsNaN(stop) || stop < 0 || stop > 1 || stop < previous)
                    throw new ArgumentException("Stops must be non-decreasing values within [0, 1].", nameof(stops));
                previous = stop;
            }
        }

        return colors.ToArray();
    }

    internal static double[]? CopyStops(IReadOnlyList<double>? stops) => stops?.ToArray();

    internal static Color ScaleAlpha(Color color, double alpha) =>
        color.WithAlpha((byte)Math.Round(Math.Clamp(color.A * Math.Clamp(alpha, 0, 1), 0, 255)));

    internal static Color[] ScaleAlphas(IReadOnlyList<Color> colors, double alpha) =>
        colors.Select(c => ScaleAlpha(c, alpha)).ToArray();
}

/// <summary>纯色画刷（对应 Compose 的 <c>SolidColor</c>）。</summary>
public sealed record SolidColor : Brush
{
    public SolidColor(Color color) => Color = color;

    public Color Color { get; }

    public override Brush WithAlpha(double alpha) => new SolidColor(ScaleAlpha(Color, alpha));
}

/// <summary>线性渐变画刷（对应 Compose 的 <c>LinearGradient</c>）。</summary>
public sealed record LinearGradientBrush : Brush
{
    public LinearGradientBrush(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops,
        Point start,
        Point end,
        TileMode tileMode = TileMode.Clamp)
    {
        Colors = ValidateColors(colors, stops);
        Stops = CopyStops(stops);
        Start = start;
        End = end;
        TileMode = tileMode;
    }

    public IReadOnlyList<Color> Colors { get; }

    /// <summary>色标（0..1，非递减）；为空时颜色均匀分布。</summary>
    public IReadOnlyList<double>? Stops { get; }

    /// <summary>渐变起点（相对绘制区原点的像素偏移；NaN 取原点、±∞ 取边）。</summary>
    public Point Start { get; }

    /// <summary>渐变终点（像素偏移口径同 <see cref="Start"/>；满幅横向渐变端点横坐标应为绘制区宽，非 1）。</summary>
    public Point End { get; }

    public TileMode TileMode { get; }

    public override Brush WithAlpha(double alpha) =>
        new LinearGradientBrush(ScaleAlphas(Colors, alpha), Stops, Start, End, TileMode);
}

/// <summary>径向渐变画刷（对应 Compose 的 <c>RadialGradient</c>）。</summary>
public sealed record RadialGradientBrush : Brush
{
    public RadialGradientBrush(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops,
        Point center,
        double radius,
        TileMode tileMode = TileMode.Clamp)
    {
        Colors = ValidateColors(colors, stops);
        Stops = CopyStops(stops);
        Center = center;
        Radius = radius;
        TileMode = tileMode;
    }

    public IReadOnlyList<Color> Colors { get; }

    /// <summary>色标（0..1，非递减）；为空时颜色均匀分布。</summary>
    public IReadOnlyList<double>? Stops { get; }

    /// <summary>圆心（NaN 分量表示取被填形状该维中心）。</summary>
    public Point Center { get; }

    /// <summary>半径（正无穷表示取被填形状短边之半）。</summary>
    public double Radius { get; }

    public TileMode TileMode { get; }

    public override Brush WithAlpha(double alpha) =>
        new RadialGradientBrush(ScaleAlphas(Colors, alpha), Stops, Center, Radius, TileMode);
}

/// <summary>扫掠渐变画刷（对应 Compose 的 <c>SweepGradient</c>，自 3 点钟顺时针扫一周）。</summary>
public sealed record SweepGradientBrush : Brush
{
    public SweepGradientBrush(
        IReadOnlyList<Color> colors,
        IReadOnlyList<double>? stops,
        Point center)
    {
        Colors = ValidateColors(colors, stops);
        Stops = CopyStops(stops);
        Center = center;
    }

    public IReadOnlyList<Color> Colors { get; }

    /// <summary>色标（0..1，非递减）；为空时颜色均匀分布。</summary>
    public IReadOnlyList<double>? Stops { get; }

    /// <summary>圆心（NaN 分量表示取被填形状该维中心）。</summary>
    public Point Center { get; }

    public override Brush WithAlpha(double alpha) =>
        new SweepGradientBrush(ScaleAlphas(Colors, alpha), Stops, Center);
}
