using System;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class DrawTests
{
    [Fact]
    public void Draw_Emits_Ops_In_Modifier_Order()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hi", TextStyle.Default);
        var node = new ContainerNode(new BoxLayout()).Add(text);
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));
        node.Modifiers.Add(new Clip());
        node.Modifiers.Add(new Border(Color.FromRgb(200, 200, 200)));

        node.Measure(Constraints.Tight(100, 40), new MeasureContext { TextShaper = shaper });
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        Assert.Collection(
            list.Ops,
            op => Assert.IsType<FillRoundedRectOp>(op),
            op => Assert.IsType<PushClipOp>(op),
            op => Assert.IsType<DrawTextOp>(op),
            op => Assert.IsType<StrokeRoundedRectOp>(op),
            op => Assert.IsType<PopOp>(op));
    }

    [Fact]
    public void DrawSelf_Records_Own_Content_Only()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hi", TextStyle.Default);
        var node = new ContainerNode(new BoxLayout()).Add(text);
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));

        node.Measure(Constraints.Tight(100, 40), new MeasureContext { TextShaper = shaper });
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.DrawSelf(list, new DrawContext());

        var op = Assert.IsType<FillRoundedRectOp>(Assert.Single(list.Ops));
        Assert.Equal(node.Bounds, op.Rect);
        Assert.True(node.IsSelfDrawValid);
    }

    [Fact]
    public void Draw_Still_Includes_Children_After_DrawSelf()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hi", TextStyle.Default);
        var node = new ContainerNode(new BoxLayout()).Add(text);
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));

        node.Measure(Constraints.Tight(100, 40), new MeasureContext { TextShaper = shaper });
        node.Place(Point.Zero, new PlacementContext());

        var selfList = new DrawList();
        node.DrawSelf(selfList, new DrawContext());

        var fullList = new DrawList();
        node.Draw(fullList, new DrawContext());

        Assert.Single(selfList.Ops);
        Assert.Contains(fullList.Ops, op => op is DrawTextOp);
        Assert.True(node.IsDrawValid);
    }

    [Fact]
    public void InvalidateDraw_Clears_Self_Draw_Validity()
    {
        var node = new ContainerNode();
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));
        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        node.DrawSelf(new DrawList(), new DrawContext());
        Assert.True(node.IsSelfDrawValid);

        node.InvalidateDraw();

        Assert.False(node.IsSelfDrawValid);
    }

    [Fact]
    public void InvalidateArrange_Keeps_Self_Draw_Validity()
    {
        var node = new ContainerNode();
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));
        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        node.DrawSelf(new DrawList(), new DrawContext());
        Assert.True(node.IsSelfDrawValid);

        node.InvalidateArrange();

        Assert.False(node.IsArrangeValid);
        Assert.True(node.IsSelfDrawValid);
    }

    [Fact]
    public void ZSortedChildren_React_To_Child_ZIndex_Change()
    {
        var first = new ContainerNode(new FixedSize(10, 10));
        var second = new ContainerNode(new FixedSize(10, 10));
        var root = new ContainerNode(new ColumnLayout());
        root.Add(first, second);

        root.Measure(Constraints.Tight(10, 20), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Node[] { first, second }, root.ZSortedChildren);

        first.ZIndex = 5;

        Assert.Equal(new Node[] { second, first }, root.ZSortedChildren);
    }

    [Fact]
    public void DrawSelfSections_Splits_Post_Content_Draws_Into_Overlay()
    {
        var node = new ContainerNode(new FixedSize(10, 10));
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));
        node.Modifiers.Add(new Border(Color.FromRgb(200, 200, 200)));
        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var content = new DrawList();
        var overlay = new DrawList();
        node.DrawSelfSections(content, overlay, new DrawContext());

        var fill = Assert.IsType<FillRoundedRectOp>(Assert.Single(content.Ops));
        Assert.Equal(node.Bounds, fill.Rect);

        var stroke = Assert.IsType<StrokeRoundedRectOp>(Assert.Single(overlay.Ops));
        Assert.Equal(node.Bounds, stroke.Rect);
    }

    [Fact]
    public void DrawSelfSections_Keeps_Open_Clips_Balanced_In_Both_Layers()
    {
        var node = new ContainerNode(new FixedSize(10, 10));
        node.Modifiers.Add(new Clip());
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));
        node.Modifiers.Add(new Border(Color.FromRgb(200, 200, 200)));
        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var content = new DrawList();
        var overlay = new DrawList();
        node.DrawSelfSections(content, overlay, new DrawContext());

        Assert.Collection(
            content.Ops,
            op => Assert.IsType<PushClipOp>(op),
            op => Assert.IsType<FillRoundedRectOp>(op),
            op => Assert.IsType<PopOp>(op));

        Assert.Collection(
            overlay.Ops,
            op => Assert.IsType<PushClipOp>(op),
            op => Assert.IsType<StrokeRoundedRectOp>(op),
            op => Assert.IsType<PopOp>(op));
    }

    [Fact]
    public void Draw_Text_Op_Holds_TextLayout_Not_Glyphs()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hello", TextStyle.Default);
        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });
        text.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        text.Draw(list, new DrawContext());

        var op = Assert.IsType<DrawTextOp>(Assert.Single(list.Ops));
        Assert.Same(text.LastLayout, op.Layout);
    }

    [Fact]
    public void DrawList_Is_Balanced_After_Push_And_Pop()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Add(new Clip());
        node.Measure(Constraints.Tight(50, 50), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        var depth = 0;
        foreach (var op in list.Ops)
        {
            if (op is PushClipOp || op is PushTransformOp)
                depth++;
            else if (op is PopOp)
                depth--;

            Assert.True(depth >= 0);
        }

        Assert.Equal(0, depth);
    }

    [Fact]
    public void DrawScope_Rejects_Unbalanced_Pop()
    {
        var node = new ContainerNode();
        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        var scope = new DrawScope(node, list, new DrawContext());

        Assert.Throws<InvalidOperationException>(() => scope.Pop());
    }

    [Fact]
    public void TextLayout_Draw_Uses_Backend_Context()
    {
        var shaper = new FixedTextShaper();
        var layout = shaper.Create("abc", TextStyle.Default, 100);
        var context = new NoopTextDrawingContext();

        layout.Draw(context, new Point(1, 2), Color.FromRgb(1, 2, 3));

        Assert.Equal(1, context.Count);
    }
}
