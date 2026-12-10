using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>双端滑杆契约：就近选拇指拖动、不交叉、双拇指键盘与语义、档位吸附、禁用。</summary>
public sealed class RangeSliderTests
{
    [Fact]
    public void Press_Selects_Nearest_Thumb_And_Drag_Moves_It()
    {
        var reported = new List<(float Start, float End)>();
        var finished = 0;
        ContainerNode node = null!;
        node = RangeSliderControl.Create(20f, 80f, (s, e) =>
        {
            reported.Add((s, e));
            DrawOf(node).StartValue = s;
            DrawOf(node).EndValue = e;
        }, min: 0f, max: 100f, onValueChangeFinished: () => finished++);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 拇指中心：起 46、止 154。x=180 就近结束拇指，值 170/180*100≈94.4。
        Send(processor, node, PointerEventType.Press, new Point(180, 12));
        Send(processor, node, PointerEventType.Move, new Point(10, 12));
        Send(processor, node, PointerEventType.Release, new Point(10, 12));

        Assert.Equal(2, reported.Count);
        Assert.Equal((20f, reported[0].End), reported[0]);
        Assert.InRange(reported[0].End, 94f, 95f);
        // 拖回左侧不得越过起始拇指。
        Assert.Equal((20f, 20f), reported[1]);
        Assert.Equal(1, finished);
    }

    [Fact]
    public void Start_Thumb_Cannot_Cross_End_Thumb()
    {
        (float Start, float End)? captured = null;
        ContainerNode node = null!;
        node = RangeSliderControl.Create(30f, 60f, (s, e) =>
        {
            captured = (s, e);
            DrawOf(node).StartValue = s;
            DrawOf(node).EndValue = e;
        }, min: 0f, max: 100f);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // x=30 就近起始拇指（中心 64），拖到最右端 200：停在结束拇指 60。
        Send(processor, node, PointerEventType.Press, new Point(30, 12));
        Send(processor, node, PointerEventType.Release, new Point(30, 12));
        Send(processor, node, PointerEventType.Press, new Point(60, 12));
        Send(processor, node, PointerEventType.Move, new Point(200, 12));

        Assert.Equal((60f, 60f), captured);
    }

