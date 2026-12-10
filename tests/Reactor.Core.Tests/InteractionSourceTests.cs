using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>交互快照与通用视觉件契约：Clickable 写入三态、视觉节点绘制期读快照、变化自动失效重绘。</summary>
public sealed class InteractionSourceTests
{
    [Fact]
    public void Clickable_Writes_Hover_And_Press_To_Source()
    {
        var source = new InteractionSource();
        var container = MakeContainer(source);
        Layout(container);
        var processor = new PointerInputEventProcessor();

        // 悬停经 Move 合成 Enter（与处理器既有口径一致）。
        Send(processor, container, PointerEventType.Move, new Point(10, 10));
        Assert.True(source.IsHovered);
        Assert.False(source.IsPressed);

        Send(processor, container, PointerEventType.Press, new Point(10, 10));
        Assert.True(source.IsPressed);

        // 按下后移出边界：按下态清除（与 Clickable 自身口径一致；悬停在按下捕获期间保持）。
        Send(processor, container, PointerEventType.Move, new Point(500, 10));
        Assert.False(source.IsPressed);
    }

    [Fact]
    public void StatefulBackground_Resolves_Color_From_Interaction_State()
    {
        var source = new InteractionSource();
        var node = new StatefulBackgroundModifierNode
        {
            Source = source,
            Radius = CornerRadius.All(4),
            ColorResolver = state => state.Pressed ? Color.FromRgb(30, 30, 30)
                : state.Hovered ? Color.FromRgb(20, 20, 20)
                : Color.FromRgb(10, 10, 10),
        };
        var container = MakeContainer(source, node);
        Layout(container);

        Assert.Equal(Color.FromRgb(10, 10, 10), SingleFill(container));

        var processor = new PointerInputEventProcessor();
        Send(processor, container, PointerEventType.Move, new Point(10, 10));
        // 快照变化自动让宿主节点失效（绘制期读即订阅），无需手动 InvalidateDraw。
        Assert.False(container.IsSelfDrawValid);
        Assert.Equal(Color.FromRgb(20, 20, 20), SingleFill(container));

        Send(processor, container, PointerEventType.Press, new Point(10, 10));
        Assert.Equal(Color.FromRgb(30, 30, 30), SingleFill(container));
    }

    [Fact]
    public void FocusRing_Draws_Double_Ring_Only_When_Focused()
    {
        var source = new InteractionSource();
        var container = MakeContainer(source, new FocusRingModifierNode { Source = source });
        Layout(container);

        Assert.Empty(DrawOps(container).OfType<StrokeRoundedRectOp>());

        source.SetFocused(true);
        var strokes = DrawOps(container).OfType<StrokeRoundedRectOp>().ToList();
        Assert.Equal(2, strokes.Count);
        Assert.Equal(ThemeAmbient.Peek.FocusStrokeColorOuter, SolidOf(strokes[0].Stroke));
        Assert.Equal(ThemeAmbient.Peek.FocusStrokeColorInner, SolidOf(strokes[1].Stroke));
    }

    [Fact]
    public void KeyActivate_Fires_On_Space_And_Enter_When_Enabled()
    {
        var activations = 0;
        var container = new ContainerNode(new BoxLayout(), NodeKind.Container);
        container.Modifiers.AddPinned(new Focusable());
        container.Modifiers.AddPinned(new KeyActivateModifierNode { Callback = () => activations++ });
        Layout(container);

        var owner = new FocusOwner(container);
        Assert.True(owner.RequestFocus(container.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(2, activations);

        container.Modifiers.Find<KeyActivateModifierNode>()!.Enabled = false;
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(2, activations);
    }

    [Fact]
    public void RefreshHover_Moves_Hover_With_Content_Under_Stationary_Cursor()
    {
        var sourceA = new InteractionSource();
        var sourceB = new InteractionSource();
        var itemA = new FixedNode(new Size(100, 36));
        itemA.Modifiers.AddPinned(new Clickable { InteractionSource = sourceA });
        var itemB = new FixedNode(new Size(100, 36));
        itemB.Modifiers.AddPinned(new Clickable { InteractionSource = sourceB });
        var column = new ContainerNode(new ColumnLayout());
        column.Add(itemA, itemB);
        var state = new ScrollState();
        var scroll = new ScrollNode(state);
        scroll.Add(column);

        scroll.Measure(Constraints.Tight(100, 36), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        var processor = new PointerInputEventProcessor();

        Send(processor, scroll, PointerEventType.Move, new Point(10, 10));
        Assert.True(sourceA.IsHovered);
        Assert.False(sourceB.IsHovered);

        // 内容在静止光标下滚动（无 Move 事件）：布局后 RefreshHover 须把悬停纠正到现在位于光标下的项。
        state.ScrollTo(36f);
        scroll.Measure(Constraints.Tight(100, 36), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        processor.RefreshHover(scroll);

        Assert.False(sourceA.IsHovered);
        Assert.True(sourceB.IsHovered);
    }

    static ContainerNode MakeContainer(InteractionSource source, params ModifierNode[] extra)
    {
        var container = new ContainerNode(new BoxLayout(), NodeKind.Container);
        container.Modifiers.AddPinned(new SizeModifierNode(100, 40));
        foreach (var node in extra)
            container.Modifiers.AddPinned(node);

        container.Modifiers.AddPinned(new Clickable { InteractionSource = source });
        return container;
    }

    static Color SingleFill(Node node)
    {
        var fill = Assert.Single(DrawOps(node).OfType<FillRoundedRectOp>());
        return Assert.IsType<SolidColor>(fill.Fill).Color;
    }

    static Color SolidOf(Brush brush) => Assert.IsType<SolidColor>(brush).Color;

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return new List<DrawOp>(list.Ops);
    }

    static void Layout(Node node)
    {
        node.Measure(Constraints.Tight(100, 40), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static void Send(PointerInputEventProcessor processor, Node root, PointerEventType type, Point position) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            }));
}
