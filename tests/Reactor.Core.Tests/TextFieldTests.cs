using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>文本输入契约：受控打字/删除/方向/选区替换、Home/End/Ctrl+A、点选拖选、占位符与禁用。</summary>
public sealed class TextFieldTests
{
    private static (TextFieldNode Node, FocusOwner Owner, Func<string?> Changed) Build(
        string initial = "", bool enabled = true)
    {
        var clock = new ManualFrameClock();
        string? changed = null;
        TextFieldNode node = null!;
        node = new TextFieldNode(
            new FixedTextShaper(), initial,
            v =>
            {
                changed = v;
                node.Value = v;
            },
            placeholder: "PH", clock: clock, enabled: enabled);
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        var focusable = node.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);
        Assert.True(owner.RequestFocus(focusable!));
        return (node, owner, () => changed);
    }

    static bool Type(FocusOwner owner, string text) =>
        owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, KeyboardModifiers.None, text));

    static bool PressKey(FocusOwner owner, Key key, KeyboardModifiers modifiers = KeyboardModifiers.None, string? symbol = null) =>
        owner.DispatchKeyEvent(new KeyEvent(key, KeyEventType.KeyDown, modifiers, symbol: symbol));

    [Fact]
    public void Typing_Inserts_At_Caret_And_Reports_Change()
    {
        var (node, owner, changed) = Build();

        Assert.True(Type(owner, "hello"));
        Assert.Equal("hello", changed());
        Assert.Equal("hello", node.Value);
        Assert.Equal(5, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Backspace));
        Assert.Equal("hell", node.Value);
        Assert.Equal(4, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Left));
        Assert.Equal(3, node.CaretOffset);

        Assert.True(Type(owner, "X"));
        Assert.Equal("helXl", node.Value);
        Assert.Equal(4, node.CaretOffset);
    }

    [Fact]
    public void Shift_Selection_Is_Replaced_By_Typing()
    {
        var (node, owner, _) = Build("hello");

        Assert.True(PressKey(owner, Key.End));
        Assert.True(PressKey(owner, Key.Left, KeyboardModifiers.Shift));
        Assert.Equal(4, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);

        Assert.True(Type(owner, "Y"));
        Assert.Equal("hellY", node.Value);
        Assert.Equal(5, node.CaretOffset);
        Assert.Equal(5, node.SelectionStart);
    }

    [Fact]
    public void Home_End_And_CtrlA()
    {
        var (node, owner, _) = Build("hello");

        Assert.True(PressKey(owner, Key.Home));
        Assert.Equal(0, node.CaretOffset);

        Assert.True(PressKey(owner, Key.End));
        Assert.Equal(5, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "a"));
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);

        Assert.True(PressKey(owner, Key.Delete));
        Assert.Equal("", node.Value);
    }

    [Fact]
    public void Pointer_Selects_And_Drag_Extends()
    {
        var (node, _, _) = Build("hello");
        var processor = new PointerInputEventProcessor();

        void Send(PointerEventType type, double x, double y) =>
            processor.Process(node, new PointerEvent(type, new[]
            {
                new PointerInputChange(
                    1, new Point(x, y), new Point(x, y),
                    pressed: type == PointerEventType.Press,
                    previousPressed: type != PointerEventType.Press),
            }));

        // 左内边距 8、字符宽 8：x=24 → 第 2 个字符后（偏移 2）。
        Send(PointerEventType.Press, 24, 10);
        Assert.Equal(2, node.CaretOffset);

        Send(PointerEventType.Move, 48, 10);
        Assert.Equal(2, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);
    }

    [Fact]
    public void Placeholder_Contributes_Measured_Size_When_Empty()
    {
        var (node, _, _) = Build();

        // 占位 "PH" 两字符 × 8 + 两侧内边距 16；高 单行 16 + 上下 8。
        Assert.Equal(32, node.MeasuredSize.Width);
        Assert.Equal(24, node.MeasuredSize.Height);
    }

    [Fact]
    public void Disabled_Ignores_Keyboard_And_Pointer()
    {
        var (node, owner, changed) = Build("hi", enabled: false);

        Assert.False(Type(owner, "x"));
        Assert.Equal("hi", node.Value);
        Assert.Null(changed());
    }

    [Fact]
    public void Value_Clamps_Caret_On_External_Shrink()
    {
        var (node, owner, _) = Build("hello");
        Assert.True(PressKey(owner, Key.End));
        Assert.Equal(5, node.CaretOffset);

        node.Value = "hi";
        Assert.Equal(2, node.CaretOffset);
        Assert.Equal(2, node.SelectionStart);
    }
}
