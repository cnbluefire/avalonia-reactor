using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>画刷：工厂默认、校验、透明连乘与绘制指令携带。</summary>
public sealed class BrushTests
{
    static readonly Color Red = Color.FromRgb(255, 0, 0);
    static readonly Color Blue = Color.FromRgb(0, 0, 255);

    [Fact]
    public void Color_Implicitly_Converts_To_Solid_Brush()
    {
        Brush brush = Red;
        Assert.Equal(Red, Assert.IsType<SolidColor>(brush).Color);
        Assert.Equal(Brush.Solid(Red), brush);
    }

    [Fact]
    public void LinearGradient_Defaults_To_Zeroto_Infinity_Diagonal()
    {
        var brush = Brush.LinearGradient(new[] { Red, Blue });

        Assert.Equal(new Point(0, 0), brush.Start);
        Assert.Equal(double.PositiveInfinity, brush.End.X);
        Assert.Equal(double.PositiveInfinity, brush.End.Y);
        Assert.Equal(TileMode.Clamp, brush.TileMode);
        Assert.Null(brush.Stops);
    }

    [Fact]
    public void Horizontal_And_Vertical_Factories_Set_Axes()
    {
        var horizontal = Brush.HorizontalGradient(new[] { Red, Blue }, startY: 4, endY: 20);
        Assert.Equal(new Point(0, 4), horizontal.Start);
        Assert.Equal(double.PositiveInfinity, horizontal.End.X);
        Assert.Equal(20, horizontal.End.Y);

        var vertical = Brush.VerticalGradient(new[] { Red, Blue }, startX: 2, endX: 10);
        Assert.Equal(new Point(2, 0), vertical.Start);
        Assert.Equal(10, vertical.End.X);
        Assert.Equal(double.PositiveInfinity, vertical.End.Y);
    }

    [Fact]
    public void Radial_And_Sweep_Default_Center_Is_Unspecified()
    {
        var radial = Brush.RadialGradient(new[] { Red, Blue });
        Assert.True(double.IsNaN(radial.Center.X));
        Assert.Equal(double.PositiveInfinity, radial.Radius);

        var sweep = Brush.SweepGradient(new[] { Red, Blue });
        Assert.True(double.IsNaN(sweep.Center.Y));
    }

    [Theory]
    [InlineData(1)] // 单色不许（纯色应用 Solid）
    public void Gradient_Requires_At_Least_Two_Colors(int count)
    {
        var colors = Enumerable.Range(0, count).Select(_ => Red).ToArray();
        Assert.Throws<System.ArgumentException>(() => Brush.LinearGradient(colors));
    }

    [Fact]
    public void Stops_Must_Match_Count_And_Be_Nondecreasing_In_Range()
    {
        Assert.Throws<System.ArgumentException>(() =>
            Brush.LinearGradient(new[] { Red, Blue }, stops: new[] { 0.0 }));
        Assert.Throws<System.ArgumentException>(() =>
            Brush.LinearGradient(new[] { Red, Blue }, stops: new[] { 0.8, 0.2 }));
        Assert.Throws<System.ArgumentException>(() =>
            Brush.LinearGradient(new[] { Red, Blue }, stops: new[] { -0.1, 1.0 }));
        Assert.Throws<System.ArgumentException>(() =>
            Brush.RadialGradient(new[] { Red, Blue }, stops: new[] { 0.0, 1.2 }));

        var ok = Brush.LinearGradient(new[] { Red, Blue }, stops: new[] { 0.25, 0.25 });
        Assert.Equal(new[] { 0.25, 0.25 }, ok.Stops);
    }

    [Fact]
    public void WithAlpha_Scales_Solid_And_Gradient_Colors()
    {
        var solid = Brush.Solid(Color.FromArgb(200, 1, 2, 3)).WithAlpha(0.5);
        Assert.Equal(100, Assert.IsType<SolidColor>(solid).Color.A);

        var gradient = Brush.LinearGradient(
            new[] { Color.FromArgb(200, 0, 0, 0), Color.FromArgb(100, 0, 0, 0) },
            stops: new[] { 0.2, 0.8 }).WithAlpha(0.5);
        var scaled = Assert.IsType<LinearGradientBrush>(gradient);
        Assert.Equal(100, scaled.Colors[0].A);
        Assert.Equal(50, scaled.Colors[1].A);
        Assert.Equal(new[] { 0.2, 0.8 }, scaled.Stops);
    }

    [Fact]
    public void Fill_Op_Carries_Brush_Instance()
    {
        var brush = Brush.LinearGradient(new[] { Red, Blue });
        var node = new BrushNode(brush);
        node.Measure(Constraints.Tight(16, 16), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());
        var fill = Assert.Single(list.Ops.OfType<FillRoundedRectOp>());
        Assert.Same(brush, fill.Fill);
    }

    [Fact]
    public void TextStyle_EffectiveBrush_Prefers_Explicit_Brush()
    {
        var gradient = Brush.HorizontalGradient(new[] { Red, Blue });
        var styled = TextStyle.Default with { Brush = gradient };

        Assert.Same(gradient, styled.EffectiveBrush);
        Assert.Equal(
            Brush.Solid(TextStyle.Default.Color),
            TextStyle.Default.EffectiveBrush);
    }

    [Fact]
    public void TextNode_Draws_With_Style_Brush()
    {
        var gradient = Brush.HorizontalGradient(new[] { Red, Blue });
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hi", TextStyle.Default with { Brush = gradient });
        text.Measure(Constraints.Loose(200, 100), new MeasureContext { TextShaper = shaper });
        text.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        text.Draw(list, new DrawContext());

        var op = Assert.IsType<DrawTextOp>(Assert.Single(list.Ops));
        Assert.Same(gradient, op.Brush);
    }

    sealed class BrushNode(Brush brush) : Node(NodeKind.Custom)
    {
        protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope) =>
            scope.Layout(16, 16, _ => { });

        protected override void DrawCore(DrawScope scope) =>
            scope.Fill(new Rect(0, 0, 16, 16), CornerRadius.Zero, brush);
    }
}
