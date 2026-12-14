using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class NodeCoordinatorTests
{
    private static void Layout(Node root, double width = 200, double height = 200)
    {
        root.Measure(Constraints.Loose(width, height), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    private static Node BoxWithContent()
    {
        // 内容固定 40x40；加 8 的内边距后节点是 56x56。
        return new ContainerNode(new BoxLayout()).Add(new FixedNode(new Size(40, 40)));
    }

    [Fact]
    public void Padding_Before_PointerInput_Shrinks_Hit_Area_To_Content()
    {
        var node = BoxWithContent();
        node.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        node.Modifiers.Add(new RecordingPointerInput());

        Layout(node);

        Assert.Equal(new Size(56, 56), node.Size);

        // 内边距是外层：pointer input 在内容区里，4,4 落在内边距上，不算命中。
        Assert.Empty(node.HitTest(new Point(4, 4)).Paths);

        var path = Assert.Single(node.HitTest(new Point(10, 10)).Paths);
        Assert.Equal(new Point(8, 8), path[0].LocalOffset);
        Assert.Equal(new Size(40, 40), path[0].LocalSize);
    }

    [Fact]
    public void PointerInput_Before_Padding_Keeps_Full_Node_Hit_Area()
    {
        var node = BoxWithContent();
        node.Modifiers.Add(new RecordingPointerInput());
        node.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        Layout(node);

        Assert.Equal(new Size(56, 56), node.Size);

        // pointer input 是外层：整个 56x56 都是它的命中区，包括内边距。
        var path = Assert.Single(node.HitTest(new Point(4, 4)).Paths);
        Assert.Equal(Point.Zero, path[0].LocalOffset);
        Assert.Equal(new Size(56, 56), path[0].LocalSize);
    }

    [Fact]
    public void Modifier_Order_Changes_Hit_Area_Both_Ways()
    {
        var paddingFirst = BoxWithContent();
        paddingFirst.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        paddingFirst.Modifiers.Add(new RecordingPointerInput());

        var pointerFirst = BoxWithContent();
        pointerFirst.Modifiers.Add(new RecordingPointerInput());
        pointerFirst.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        Layout(paddingFirst);
        Layout(pointerFirst);

        // 同一个根坐标：padding 在外时只有内容区命中，pointer input 在外时整块命中。
        Assert.False(paddingFirst.HitTest(new Point(2, 2)).HasHit);
        Assert.True(pointerFirst.HitTest(new Point(2, 2)).HasHit);

        // 内容边缘也一样：54,54 只落在 pointer input 外层的空间里。
        Assert.False(paddingFirst.HitTest(new Point(54, 54)).HasHit);
        Assert.True(pointerFirst.HitTest(new Point(54, 54)).HasHit);
    }

    [Fact]
    public void Coordinator_Records_Content_Offset_And_Size()
    {
        var node = BoxWithContent();
        node.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        Layout(node);

        var coordinator = Assert.IsType<NodeCoordinator>(node.OuterCoordinator);

        Assert.Same(node, coordinator.Owner);
        Assert.Equal(new Size(56, 56), coordinator.Size);
        Assert.Equal(new Size(40, 40), coordinator.ContentSize);
        Assert.Equal(new Point(8, 8), coordinator.ContentOffset);
        Assert.Equal(Point.Zero, coordinator.LocalOffsetInNode);
        Assert.Equal(new Point(8, 8), coordinator.ContentOffsetInNode);
        Assert.Null(coordinator.Outer);
        Assert.Null(coordinator.Inner);
    }

    [Fact]
    public void Nested_Layout_Modifiers_Accumulate_Coordinate_Spaces()
    {
        var node = BoxWithContent();
        node.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        node.Modifiers.Add(new OffsetModifierNode(new Point(3, 4)));
        node.Modifiers.Add(new RecordingPointerInput());

        Layout(node);

        var padding = Assert.IsType<NodeCoordinator>(node.OuterCoordinator);
        var offset = Assert.IsType<NodeCoordinator>(padding.Inner);

        Assert.Same(offset, padding.Inner);
        Assert.Same(padding, offset.Outer);

        // padding 在外把内容放到 (8,8)；offset 在内再挪 (3,4)。
        Assert.Equal(new Point(8, 8), padding.ContentOffset);
        Assert.Equal(new Point(3, 4), offset.ContentOffset);
        Assert.Equal(new Point(8, 8), offset.LocalOffsetInNode);
        Assert.Equal(new Point(11, 12), offset.ContentOffsetInNode);

        var path = Assert.Single(node.HitTest(new Point(11, 12)).Paths);
        Assert.Equal(new Point(11, 12), path[0].LocalOffset);
        Assert.Empty(node.HitTest(new Point(9, 9)).Paths);
    }

    [Fact]
    public void Clip_Follows_Padding_Order_In_Hit_Test()
    {
        var clipInner = BoxWithContent();
        clipInner.Modifiers.Add(new RecordingPointerInput());
        clipInner.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        clipInner.Modifiers.Add(new Clip());

        var clipOuter = BoxWithContent();
        clipOuter.Modifiers.Add(new Clip());
        clipOuter.Modifiers.Add(new RecordingPointerInput());
        clipOuter.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        Layout(clipInner);
        Layout(clipOuter);

        // 指针命中区都是整个节点；clip 在 padding 之后时，内边距上的点被内容区裁剪掉。
        Assert.Empty(clipInner.HitTest(new Point(4, 4)).Paths);
        Assert.Single(clipInner.HitTest(new Point(10, 10)).Paths);

        // clip 在 padding 之前时，整个节点都在裁剪范围内。
        Assert.Single(clipOuter.HitTest(new Point(4, 4)).Paths);
    }

    [Fact]
    public void Pointer_Event_Is_Localized_To_PointerInput_Coordinate_Space()
    {
        var pointerInput = new RecordingPointerInput();
        var node = BoxWithContent();
        node.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));
        node.Modifiers.Add(pointerInput);

        Layout(node);

        var router = new PointerRouter(new HitTester()) { Root = node };
        Assert.True(router.Down(new Point(10, 10)));

        var press = Assert.Single(
            pointerInput.Events,
            e => e.Type == PointerEventType.Press && e.Pass == PointerEventPass.Main);

        // 根坐标 (10,10) 减去内边距 (8,8)，pointer input 看到 (2,2)，尺寸是内容区。
        Assert.Equal(new Point(2, 2), press.Position);
        Assert.Equal(new Size(40, 40), press.Size);
    }

    [Fact]
    public void Pointer_Event_Keeps_Node_Space_When_PointerInput_Is_Outer()
    {
        var pointerInput = new RecordingPointerInput();
        var node = BoxWithContent();
        node.Modifiers.Add(pointerInput);
        node.Modifiers.Add(new PaddingModifierNode(Thickness.All(8)));

        Layout(node);

        var router = new PointerRouter(new HitTester()) { Root = node };
        Assert.True(router.Down(new Point(10, 10)));

        var press = Assert.Single(
            pointerInput.Events,
            e => e.Type == PointerEventType.Press && e.Pass == PointerEventPass.Main);

        // pointer input 是外层，不做偏移，并看到整个节点尺寸。
        Assert.Equal(new Point(10, 10), press.Position);
        Assert.Equal(new Size(56, 56), press.Size);
    }

    /// <summary>选择头同款链（MinSize 外、Size 内）：量测被下限钳到 296、期望宽 200，
    /// 父槽拉伸排列到 652 时，内层绘制空间必须跟随排列宽 652——差量 96 是约束钳制产物、
    /// 不是内边距，扣掉会让自绘边框只画 556 宽、右侧内容（如年段文本）溢出框外。</summary>
    [Fact]
    public void Size_Layer_DrawSpace_Follows_Stretched_Arranged_Size()
    {
        var draw = new RecordingDraw();
        var node = BoxWithContent();
        node.Modifiers.Add(new MinSizeModifierNode(296, 32));
        node.Modifiers.Add(new SizeModifierNode(200, null));
        node.Modifiers.Add(draw);

        node.Measure(Constraints.Loose(652, 200), new MeasureContext());
        Assert.Equal(296, node.MeasuredSize.Width);
        node.ArrangeAt(0, 0, new Size(652, node.MeasuredSize.Height));

        node.Draw(new DrawList(), new DrawContext());

        Assert.Equal(652, draw.Bounds.Width);
    }

    [Fact]
    public void Size_Layer_HitSpace_Follows_Stretched_Arranged_Size()
    {
        var node = BoxWithContent();
        node.Modifiers.Add(new MinSizeModifierNode(296, 32));
        node.Modifiers.Add(new SizeModifierNode(200, null));
        node.Modifiers.Add(new RecordingPointerInput());

        node.Measure(Constraints.Loose(652, 200), new MeasureContext());
        node.ArrangeAt(0, 0, new Size(652, node.MeasuredSize.Height));

        // 拉伸区右端（600 > 钳制差量界 556）必须命中，且内层看到完整排列宽。
        var path = Assert.Single(node.HitTest(new Point(600, 10)).Paths);
        Assert.Equal(652, path[0].LocalSize!.Value.Width);
    }

    /// <summary>MaxSize 是排列硬上限：父槽拉伸也不能越过（WinUI MaxWidth 语义，选择头 456 钳制依赖此）。</summary>
    [Fact]
    public void ArrangeAt_Clamps_To_MaxSizeModifier()
    {
        var node = BoxWithContent();
        node.Modifiers.Add(new MaxSizeModifierNode(100, null));

        node.Measure(Constraints.Loose(500, 200), new MeasureContext());
        node.ArrangeAt(0, 0, new Size(300, 50));

        Assert.Equal(100, node.ArrangedSize.Width);
        Assert.Equal(50, node.ArrangedSize.Height);
    }

    private sealed class RecordingDraw : DrawModifierNode
    {
        public Rect Bounds { get; private set; }

        public override void Draw(DrawScope scope, DrawNext next)
        {
            Bounds = scope.SpaceBounds;
            next(scope);
        }
    }

    private sealed class RecordingPointerInput : PointerInputModifierNode
    {
        public List<(PointerEventType Type, PointerEventPass Pass, Point Position, Size Size)> Events { get; } = new();

        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size) =>
            Events.Add((pointerEvent.Type, pass, pointerEvent.Position, size));

        public override void OnCancelPointerInput()
        {
        }
    }
}
