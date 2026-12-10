using System;
using System.Collections.Generic;
using System.Globalization;

namespace Reactor.Core;

/// <summary>
/// 路径填充规则（对应 SVG 的 <c>fill-rule</c> 与 Compose 的 <c>PathFillType</c>）。
/// </summary>
public enum PathFillType
{
    /// <summary>非零环绕数（默认）。</summary>
    NonZero,

    /// <summary>奇偶规则：穿越次数为奇数才填充。</summary>
    EvenOdd,
}

/// <summary>描边线帽（对应 SVG 的 <c>stroke-linecap</c> 与 Compose 的 <c>StrokeCap</c>）。</summary>
public enum StrokeLineCap
{
    /// <summary>平帽（默认）：描边端点与路径端点对齐。</summary>
    Butt,

    /// <summary>圆帽：端点为半圆。</summary>
    Round,

    /// <summary>方帽：端点向外延伸半个线宽。</summary>
    Square,
}

/// <summary>描边连接（对应 SVG 的 <c>stroke-linejoin</c> 与 Compose 的 <c>StrokeJoin</c>）。</summary>
public enum StrokeLineJoin
{
    /// <summary>尖角（默认）。</summary>
    Miter,

    /// <summary>圆角。</summary>
    Round,

    /// <summary>斜角。</summary>
    Bevel,
}

/// <summary>
/// 路径数据中的一条命令（对应 Compose 的 <c>PathNode</c>，与 SVG path <c>d</c> 属性的命令一一对应）。
/// 路径就是命令序列；坐标为双精度，相对命令保持相对形式，由回放层换算为绝对坐标。
/// </summary>
public abstract record PathNode
{
    /// <summary>闭合当前子路径（<c>Z/z</c>；大小写统一为同一节点）。</summary>
    public sealed record Close : PathNode
    {
        private Close()
        {
        }

        /// <summary>唯一实例（无参数命令无需分配）。</summary>
        public static readonly Close Instance = new();
    }

    /// <summary>移动到相对点并开始新子路径（<c>m</c>）。</summary>
    public sealed record RelativeMoveTo(double Dx, double Dy) : PathNode;

    /// <summary>移动到绝对点并开始新子路径（<c>M</c>）。</summary>
    public sealed record MoveTo(double X, double Y) : PathNode;

    /// <summary>相对直线到新点（<c>l</c>）。</summary>
    public sealed record RelativeLineTo(double Dx, double Dy) : PathNode;

    /// <summary>绝对直线到新点（<c>L</c>）。</summary>
    public sealed record LineTo(double X, double Y) : PathNode;

    /// <summary>相对水平直线（<c>h</c>）。</summary>
    public sealed record RelativeHorizontalTo(double Dx) : PathNode;

    /// <summary>绝对水平直线（<c>H</c>）。</summary>
    public sealed record HorizontalTo(double X) : PathNode;

    /// <summary>相对垂直直线（<c>v</c>）。</summary>
    public sealed record RelativeVerticalTo(double Dy) : PathNode;

    /// <summary>绝对垂直直线（<c>V</c>）。</summary>
    public sealed record VerticalTo(double Y) : PathNode;

    /// <summary>相对三次贝塞尔曲线（<c>c</c>；<paramref name="Dx1"/>/<paramref name="Dy1"/> 为第一控制点相对偏移，其余类推）。</summary>
    public sealed record RelativeCurveTo(double Dx1, double Dy1, double Dx2, double Dy2, double Dx3, double Dy3) : PathNode;

    /// <summary>绝对三次贝塞尔曲线（<c>C</c>）。</summary>
    public sealed record CurveTo(double X1, double Y1, double X2, double Y2, double X3, double Y3) : PathNode;

    /// <summary>相对平滑三次贝塞尔（<c>s</c>：第一控制点为上一曲线控制点的反射点，无上一曲线时取当前点）。</summary>
    public sealed record RelativeReflectiveCurveTo(double Dx1, double Dy1, double Dx2, double Dy2) : PathNode;

    /// <summary>绝对平滑三次贝塞尔（<c>S</c>）。</summary>
    public sealed record ReflectiveCurveTo(double X1, double Y1, double X2, double Y2) : PathNode;

    /// <summary>相对二次贝塞尔曲线（<c>q</c>）。</summary>
    public sealed record RelativeQuadTo(double Dx1, double Dy1, double Dx2, double Dy2) : PathNode;

