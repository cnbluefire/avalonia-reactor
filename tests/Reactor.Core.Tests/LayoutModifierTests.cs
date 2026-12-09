using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class LayoutModifierTests
{
    [Fact]
    public void Padding_Deflates_Tight_Constraints_And_Offsets_Children()
    {
        var box = new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(20, 10)));
        box.Modifiers.Set(new PaddingElement(Thickness.All(10)));

        box.Measure(Constraints.Tight(100, 80), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        // tight 100x80 减去内边距后是 tight 80x60；Box 用宽松约束测子节点。
        Assert.Equal(new Size(100, 80), box.Size);
        Assert.Equal(new Size(20, 10), box.Children[0].Size);
        Assert.Equal(new Point(10, 10), box.Children[0].Position);
    }

    [Fact]
    public void Centered_Child_Is_Centered_In_Content_Space_Not_In_Padded_Size()
    {
        var layout = new BoxLayout
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var box = new ContainerNode(layout).Add(new FixedNode(new Size(20, 10)));
        box.Modifiers.Set(new PaddingElement(Thickness.All(10)));

        box.Measure(Constraints.Tight(100, 80), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        // 内容空间是 80x60（已减内边距），居中偏移是 (40,35)（含一次内边距 10）。
        // 若按整体尺寸算居中会得到 (40,45)。
        Assert.Equal(new Point(40, 35), box.Children[0].Position);
    }

    [Fact]
    public void Padding_Adds_Insets_To_Measured_Size()
    {
        var box = new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(50, 30)));
        box.Modifiers.Set(new PaddingElement(Thickness.All(10)));

        box.Measure(Constraints.Loose(200, 200), new MeasureContext());
        box.Place(new Point(100, 200), new PlacementContext());

        Assert.Equal(new Size(70, 50), box.Size);
        Assert.Equal(new Point(110, 210), box.Children[0].Position);
    }

    [Fact]
    public void Padding_Wraps_Leaf_Content()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hello", TextStyle.Default);
        text.Modifiers.Set(new PaddingElement(Thickness.All(5)));

        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });
        text.Place(Point.Zero, new PlacementContext());

        // "hello" 是 5 * 8 = 40 宽、16 高，四边各加 5。
        Assert.Equal(new Size(50, 26), text.Size);
        Assert.Equal(50, text.MinIntrinsicWidth(double.PositiveInfinity));
        Assert.Equal(26, text.MinIntrinsicHeight(double.PositiveInfinity));
    }

    [Fact]
    public void Padding_Intrinsic_Size_Includes_Insets()
    {
        var node = new ContainerNode(new IntrinsicPolicy());
        node.Modifiers.Set(new PaddingElement(new Thickness(5, 10, 15, 20)));

        Assert.Equal(40 + 20, node.MinIntrinsicWidth(double.PositiveInfinity));
        Assert.Equal(40 + 20, node.MaxIntrinsicWidth(double.PositiveInfinity));
        Assert.Equal(20 + 30, node.MinIntrinsicHeight(double.PositiveInfinity));
        Assert.Equal(20 + 30, node.MaxIntrinsicHeight(double.PositiveInfinity));
    }

    [Fact]
    public void First_Layout_Modifier_Is_Outermost()
    {
        var doubledFirst = new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(10, 10)));
        doubledFirst.Modifiers.Set(new DoubleElement().Then(new PaddingElement(Thickness.All(10))));

        var paddingFirst = new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(10, 10)));
        paddingFirst.Modifiers.Set(new PaddingElement(Thickness.All(10)).Then(new DoubleElement()));

        doubledFirst.Measure(Constraints.Loose(1000, 1000), new MeasureContext());
        paddingFirst.Measure(Constraints.Loose(1000, 1000), new MeasureContext());

        // 先 double 再 padding：(10 + 20) * 2 = 60；先 padding 再 double：10 * 2 + 20 = 40。
        Assert.Equal(new Size(60, 60), doubledFirst.Size);
        Assert.Equal(new Size(40, 40), paddingFirst.Size);
    }

    [Fact]
    public void Padding_Modifier_Is_Reused_For_Equal_Descriptor()
    {
        var node = new ContainerNode(new BoxLayout());

        node.Modifiers.Set(new PaddingElement(Thickness.All(8)));
        var padding = Assert.IsType<PaddingModifierNode>(node.Modifiers[0]);

        node.Modifiers.Set(new PaddingElement(Thickness.All(8)));

        Assert.Same(padding, node.Modifiers[0]);
        Assert.Same(node, padding.Host);
    }

    [Fact]
    public void Size_Modifier_Fixes_Size_And_Tightens_Content()
    {
        var box = new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(20, 10)));
        box.Modifiers.Set(new SizeElement(100, 80));

        box.Measure(Constraints.Loose(200, 200), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(100, 80), box.Size);
        Assert.Equal(new Size(20, 10), box.Children[0].Size);
    }

    [Fact]
    public void Size_Modifier_Reports_Fixed_Intrinsic_Size()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new SizeElement(100, 80));

        Assert.Equal(100, node.MinIntrinsicWidth(double.PositiveInfinity));
        Assert.Equal(80, node.MinIntrinsicHeight(double.PositiveInfinity));
    }

    [Fact]
    public void FillMax_Modifier_Takes_Available_Space()
    {
        var box = new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(20, 10)));
        box.Modifiers.Set(new FillMaxElement());

        box.Measure(Constraints.Loose(120, 90), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(120, 90), box.Size);
    }

    [Fact]
    public void Offset_Modifier_Moves_Content_Without_Changing_Size()
    {
        var box = new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(40, 20)));
        box.Modifiers.Set(new OffsetElement(7, 9));

        box.Measure(Constraints.Loose(200, 200), new MeasureContext());
        box.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(40, 20), box.Size);
        Assert.Equal(new Point(7, 9), box.Children[0].Position);
    }

    private sealed class DoubleModifier : LayoutModifierNode
    {
        public override MeasureResult Measure(
            MeasureScope scope,
            Measurable content,
            Constraints constraints)
        {
            var placeable = content.Measure(constraints);
            var size = constraints.Constrain(new Size(placeable.Width * 2, placeable.Height * 2));
            return scope.Layout(size.Width, size.Height, s => s.Place(placeable, 0, 0));
        }
    }

    private sealed class DoubleElement : ModifierNodeElement<DoubleModifier>
    {
        protected override DoubleModifier Create() => new();

        protected override void Update(DoubleModifier node)
        {
        }

        public override bool Equals(object? obj) => obj is DoubleElement;

        public override int GetHashCode() => 0;
    }

    /// <summary>内置尺寸固定为 40x20 的策略，用来验证 modifier 的内在尺寸折叠。</summary>
    private sealed class IntrinsicPolicy : MeasurePolicy
    {
        public override MeasureResult Measure(
            MeasureScope scope,
            System.Collections.Generic.IReadOnlyList<Measurable> measurables,
            Constraints constraints) =>
            scope.Layout(0, 0, _ => { });

        public override double MinIntrinsicWidth(
            MeasureScope scope,
            System.Collections.Generic.IReadOnlyList<IntrinsicMeasurable> measurables,
            double height) => 40;

        public override double MaxIntrinsicWidth(
            MeasureScope scope,
            System.Collections.Generic.IReadOnlyList<IntrinsicMeasurable> measurables,
            double height) => 40;

        public override double MinIntrinsicHeight(
            MeasureScope scope,
            System.Collections.Generic.IReadOnlyList<IntrinsicMeasurable> measurables,
            double width) => 20;

        public override double MaxIntrinsicHeight(
            MeasureScope scope,
            System.Collections.Generic.IReadOnlyList<IntrinsicMeasurable> measurables,
            double width) => 20;
    }
}
