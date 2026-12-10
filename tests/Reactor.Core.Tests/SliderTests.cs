using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>滑杆契约：指针拖动/完成回调、档位吸附、键盘步进、禁用、语义进度。</summary>
public sealed class SliderTests
{
    [Fact]
    public void Pointer_Press_Jumps_And_Drag_Reports_Values_Then_Finishes()
    {
        var reported = new List<float>();
        var finished = 0;
        SliderNode node = null!;
        node = new SliderNode(0f, v =>
        {
            reported.Add(v);
            node.Value = v;
        }, onValueChangeFinished: () => finished++);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 轨道 10..190：x=100 为中点 0.5，x=190 为端点 1。
        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Send(processor, node, PointerEventType.Move, new Point(190, 12));
        Send(processor, node, PointerEventType.Release, new Point(190, 12));

        Assert.Equal(new[] { 0.5f, 1f }, reported);
        Assert.Equal(1f, node.Value);
        Assert.Equal(1, finished);
    }

    [Fact]
    public void Steps_Snaps_Pointer_Value_To_Grid()
    {
        float? captured = null;
        SliderNode node = null!;
        node = new SliderNode(0f, v =>
        {
            captured = v;
            node.Value = v;
        }, steps: 3);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 原始分数 0.3 吸附到四分位档 0.25。
        Send(processor, node, PointerEventType.Press, new Point(64, 12));

        Assert.Equal(0.25f, captured);
        Assert.Equal(0.25f, node.Value);
    }

    [Fact]
    public void Keyboard_Arrows_Page_Home_End_Step_And_Finish_Each_Change()
    {
        var finished = 0;
        SliderNode node = null!;
        node = new SliderNode(40f, v => node.Value = v, min: 0f, max: 100f,
            onValueChangeFinished: () => finished++);
        Layout(node, 200, 24);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));
        Assert.Equal(41f, node.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(31f, node.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.Equal(100f, node.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Home, KeyEventType.KeyDown)));
        Assert.Equal(0f, node.Value);

        Assert.Equal(4, finished);
    }

    [Fact]
    public void Keyboard_At_Bound_Is_Consumed_Without_Callbacks()
    {
        var changes = 0;
        var node = new SliderNode(100f, _ => changes++, min: 0f, max: 100f);
        Layout(node, 200, 24);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_Keyboard_And_Semantics_SetProgress()
    {
        float? captured = null;
        var node = new SliderNode(0.5f, v => captured = v, enabled: false);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Send(processor, node, PointerEventType.Release, new Point(100, 12));
        Assert.Null(captured);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));

        var semantics = node.Modifiers.Find<Semantics>();
        Assert.NotNull(semantics);
        Assert.Null(semantics!.SetProgress);
        Assert.Equal(new ProgressBarRangeInfo(0.5f, 0f, 1f), semantics.ProgressBarRangeInfo);
        Assert.Equal(SemanticsRole.Slider, semantics.Role);
    }

    [Fact]
    public void Semantics_SetProgress_Reports_Change_And_Finishes()
    {
        var finished = 0;
        SliderNode node = null!;
        node = new SliderNode(0f, v => node.Value = v, onValueChangeFinished: () => finished++);
        var semantics = node.Modifiers.Find<Semantics>()!;
        var setProgress = semantics.SetProgress!;
        Assert.NotNull(setProgress);

        Assert.True(setProgress(0.7f));
        Assert.Equal(0.7f, node.Value);
        Assert.Equal(1, finished);
        Assert.Equal(0.7f, semantics.ProgressBarRangeInfo!.Value);

        // 同值不再上报（同 Compose：无变化返回 false、不触发完成回调）。
        Assert.False(setProgress(0.7f));
        Assert.Equal(1, finished);
    }

    [Fact]
    public void Value_Setter_Clamps_And_Snaps()
    {
        var node = new SliderNode(0f, _ => { }, min: 0f, max: 10f, steps: 4);

        node.Value = 99f;
        Assert.Equal(10f, node.Value);

        node.Value = 3.2f;
        Assert.Equal(4f, node.Value);
    }

    [Fact]
    public async Task Hover_Enlarges_Inner_Only_Over_Thumb_Not_Track()
    {
        var clock = new ManualFrameClock();
        var node = new SliderNode(0.5f, _ => { }, clock: clock);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 拇指在值 0.5 处（中心 x=100）；内点常态直径 12*0.86。
        Assert.Equal(12 * 0.86f, node.InnerAnimValue);

        // 移动到轨道上（远离拇指）：不放大（模板根状态只变色、不缩放）。
        Send(processor, node, PointerEventType.Move, new Point(30, 12));
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(12 * 0.86f, node.InnerAnimValue);

        // 移动到拇指上：放大到 14。
        Send(processor, node, PointerEventType.Move, new Point(100, 12));
        for (var i = 0; i < 40 && node.InnerAnimValue < 14f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(14f, node.InnerAnimValue);

        // 移回轨道：缩回常态。
        Send(processor, node, PointerEventType.Move, new Point(30, 12));
        for (var i = 0; i < 40 && node.InnerAnimValue > 12 * 0.86f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(12 * 0.86f, node.InnerAnimValue);
    }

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
