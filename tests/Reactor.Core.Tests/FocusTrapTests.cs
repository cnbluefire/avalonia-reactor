using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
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

    [Fact]
    public void Enter_Triggers_Default_Button_Over_Focused_Button()
    {
        var (root, popup, buttonA, buttonB, _) = Build(trapping: true, open: true);
        var owner = new FocusOwner(root);
        var clicksA = 0;
        var clicksB = 0;
        var compA = ComponentOf(buttonA);
        compA.Props = compA.Props with { OnClick = () => clicksA++ };
        var compB = ComponentOf(buttonB);
        compB.Props = compB.Props with { OnClick = () => clicksB++, IsDefault = true };
        popup.DefaultButton = DefaultOf(buttonB);

        Assert.True(owner.RequestFocus(FocusOf(buttonA)));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));

        Assert.Equal(0, clicksA);
        Assert.Equal(1, clicksB);
    }

    [Fact]
    public void Enter_Falls_Back_To_Focused_Button_When_Default_Disabled()
    {
        var (root, popup, buttonA, buttonB, _) = Build(trapping: true, open: true);
        var owner = new FocusOwner(root);
        var clicksA = 0;
        var clicksB = 0;
        var compA = ComponentOf(buttonA);
        compA.Props = compA.Props with { OnClick = () => clicksA++ };
        var compB = ComponentOf(buttonB);
        compB.Props = compB.Props with { OnClick = () => clicksB++, IsDefault = true, Enabled = false };
        popup.DefaultButton = DefaultOf(buttonB);

        Assert.True(owner.RequestFocus(FocusOf(buttonA)));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));

        Assert.Equal(1, clicksA);
        Assert.Equal(0, clicksB);
    }

    [Fact]
    public void Escape_Dismisses_Instead_Of_Default_Button()
    {
        var (root, popup, buttonA, buttonB, _) = Build(trapping: true, open: true);
        var owner = new FocusOwner(root);
        var clicksB = 0;
        var dismissed = false;
        var compB = ComponentOf(buttonB);
        compB.Props = compB.Props with { OnClick = () => clicksB++, IsDefault = true };
        popup.DefaultButton = DefaultOf(buttonB);
        popup.OnDismissRequest = () => dismissed = true;

        Assert.True(owner.RequestFocus(FocusOf(buttonA)));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));

        Assert.True(dismissed);
        Assert.Equal(0, clicksB);
    }

    [Fact]
    public void Open_Focuses_Default_Button_First()
    {
        var (root, popup, buttonA, buttonB, buttonC) = Build(trapping: true, open: false);
        var owner = new FocusOwner(root);
        var compB = ComponentOf(buttonB);
        compB.Props = compB.Props with { IsDefault = true };
        popup.DefaultButton = DefaultOf(buttonB);

        // 先把焦点放到浮层外（没有先前焦点时新目标无 Owner 可借，请求必然失败）。
        Assert.True(owner.RequestFocus(FocusOf(buttonC)));

        popup.Add(MakeContent(buttonA, buttonB));
        Arrange(root);

        Assert.True(FocusOf(buttonB).IsFocused);
        Assert.False(FocusOf(buttonA).IsFocused);
    }

    (ContainerNode Root, PopupNode Popup, ContainerNode A, ContainerNode B, ContainerNode C) Build(bool trapping, bool open)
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

    static ContainerNode MakeContent(ContainerNode a, ContainerNode b)
    {
        var content = new ContainerNode(new ColumnLayout());
        content.Add(a, b);
        return content;
    }

    private readonly List<ComponentEngine> _engines = new();

    ContainerNode MakeButton()
    {
        var engine = new ComponentEngine(
            new ButtonHost(), new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        _engines.Add(engine);
        var button = FindButton(engine.Root!);
        button.Parent?.Children.Remove(button);
        return button;
    }

    static ContainerNode FindButton(Node root)
    {
        if (root.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ButtonComponent)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindButton(child); }
            catch (System.InvalidOperationException) { }
        }

        throw new System.InvalidOperationException("按钮组装根未找到。");
    }

    private sealed class ButtonHost : Component
    {
        public override Element Render() =>
            Button(ButtonVariant.Filled, null, true, false,
                new ContainerElement { Modifier = new SizeElement(60, 20) });
    }

    static ButtonComponent ComponentOf(Node node) =>
        (ButtonComponent)node.Modifiers.Find<KeyActivateModifierNode>()!.Holder!;

    static PopupDefaultButton DefaultOf(Node node)
    {
        var component = ComponentOf(node);
        return new PopupDefaultButton(component.FocusableNode, component.Activate, component.Props.Enabled);
    }

    static Focusable FocusOf(Node node) => node.Modifiers.Find<Focusable>()!;

    static void Arrange(Node root)
    {
        root.Measure(Constraints.Tight(400, 300), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }
}
