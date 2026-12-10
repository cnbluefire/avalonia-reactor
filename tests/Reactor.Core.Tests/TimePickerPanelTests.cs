using System;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>时间步进面板契约：双箭头步进与回绕、分钟对齐、方向键/确认、禁用、语义。</summary>
public sealed class TimePickerPanelTests
{
    static readonly TimeOnly Initial = new(10, 30);

    [Fact]
    public void Chevron_Click_Steps_Hour_And_Minute_With_Wrap()
    {
        TimeOnly? captured = null;
        TimePickerPanelNode panel = null!;
        panel = new TimePickerPanelNode(new FixedTextShaper(), Initial, v =>
        {
            captured = v;
            panel.Value = v;
        });
        Layout(panel, 152, 108);
        var processor = new PointerInputEventProcessor();

        // 小时列上箭头（x≈44, y≈24）：10:30 -> 11:30。
        Click(processor, panel, new Point(44, 24));
        Assert.Equal(new TimeOnly(11, 30), captured);

        // 分钟列下箭头（x≈120, y≈84）：11:30 -> 11:29。
        Click(processor, panel, new Point(120, 84));
        Assert.Equal(new TimeOnly(11, 29), captured);

        // 小时回绕：23 -> 0。
        panel.Value = new TimeOnly(23, 0);
        Click(processor, panel, new Point(44, 24));
        Assert.Equal(new TimeOnly(0, 0), captured);
    }

    [Fact]
    public void Minute_Step_Aligns_And_Wraps_With_Carry()
    {
        TimeOnly? captured = null;
        TimePickerPanelNode panel = null!;
        panel = new TimePickerPanelNode(new FixedTextShaper(), new TimeOnly(10, 58), v =>
        {
            captured = v;
            panel.Value = v;
        }, minuteStep: 15);
        Layout(panel, 152, 108);
        var processor = new PointerInputEventProcessor();

        // 分钟初始 58 未对齐：构造时应向下取整到 45。
        Assert.Equal(new TimeOnly(10, 45), panel.Value);

        // 分钟列上箭头：45+15=60 -> 进位 11:00。
        Click(processor, panel, new Point(120, 24));
        Assert.Equal(new TimeOnly(11, 0), captured);
    }

    [Fact]
    public void Keyboard_Arrows_Step_Focused_Column_And_Space_Confirms()
    {
        TimeOnly? captured = null;
        TimePickerPanelNode panel = null!;
        panel = new TimePickerPanelNode(new FixedTextShaper(), Initial, v =>
        {
            captured = v;
            panel.Value = v;
        });
        Layout(panel, 152, 108);
        var owner = new FocusOwner(panel);
        var columns = panel.Children.Cast<TimePickerPanelNode.TimeColumnNode>().ToArray();
        Assert.Equal(2, columns.Length);

        Assert.True(owner.RequestFocus(columns[0].Focusable));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Up, KeyEventType.KeyDown)));
        Assert.Equal(new TimeOnly(11, 30), captured);

        Assert.True(owner.RequestFocus(columns[1].Focusable));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Down, KeyEventType.KeyDown)));
        Assert.Equal(new TimeOnly(11, 29), captured);

        captured = null;
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(new TimeOnly(11, 29), captured);
    }

    [Fact]
    public void Disabled_Ignores_Arrows_And_Keys()
    {
        var changes = 0;
        var panel = new TimePickerPanelNode(new FixedTextShaper(), Initial, _ => changes++, enabled: false);
        Layout(panel, 152, 108);
        var processor = new PointerInputEventProcessor();

        Click(processor, panel, new Point(44, 24));
        Assert.Equal(0, changes);

        var owner = new FocusOwner(panel);
        var columns = panel.Children.Cast<TimePickerPanelNode.TimeColumnNode>().ToArray();
        Assert.True(owner.RequestFocus(columns[0].Focusable));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Up, KeyEventType.KeyDown)));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Semantics_Per_Column_Range_And_SetProgress()
    {
        TimePickerPanelNode panel = null!;
        panel = new TimePickerPanelNode(new FixedTextShaper(), new TimeOnly(10, 30), v => panel.Value = v,
            minuteStep: 15);
        var columns = panel.Children.Cast<TimePickerPanelNode.TimeColumnNode>().ToArray();

        var hourSemantics = columns[0].Modifiers.Find<Semantics>()!;
        var minuteSemantics = columns[1].Modifiers.Find<Semantics>()!;

        Assert.Equal(new ProgressBarRangeInfo(10, 0, 23), hourSemantics.ProgressBarRangeInfo);
        Assert.Equal(new ProgressBarRangeInfo(30, 0, 59, SmallStep: 15), minuteSemantics.ProgressBarRangeInfo);

        // 分钟 SetProgress 对齐到最近步长：44 -> 45（距 30 最近的 15 倍数上方），与当前值不同故上报。
        Assert.True(minuteSemantics.SetProgress!(44f));
        Assert.Equal(new TimeOnly(10, 45), panel.Value);
        Assert.False(minuteSemantics.SetProgress!(45f));
    }

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position);
        Send(processor, root, PointerEventType.Release, position);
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