    [Fact]
    public void Keyboard_Moves_Focused_Thumb_To_Bounds()
    {
        var finished = 0;
        ContainerNode node = null!;
        node = RangeSliderControl.Create(20f, 80f, (s, e) =>
        {
            DrawOf(node).StartValue = s;
            DrawOf(node).EndValue = e;
        }, min: 0f, max: 100f, onValueChangeFinished: () => finished++);
        Layout(node, 200, 24);

        var owner = new FocusOwner(node);
        var focusables = node.Children.Select(c => c.Modifiers.Find<Focusable>()!).ToList();
        Assert.Equal(2, focusables.Count);
        Assert.True(owner.RequestFocus(focusables[0]));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Home, KeyEventType.KeyDown)));
        Assert.Equal(0f, DrawOf(node).StartValue);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.Equal(80f, DrawOf(node).StartValue);
        Assert.Equal(2, finished);

        Assert.True(owner.RequestFocus(focusables[1]));
        // 结束拇指当前 80、起始拇指已顶到 80：PageDown 被钳在起始拇指处（不交叉），值不变但事件仍被消费。
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(80f, DrawOf(node).EndValue);
        Assert.Equal(2, finished);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));
        Assert.Equal(81f, DrawOf(node).EndValue);
        Assert.Equal(3, finished);
    }

    [Fact]
    public void Steps_Snaps_Both_Thumbs()
    {
        (float Start, float End)? captured = null;
        ContainerNode node = null!;
        node = RangeSliderControl.Create(0f, 100f, (s, e) =>
        {
            captured = (s, e);
            DrawOf(node).StartValue = s;
            DrawOf(node).EndValue = e;
        }, min: 0f, max: 100f, steps: 3);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 结束拇指中心 190；x=180 原始值 94.4 吸附到 100（与当前值相同，不上报）。
        Send(processor, node, PointerEventType.Press, new Point(180, 12));
        Assert.Null(captured);
        Send(processor, node, PointerEventType.Release, new Point(180, 12));

        // 起始拇指中心 10；按下 x=100 原始 50 吸附到 50（档位 0/25/50/75/100）。
        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Assert.Equal((50f, 100f), captured);
    }

    [Fact]
    public void Semantics_Each_Thumb_Has_Its_Own_Range_And_SetProgress()
    {
        ContainerNode node = null!;
        node = RangeSliderControl.Create(20f, 80f, (s, e) =>
        {
            DrawOf(node).StartValue = s;
            DrawOf(node).EndValue = e;
        }, min: 0f, max: 100f);

        // 两拇指为内部子节点，各自一份语义（同节点两份配置会在语义树构建时键冲突）。
        Assert.Equal(2, node.Children.Count);
        var startSemantics = node.Children[0].Modifiers.Find<Semantics>()!;
        var endSemantics = node.Children[1].Modifiers.Find<Semantics>()!;

        Assert.Equal(new ProgressBarRangeInfo(20f, 0f, 80f), startSemantics.ProgressBarRangeInfo);
        Assert.Equal(new ProgressBarRangeInfo(80f, 20f, 100f), endSemantics.ProgressBarRangeInfo);

        Assert.True(startSemantics.SetProgress!(50f));
        Assert.Equal(50f, DrawOf(node).StartValue);

        // 结束拇指不得被设到起始拇指之下（钳到起始拇指值 50，与当前结束值 80 不同 -> 无变化上报为 false）。
        // 注：此处先把结束拇指设到 50，再重复设 50 应返回 false。
        Assert.True(endSemantics.SetProgress!(50f));
        Assert.Equal(50f, DrawOf(node).EndValue);
        Assert.False(endSemantics.SetProgress!(50f));
    }

    [Fact]
    public void Disabled_Ignores_Pointer_Keys_And_Semantics()
    {
        var changes = 0;
        var node = RangeSliderControl.Create(20f, 80f, (_, _) => changes++, min: 0f, max: 100f, enabled: false);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Send(processor, node, PointerEventType.Release, new Point(100, 12));
        Assert.Equal(0, changes);

        var owner = new FocusOwner(node);
        var focusable = node.Children[0].Modifiers.Find<Focusable>()!;
        Assert.True(owner.RequestFocus(focusable));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));

        foreach (var child in node.Children)
            Assert.Null(child.Modifiers.Find<Semantics>()!.SetProgress);
    }

    [Fact]
    public void Value_Setters_Clamp_Against_Other_Thumb()
    {
        var node = RangeSliderControl.Create(30f, 60f, (_, _) => { }, min: 0f, max: 100f);

        DrawOf(node).StartValue = 90f;
        Assert.Equal(60f, DrawOf(node).StartValue);

        DrawOf(node).EndValue = 10f;
        Assert.Equal(60f, DrawOf(node).EndValue);
    }

    [Fact]
    public void Semantics_Tree_Builds_With_Two_Thumb_Nodes()
    {
        var node = RangeSliderControl.Create(20f, 80f, (_, _) => { }, min: 0f, max: 100f);
        var root = new ContainerNode(new BoxLayout());
        root.Add(node);
        root.Measure(Constraints.Tight(200, 24), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        // 语义树构建不得因两拇指键冲突抛错，且两个拇指各成一节点（回归 Demo 崩溃）。
        var owner = new SemanticsOwner(root);
        var sliders = owner.AllNodes
            .Where(n => n.Config.TryGet(SemanticsProperties.ProgressBarRangeInfo, out _))
            .ToList();
        Assert.Equal(2, sliders.Count);
    }

    [Fact]
    public async Task Hover_Enlarges_Only_Thumb_Under_Pointer()
    {
        var clock = new ManualFrameClock();
        var node = RangeSliderControl.Create(20f, 80f, (_, _) => { }, min: 0f, max: 100f, clock: clock);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 移动到轨道中段（远离两拇指）：都不放大。
        Send(processor, node, PointerEventType.Move, new Point(100, 12));
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(12 * 0.86f, DrawOf(node).StartInnerAnimValue);
        Assert.Equal(12 * 0.86f, DrawOf(node).EndInnerAnimValue);

        // 移动到结束拇指（中心 x≈153）：只放大结束拇指。
        Send(processor, node, PointerEventType.Move, new Point(153, 12));
        for (var i = 0; i < 40 && DrawOf(node).EndInnerAnimValue < 14f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(14f, DrawOf(node).EndInnerAnimValue);
        Assert.Equal(12 * 0.86f, DrawOf(node).StartInnerAnimValue);
    }

    static RangeSliderDrawModifierNode DrawOf(Node node) => node.Modifiers.Find<RangeSliderDrawModifierNode>()!;

    static void Layout(Node node, double width, double height)
    {
        node.Measure(Constraints.Tight(width, height), new MeasureContext());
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