    /// <summary>绝对二次贝塞尔曲线（<c>Q</c>）。</summary>
    public sealed record QuadTo(double X1, double Y1, double X2, double Y2) : PathNode;

    /// <summary>相对平滑二次贝塞尔（<c>t</c>：控制点为上一二次曲线控制点的反射点）。</summary>
    public sealed record RelativeReflectiveQuadTo(double Dx, double Dy) : PathNode;

    /// <summary>绝对平滑二次贝塞尔（<c>T</c>）。</summary>
    public sealed record ReflectiveQuadTo(double X, double Y) : PathNode;

    /// <summary>相对椭圆弧（<c>a</c>；两标志取自 SVG 的 large-arc / sweep）。</summary>
    public sealed record RelativeArcTo(
        double HorizontalEllipseRadius, double VerticalEllipseRadius, double ThetaDegrees,
        bool IsMoreThanHalf, bool IsPositiveArc, double ArcStartDx, double ArcStartDy) : PathNode;

    /// <summary>绝对椭圆弧（<c>A</c>；参数与 SVG 的 <c>A rx ry rotation large-arc sweep x y</c> 对应）。</summary>
    public sealed record ArcTo(
        double HorizontalEllipseRadius, double VerticalEllipseRadius, double ThetaDegrees,
        bool IsMoreThanHalf, bool IsPositiveArc, double ArcStartX, double ArcStartY) : PathNode;
}

/// <summary>
/// SVG 路径字符串解析器（对应 Compose 的 <c>PathParser.parsePathString</c>）。
/// 遵循 SVG path data 文法：命令字母可省略时参数组隐含重复上一命令，
/// <c>M/m</c> 后续坐标组按规范变 <c>L/l</c>；数字间分隔符可省略（靠符号/小数点切分），
/// 弧标志按规范读单字符 <c>0/1</c>（允许与后续数字粘连，如 <c>A 30 50 0 01162 162</c>），
/// 指数记数法支持；负半径按规范取绝对值。与 Compose 的差异仅在弧标志读取方式。
/// 语法错误抛 <see cref="FormatException"/>。
/// </summary>
public static class PathParser
{
    public static IReadOnlyList<PathNode> Parse(string pathData)
    {
        ArgumentNullException.ThrowIfNull(pathData);

        var cursor = new Cursor(pathData);
        var nodes = new List<PathNode>();
        char? command = null;

        while (true)
        {
            cursor.SkipSeparators();
            if (cursor.AtEnd)
                break;

            if (cursor.PeekIsLetter)
            {
                command = cursor.ReadCommand();
            }
            else if (command is null)
            {
                throw new FormatException(
                    $"Path data: numbers without a preceding command at position {cursor.Position}.");
            }

            if (command is 'Z' or 'z')
            {
                nodes.Add(PathNode.Close.Instance);
                command = null; // Z 后不允许隐含重复
            }
            else
            {
                ReadCommandGroups(cursor, nodes, command!.Value);
            }
        }

        return nodes;
    }

