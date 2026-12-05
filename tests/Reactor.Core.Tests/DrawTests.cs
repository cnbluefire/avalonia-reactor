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
