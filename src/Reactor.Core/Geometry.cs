using System;

namespace Reactor.Core;

/// <summary>二维点。Core 只用自己的几何类型，不引用 Avalonia。</summary>
public readonly record struct Point(double X, double Y)
{
    public static readonly Point Zero = new(0, 0);

    public Point Offset(double dx, double dy) => new(X + dx, Y + dy);

    public override string ToString() => $"({X:0.###}, {Y:0.###})";
}

/// <summary>二维尺寸。宽度或高度可以是正无穷，表示不限。</summary>
public readonly record struct Size(double Width, double Height)
{
    public static readonly Size Zero = new(0, 0);
    public static readonly Size Infinity = new(double.PositiveInfinity, double.PositiveInfinity);

    public Size Expand(double horizontal, double vertical) =>
        new(Width + horizontal, Height + vertical);

    public Size Clamp(double maxWidth, double maxHeight) =>
        new(Math.Min(Width, maxWidth), Math.Min(Height, maxHeight));

    public override string ToString() => $"{Width:0.###}x{Height:0.###}";
}

/// <summary>轴对齐矩形。坐标是绝对坐标，不是相对父节点的坐标。</summary>
public readonly record struct Rect(double X, double Y, double Width, double Height)
{
    public static readonly Rect Empty = new(0, 0, 0, 0);

    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;

    public Point Center => new(X + Width / 2, Y + Height / 2);

    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>半开区间：右/下边界不算命中，相邻兄弟不会在边缘重复命中。</summary>
    public bool Contains(Point p) =>
        p.X >= X && p.X < X + Width && p.Y >= Y && p.Y < Y + Height;

    public bool Contains(Rect other) =>
        other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    public bool Intersects(Rect other) =>
        other.X < Right && other.Right > X && other.Y < Bottom && other.Bottom > Y;

    public Rect Offset(double dx, double dy) => new(X + dx, Y + dy, Width, Height);

    public Rect Deflate(Thickness t) =>
        new(X + t.Left, Y + t.Top,
            Math.Max(0, Width - t.Horizontal),
            Math.Max(0, Height - t.Vertical));

    public Rect Inflate(Thickness t) =>
        new(X - t.Left, Y - t.Top,
            Math.Max(0, Width + t.Horizontal),
            Math.Max(0, Height + t.Vertical));

    public Rect Intersect(Rect other)
    {
        if (!Intersects(other))
            return Empty;

        var left = Math.Max(X, other.X);
        var top = Math.Max(Y, other.Y);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);
        return new Rect(left, top, right - left, bottom - top);
    }

    public static Rect FromLTRB(double left, double top, double right, double bottom) =>
        new(left, top, right - left, bottom - top);

    public override string ToString() => $"({X:0.###}, {Y:0.###} {Width:0.###}x{Height:0.###})";
}

/// <summary>四边内边距。Left/Top/Right/Bottom 都是非负值。</summary>
public readonly record struct Thickness(double Left, double Top, double Right, double Bottom)
{
    public static readonly Thickness Zero = new(0, 0, 0, 0);

    public static Thickness All(double value) => new(value, value, value, value);

    public static Thickness HorizontalVertical(double horizontal, double vertical) =>
        new(horizontal, vertical, horizontal, vertical);

    public double Horizontal => Left + Right;
    public double Vertical => Top + Bottom;
}

/// <summary>四个角的圆角半径。顺序是左上、右上、右下、左下。</summary>
public readonly record struct CornerRadius(double TopLeft, double TopRight, double BottomRight, double BottomLeft)
{
    public static readonly CornerRadius Zero = new(0, 0, 0, 0);

    public static CornerRadius All(double value) => new(value, value, value, value);
}

/// <summary>RGBA 颜色。0..255。</summary>
public readonly record struct Color(byte A, byte R, byte G, byte B)
{
    public static Color FromRgb(byte r, byte g, byte b) => new(255, r, g, b);

    public static Color FromArgb(byte a, byte r, byte g, byte b) => new(a, r, g, b);

    public static Color Hex(uint rgb) =>
        new(255, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));

    public Color WithAlpha(byte a) => this with { A = a };

    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}