    /// <summary>读完一个命令的全部隐含参数组（直至下一个命令字母或结尾）。</summary>
    static void ReadCommandGroups(Cursor cursor, List<PathNode> nodes, char command)
    {
        var first = true;
        while (cursor.HasMoreNumbers)
        {
            switch (command)
            {
                case 'M':
                    if (first)
                        nodes.Add(new PathNode.MoveTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    else
                        nodes.Add(new PathNode.LineTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'm':
                    if (first)
                        nodes.Add(new PathNode.RelativeMoveTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    else
                        nodes.Add(new PathNode.RelativeLineTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'L':
                    nodes.Add(new PathNode.LineTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'l':
                    nodes.Add(new PathNode.RelativeLineTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'H':
                    nodes.Add(new PathNode.HorizontalTo(cursor.ReadNumber()));
                    break;
                case 'h':
                    nodes.Add(new PathNode.RelativeHorizontalTo(cursor.ReadNumber()));
                    break;
                case 'V':
                    nodes.Add(new PathNode.VerticalTo(cursor.ReadNumber()));
                    break;
                case 'v':
                    nodes.Add(new PathNode.RelativeVerticalTo(cursor.ReadNumber()));
                    break;
                case 'C':
                    nodes.Add(new PathNode.CurveTo(
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber(),
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'c':
                    nodes.Add(new PathNode.RelativeCurveTo(
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber(),
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'S':
                    nodes.Add(new PathNode.ReflectiveCurveTo(
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 's':
                    nodes.Add(new PathNode.RelativeReflectiveCurveTo(
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'Q':
                    nodes.Add(new PathNode.QuadTo(
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'q':
                    nodes.Add(new PathNode.RelativeQuadTo(
                        cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'T':
                    nodes.Add(new PathNode.ReflectiveQuadTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 't':
                    nodes.Add(new PathNode.RelativeReflectiveQuadTo(cursor.ReadNumber(), cursor.ReadNumber()));
                    break;
                case 'A':
                    nodes.Add(ReadArc(cursor, relative: false));
                    break;
                case 'a':
                    nodes.Add(ReadArc(cursor, relative: true));
                    break;
                default:
                    throw new FormatException($"Path data: unsupported command '{command}'.");
            }

            first = false;
        }

        if (first)
            throw new FormatException($"Path data: command '{command}' requires arguments but none followed.");
    }

    static PathNode ReadArc(Cursor cursor, bool relative)
    {
        var rx = Math.Abs(cursor.ReadNumber());
        var ry = Math.Abs(cursor.ReadNumber());
        var rotation = cursor.ReadNumber();
        var isMoreThanHalf = cursor.ReadFlag();
        var isPositiveArc = cursor.ReadFlag();
        var x = cursor.ReadNumber();
        var y = cursor.ReadNumber();
        return relative
            ? new PathNode.RelativeArcTo(rx, ry, rotation, isMoreThanHalf, isPositiveArc, x, y)
            : new PathNode.ArcTo(rx, ry, rotation, isMoreThanHalf, isPositiveArc, x, y);
    }

    /// <summary>路径字符串游标：按 SVG 文法逐个读命令、数字与弧标志。</summary>
    sealed class Cursor(string text)
    {
        private int _pos;

        public int Position => _pos;

        public bool AtEnd => _pos >= text.Length;

        public bool PeekIsLetter
        {
            get
            {
                SkipSeparators();
                return !AtEnd && char.IsLetter(text[_pos]);
            }
        }

        public bool HasMoreNumbers
        {
            get
            {
                SkipSeparators();
                return !AtEnd && !char.IsLetter(text[_pos]);
            }
        }

        public void SkipSeparators()
        {
            while (!AtEnd && (char.IsWhiteSpace(text[_pos]) || text[_pos] == ','))
                _pos++;
        }

        public char ReadCommand()
        {
            var c = text[_pos++];
            if ("MmLlHhVvCcSsQqTtAaZz".IndexOf(c) < 0)
                throw new FormatException($"Path data: unknown command '{c}' at position {_pos - 1}.");
            return c;
        }

        public double ReadNumber()
        {
            SkipSeparators();
            if (AtEnd || char.IsLetter(text[_pos]))
                throw new FormatException($"Path data: expected a number at position {_pos}.");

            var start = _pos;
            if (text[_pos] is '+' or '-')
                _pos++;

            var sawDigit = false;
            while (!AtEnd && char.IsDigit(text[_pos]))
            {
                _pos++;
                sawDigit = true;
            }

            if (!AtEnd && text[_pos] == '.')
            {
                _pos++;
                while (!AtEnd && char.IsDigit(text[_pos]))
                {
                    _pos++;
                    sawDigit = true;
                }
            }

            if (!sawDigit)
                throw new FormatException($"Path data: expected a number at position {start}.");

            if (!AtEnd && text[_pos] is 'e' or 'E')
            {
                var expStart = _pos;
                _pos++;
                if (!AtEnd && text[_pos] is '+' or '-')
                    _pos++;

                var sawExpDigit = false;
                while (!AtEnd && char.IsDigit(text[_pos]))
                {
                    _pos++;
                    sawExpDigit = true;
                }

                if (!sawExpDigit)
                    throw new FormatException($"Path data: malformed exponent at position {expStart}.");
            }

            return double.Parse(text.AsSpan(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>弧标志：单个字符的 0/1（其后可直接粘连下一个数字）。</summary>
        public bool ReadFlag()
        {
            SkipSeparators();
            if (AtEnd || text[_pos] is not ('0' or '1'))
                throw new FormatException($"Path data: expected arc flag (0 or 1) at position {_pos}.");

            return text[_pos++] == '1';
        }
    }
}
