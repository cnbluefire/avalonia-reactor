using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>SVG 路径解析器：命令覆盖、隐含重复、紧凑写法、弧粘连标志与错误形态。</summary>
public sealed class PathParserTests
{
    [Fact]
    public void Absolute_Commands_Parse_In_Order()
    {
        var nodes = PathParser.Parse("M10 20 L30 40 H50 V60 Z");

        Assert.Equal(5, nodes.Count);
        Assert.Equal(new PathNode.MoveTo(10, 20), nodes[0]);
        Assert.Equal(new PathNode.LineTo(30, 40), nodes[1]);
        Assert.Equal(new PathNode.HorizontalTo(50), nodes[2]);
        Assert.Equal(new PathNode.VerticalTo(60), nodes[3]);
        Assert.Same(PathNode.Close.Instance, nodes[4]);
    }

    [Fact]
    public void Relative_Commands_Parse()
    {
        var nodes = PathParser.Parse("m1 2 l3 4 h5 v6 z");

        Assert.Equal(new PathNode.RelativeMoveTo(1, 2), nodes[0]);
        Assert.Equal(new PathNode.RelativeLineTo(3, 4), nodes[1]);
        Assert.Equal(new PathNode.RelativeHorizontalTo(5), nodes[2]);
        Assert.Equal(new PathNode.RelativeVerticalTo(6), nodes[3]);
        Assert.Same(PathNode.Close.Instance, nodes[4]);
    }

    [Fact]
    public void Curves_Parse_All_Kinds()
    {
        var nodes = PathParser.Parse("M0 0 C1 2 3 4 5 6 S7 8 9 10 Q1 2 3 4 T5 6 c1 2 3 4 5 6 s7 8 9 10 q1 2 3 4 t5 6");

        Assert.Equal(new PathNode.CurveTo(1, 2, 3, 4, 5, 6), nodes[1]);
        Assert.Equal(new PathNode.ReflectiveCurveTo(7, 8, 9, 10), nodes[2]);
        Assert.Equal(new PathNode.QuadTo(1, 2, 3, 4), nodes[3]);
        Assert.Equal(new PathNode.ReflectiveQuadTo(5, 6), nodes[4]);
        Assert.Equal(new PathNode.RelativeCurveTo(1, 2, 3, 4, 5, 6), nodes[5]);
        Assert.Equal(new PathNode.RelativeReflectiveCurveTo(7, 8, 9, 10), nodes[6]);
        Assert.Equal(new PathNode.RelativeQuadTo(1, 2, 3, 4), nodes[7]);
        Assert.Equal(new PathNode.RelativeReflectiveQuadTo(5, 6), nodes[8]);
    }

    [Fact]
    public void Implicit_Repetition_Expands_Groups()
    {
        var move = PathParser.Parse("M0 0 10 10 20 0");
        Assert.Equal(3, move.Count);
        Assert.Equal(new PathNode.MoveTo(0, 0), move[0]);
        Assert.Equal(new PathNode.LineTo(10, 10), move[1]);
        Assert.Equal(new PathNode.LineTo(20, 0), move[2]);

        var curves = PathParser.Parse("M0 0 C1 2 3 4 5 6 7 8 9 10 11 12");
        Assert.Equal(3, curves.Count);
        Assert.Equal(new PathNode.CurveTo(7, 8, 9, 10, 11, 12), curves[2]);

        var relativeMove = PathParser.Parse("m1 1 2 2");
        Assert.Equal(new PathNode.RelativeMoveTo(1, 1), relativeMove[0]);
        Assert.Equal(new PathNode.RelativeLineTo(2, 2), relativeMove[1]);
    }

    [Fact]
    public void Compact_Separators_And_Exponent_Parse()
    {
        var nodes = PathParser.Parse("M10-20L30.5.5");
        Assert.Equal(new PathNode.MoveTo(10, -20), nodes[0]);
        Assert.Equal(new PathNode.LineTo(30.5, 0.5), nodes[1]);

        var exponent = PathParser.Parse("M1e2 2E-1");
        Assert.Equal(new PathNode.MoveTo(100, 0.2), exponent[0]);
    }

    [Fact]
    public void Arc_Flags_Spaced_And_Packed_Both_Parse()
    {
        var spaced = PathParser.Parse("M0 0 A30 50 0 0 1 162.55 162.45");
        var packed = PathParser.Parse("M0 0A30 50 0 01162.55 162.45");

        var expected = new PathNode.ArcTo(30, 50, 0, false, true, 162.55, 162.45);
        Assert.Equal(expected, spaced[1]);
        Assert.Equal(expected, packed[1]);
    }

    [Fact]
    public void Relative_Arc_Negative_Radii_Taken_Absolute()
    {
        var nodes = PathParser.Parse("M0 0 a-30 50 45 1 0 10 20");
        Assert.Equal(new PathNode.RelativeArcTo(30, 50, 45, true, false, 10, 20), nodes[1]);
    }

    [Fact]
    public void Empty_Path_Parses_To_No_Nodes()
    {
        Assert.Empty(PathParser.Parse(""));
        Assert.Empty(PathParser.Parse("  , "));
    }

    [Theory]
    [InlineData("X10 10")]           // 未知命令
    [InlineData("10 10")]            // 无命令先行数字
    [InlineData("M0")]               // 参数不足
    [InlineData("M0 0 L")]           // 命令后无参数
    [InlineData("M0 0 A1 1 0 2 1 5 5")] // 弧标志非法
    [InlineData("M0 0 Z5 5")]        // Z 后跟裸数字
    [InlineData("M0,0 L1e 2")]       // 指数畸形
    public void Malformed_Paths_Throw(string pathData)
    {
        Assert.Throws<FormatException>(() => PathParser.Parse(pathData));
    }

    [Fact]
    public void Icon_Path_Parses_End_To_End()
    {
        // Material favorite 图标路径（24 viewport），兼作真实数据冒烟。
        var nodes = PathParser.Parse(
            "M12 21.35l-1.45-1.32C5.4 15.12 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3" +
            "c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5" +
            "c0 3.78-3.4 6.62-8.55 11.54L12 21.35z");

        Assert.Equal(10, nodes.Count);
        Assert.Equal(new PathNode.MoveTo(12, 21.35), nodes[0]);
        Assert.Equal(new PathNode.RelativeLineTo(-1.45, -1.32), nodes[1]);
        Assert.Same(PathNode.Close.Instance, nodes[^1]);
        Assert.All(nodes, node => Assert.NotNull(node));
    }
}
