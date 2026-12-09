using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>对话框焦点陷阱：Tab 在浮层内循环、打开聚焦首项、关闭恢复原焦点。</summary>
public sealed class FocusTrapTests
{
    [Fact]
    public void Tab_Cycles_Inside_Popup_And_ShiftTab_Wraps_Backwards()
    {
        var (root, _, buttonA, buttonB, _) = Build(trapping: true, open: true);
        var owner = new FocusOwner(root);
        var focusA = FocusOf(buttonA);
        var focusB = FocusOf(buttonB);

        Assert.True(owner.RequestFocus(focusB));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyDown)));
        Assert.True(focusA.IsFocused);
        Assert.False(focusB.IsFocused);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyDown)));
        Assert.True(focusB.IsFocused);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(
            Key.Tab, KeyEventType.KeyDown, KeyboardModifiers.Shift)));
        Assert.True(focusA.IsFocused);
    }

    [Fact]
    public void Open_Focuses_First_Inside_And_Close_Restores_Previous_Focus()
    {
        var (root, popup, buttonA, buttonB, buttonC) = Build(trapping: true, open: false);
        var owner = new FocusOwner(root);
        var focusA = FocusOf(buttonA);
        var focusC = FocusOf(buttonC);

        Assert.True(owner.RequestFocus(focusC));

        var content = MakeContent(buttonA, buttonB);
        popup.Add(content);
        Arrange(root);
        Assert.True(focusA.IsFocused);
        Assert.False(focusC.IsFocused);

        popup.Children.Remove(content);
        Arrange(root);
        Assert.True(focusC.IsFocused);
        Assert.False(focusA.IsFocused);
    }

    [Fact]
    public void Without_Trapping_Tab_Escapes_To_Outside_Focusable()
    {
        var buttonA = MakeButton();
        var buttonB = MakeButton();
        var buttonC = MakeButton();
        var popup = new PopupNode { FocusTrapping = false };
        popup.Add(MakeContent(buttonA, buttonB));

        var root = new ContainerNode(new BoxLayout());
        root.Add(popup, buttonC);
        Arrange(root);

        var owner = new FocusOwner(root);
        var focusB = FocusOf(buttonB);
        var focusC = FocusOf(buttonC);

        Assert.True(owner.RequestFocus(focusB));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Tab, KeyEventType.KeyDown)));

        // 文档序 A,B,C：无陷阱时 Tab 从浮层内 B 移到其后的外部 C。
        Assert.True(focusC.IsFocused);
    }

    static (ContainerNode Root, PopupNode Popup, ButtonNode A, ButtonNode B, ButtonNode C) Build(bool trapping, bool open)
    {
        var buttonA = MakeButton();
        var buttonB = MakeButton();
        var buttonC = MakeButton();
        var popup = new PopupNode { FocusTrapping = trapping };
        if (open)
            popup.Add(MakeContent(buttonA, buttonB));

        var root = new ContainerNode(new BoxLayout());
        root.Add(buttonC, popup);
        Arrange(root);
        return (root, popup, buttonA, buttonB, buttonC);
    }

    static ContainerNode MakeContent(ButtonNode a, ButtonNode b)
    {
        var content = new ContainerNode(new ColumnLayout());
        content.Add(a, b);
        return content;
    }

    static ButtonNode MakeButton()
    {
        var button = new ButtonNode();
        button.Add(new ContainerNode(new FixedSize(60, 20)));
        return button;
    }

    static Focusable FocusOf(Node node) => node.Modifiers.Find<Focusable>()!;

    static void Arrange(Node root)
    {
        root.Measure(Constraints.Tight(400, 300), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }
}
