using System;
using System.Collections.Generic;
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

    /// <summary>AnimatedClip 裁剪窗公式：以轴为中心由 MinHeight 向全开高生长；轴偏离中线时
    /// 全开高取 2×长边距保证盖满整节点（轴距顶 121 / 节点高 283 时全开须覆盖 0..283）。</summary>
    [Fact]
    public void AnimatedClip_GrowsFromCenter_CoversFullNodeAtEnd()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hi", TextStyle.Default);
        var node = new ContainerNode(new BoxLayout()).Add(text);
        var progress = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float);
        var animatedClip = new AnimatedClip(progress, centerFromTop: 121, minHeight: 40, radius: CornerRadius.All(4));
        node.Modifiers.Add(animatedClip);

        // 渲染层按 FindAll<Clip> 为子树建裁剪容器：AnimatedClip 必须经 Clip 基类被发现，
        // 否则只有自身绘制被裁、子视觉内容不受影响（回归防线）。
        Assert.Contains(node.Modifiers.FindAll<Clip>(), clip => ReferenceEquals(clip, animatedClip));

        node.Measure(Constraints.Tight(296, 283), new MeasureContext { TextShaper = shaper });
        node.Place(Point.Zero, new PlacementContext());

        PushClipOp ClipAt(float p)
        {
            progress.SnapTo(p);
            var list = new DrawList();
            node.Draw(list, new DrawContext());
            return list.Ops.OfType<PushClipOp>().First();
        }

        var start = ClipAt(0f);
        Assert.Equal(40, start.Rect.Height, 3);
        Assert.Equal(121, start.Rect.Y + start.Rect.Height / 2, 3);

        var mid = ClipAt(0.5f);
        // 全开高 = 2×max(121, 283−121) = 324；中点高 = 40 + (324−40)/2 = 182，仍以轴为中心。
        Assert.Equal(182, mid.Rect.Height, 3);
        Assert.Equal(121, mid.Rect.Y + mid.Rect.Height / 2, 3);

        var end = ClipAt(1f);
        Assert.True(end.Rect.Y <= 0 && end.Rect.Bottom >= 283,
            $"全开裁剪窗须盖满整节点高：rect={end.Rect}");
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
    public void DrawSelfSections_Restores_Draw_Validity()
    {
        var node = new ContainerNode();
        node.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));
        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.False(node.IsDrawValid);

        node.DrawSelfSections(new DrawList(), new DrawList(), new DrawContext());

        Assert.True(node.IsDrawValid);
        Assert.True(node.IsSelfDrawValid);
    }

    [Fact]
    public void InvalidateDraw_Bubbles_To_Root_Even_When_Already_Invalid_By_Measure()
    {
        // 复现（下拉面板悬停冻结）：量测执行直接把节点置失效（不发事件），
        // 此后绘制失效若在已失效节点上早退，冒泡断裂、宿主永远收不到绘制失效。
        var root = new ContainerNode(new ColumnLayout());
        var child = new ContainerNode();
        child.Modifiers.Add(new Background(Color.FromRgb(10, 20, 30)));
        root.Add(child);
        root.Measure(Constraints.Tight(10, 10), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
        Assert.False(child.IsSelfDrawValid);

        var rootDrawEvents = 0;
        root.Invalidated += (_, phase) =>
        {
            if (phase == InvalidationPhase.Draw)
                rootDrawEvents++;
        };

        child.InvalidateDraw();

        Assert.Equal(1, rootDrawEvents);
        Assert.True(root.SubtreeVisualDirty);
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
    public void Draw_Background_Follows_Padding_Order()
    {
        var outer = Box(20, 10);
        outer.Modifiers.Add(new Background(Color.FromRgb(1, 2, 3)));
        outer.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        var inner = Box(20, 10);
        inner.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        inner.Modifiers.Add(new Background(Color.FromRgb(1, 2, 3)));

        Layout(outer);
        Layout(inner);

        var outerFill = Assert.IsType<FillRoundedRectOp>(
            Assert.Single(RecordSelf(outer)));
        var innerFill = Assert.IsType<FillRoundedRectOp>(
            Assert.Single(RecordSelf(inner)));

        // background 在外画整个 36x26；padding 在外时 background 只画内容区 20x10。
        Assert.Equal(outer.Bounds, outerFill.Rect);
        Assert.Equal(new Rect(8, 8, 20, 10), innerFill.Rect);
    }

    [Fact]
    public void Draw_Clip_Follows_Padding_Order()
    {
        var outer = Box(20, 10);
        outer.Modifiers.Add(new Clip(Thickness.All(2)));
        outer.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        var inner = Box(20, 10);
        inner.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        inner.Modifiers.Add(new Clip(Thickness.All(2)));

        Layout(outer);
        Layout(inner);

        var outerClip = Assert.IsType<PushClipOp>(RecordSelf(outer)[0]);
        var innerClip = Assert.IsType<PushClipOp>(RecordSelf(inner)[0]);

        // clip 在外：(0,0,36,26) 内缩 2；padding 在外：内容区 (8,8,20,10) 内缩 2。
        Assert.Equal(new Rect(2, 2, 32, 22), outerClip.Rect);
        Assert.Equal(new Rect(10, 10, 16, 6), innerClip.Rect);
    }

    [Fact]
    public void Draw_Border_Restores_Outer_Space_After_Padding()
    {
        var outer = Box(20, 10);
        outer.Modifiers.Add(new Border(Color.FromRgb(9, 9, 9)));
        outer.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        var inner = Box(20, 10);
        inner.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        inner.Modifiers.Add(new Border(Color.FromRgb(9, 9, 9)));

        Layout(outer);
        Layout(inner);

        var outerStroke = Assert.IsType<StrokeRoundedRectOp>(
            Assert.Single(RecordSelf(outer)));
        var innerStroke = Assert.IsType<StrokeRoundedRectOp>(
            Assert.Single(RecordSelf(inner)));

        // border 在内容之后画：外层 border 要恢复外层空间再描边。
        Assert.Equal(outer.Bounds, outerStroke.Rect);
        Assert.Equal(new Rect(8, 8, 20, 10), innerStroke.Rect);
    }

    [Fact]
    public void Nested_Layout_Modifiers_Accumulate_In_Draw_Space()
    {
        var node = Box(20, 10);
        node.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        node.Modifiers.Add(new OffsetModifierNode(new Point(3, 4)));
        node.Modifiers.Add(new Background(Color.FromRgb(1, 2, 3)));

        Layout(node);

        var fill = Assert.IsType<FillRoundedRectOp>(
            Assert.Single(RecordSelf(node)));

        // padding 把内容放到 (8,8)，offset 再挪 (3,4)：background 画在 (11,12)。
        Assert.Equal(new Rect(11, 12, 20, 10), fill.Rect);
    }

    [Fact]
    public void Padding_Offsets_Leaf_Content_Drawing()
    {
        var shaper = new FixedTextShaper();
        var text = new TextNode(shaper, "hi", TextStyle.Default);
        text.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        text.Measure(Constraints.Loose(200, 200), new MeasureContext { TextShaper = shaper });
        text.Place(Point.Zero, new PlacementContext());

        var op = Assert.IsType<DrawTextOp>(Assert.Single(RecordSelf(text)));

        // 文本内容在 padding 的内容空间里，原点从 (0,0) 移到 (8,8)。
        Assert.Equal(new Point(8, 8), op.Origin);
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

    private static Node Box(double width, double height) =>
        new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(width, height)));

    private static void Layout(Node node)
    {
        node.Measure(Constraints.Loose(200, 200), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    private static IReadOnlyList<DrawOp> RecordSelf(Node node)
    {
        var list = new DrawList();
        node.DrawSelf(list, new DrawContext());
        return list.Ops;
    }
}
