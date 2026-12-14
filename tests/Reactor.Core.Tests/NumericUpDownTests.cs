using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>数值步进框契约：箭头步进与到界、键入解析提交、非法回退、键盘步进、禁用、语义。</summary>
public sealed class NumericUpDownTests
{
    [Fact]
    public void Chevron_Click_Steps_And_Clamps_At_Bounds()
    {
        var changes = 0;
        float? captured = null;
        NumericUpDownNode node = null!;
        node = new NumericUpDownNode(new FixedTextShaper(), 5f, v =>
        {
            changes++;
            captured = v;
            node.Value = v;
        }, min: 0f, max: 6f, step: 2f);
        Layout(node, 160, 32);
        var processor = new PointerInputEventProcessor();
        // Compact 竖排钮仅悬停/聚焦浮现：先聚焦字段使钮浮现（WinUI SpinButtonsPopup 口径）。
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Field.Modifiers.Find<Focusable>()!));

        // 上箭头（Compact 竖排上钮，中心 (144,8)）：5+2 钳到 6。
        Send(processor, node, PointerEventType.Move, new Point(144, 8));
        Click(processor, node, new Point(144, 8));
        Assert.Equal(6f, captured);
        Assert.Equal(6f, node.Value);

        // 再点上箭头：已到上限，不上报。
        Click(processor, node, new Point(144, 8));
        Assert.Equal(1, changes);

        // 下箭头（竖排下钮，中心 (144,24)）：6-2=4。
        Send(processor, node, PointerEventType.Move, new Point(144, 24));
        Click(processor, node, new Point(144, 24));
        Assert.Equal(4f, captured);
        Assert.Equal(2, changes);
    }

    /// <summary>字段区填满至步进钮区左界（点文本之外的空白区亦聚焦字段；此前字段只按文本宽排列，
    /// 空白区命中外壳、焦点落不到字段）。</summary>
    [Fact]
    public void Field_Fills_Area_Beside_SpinButtons_For_Blank_Click_Focus()
    {
        var node = new NumericUpDownNode(new FixedTextShaper(), 5f, _ => { });
        Layout(node, 200, 32);

        var field = node.Field;
        // Compact 竖排钮区 32：字段自左缘起宽 200-32=168（左内边距由字段 textInsets 提供，不叠外壳间距）。
        Assert.Equal(168, field.Size.Width, 1);
        Assert.Equal(0, field.Position.X, 1);

        var owner = new FocusOwner(node);
        var processor = new PointerInputEventProcessor();
        Click(processor, node, new Point(100, 16));
        Assert.True(field.Modifiers.Find<Focusable>()!.IsFocused);
    }

    [Fact]
    public void Typing_Parses_On_Enter_And_Invalid_Falls_Back()
    {
        float? captured = null;
        NumericUpDownNode node = null!;
        node = new NumericUpDownNode(new FixedTextShaper(), 5f, v =>
        {
            captured = v;
            node.Value = v;
        }, min: 0f, max: 100f);
        Layout(node, 160, 32);
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Field.Modifiers.Find<Focusable>()!));

        // 置空后输入 42 并 Enter 提交（字段初始光标在 0，直接写 Value 置空更确定）。
        node.Field.Value = "";
        TypeText(owner, "42");
        Assert.Null(captured);
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(42f, captured);
        Assert.Equal(42f, node.Value);

        // 非法文本 Enter：回退显示当前值，不上报。
        captured = null;
        node.Field.Value = "";
        TypeText(owner, "abc");
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Null(captured);
        Assert.Equal("42", node.Field.Value);
    }

    [Fact]
    public void Keyboard_Arrows_Page_And_Ends_Step()
    {
        NumericUpDownNode node = null!;
        node = new NumericUpDownNode(new FixedTextShaper(), 50f, v => node.Value = v,
            min: 0f, max: 100f, step: 1f);
        Layout(node, 160, 32);
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Field.Modifiers.Find<Focusable>()!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Up, KeyEventType.KeyDown)));
        Assert.Equal(51f, node.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(41f, node.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.Equal(100f, node.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Home, KeyEventType.KeyDown)));
        Assert.Equal(0f, node.Value);
    }

    [Fact]
    public void Disabled_Ignores_Step_And_Edit()
    {
        var changes = 0;
        var node = new NumericUpDownNode(new FixedTextShaper(), 5f, _ => changes++,
            min: 0f, max: 10f, enabled: false);
        Layout(node, 160, 32);
        var processor = new PointerInputEventProcessor();

        Click(processor, node, new Point(150, 8));
        Assert.Equal(0, changes);

        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Field.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Up, KeyEventType.KeyDown)));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "9")));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Semantics_RangeInfo_And_SetProgress()
    {
        NumericUpDownNode node = null!;
        node = new NumericUpDownNode(new FixedTextShaper(), 30f, v => node.Value = v,
            min: 0f, max: 100f);
        var semantics = node.Modifiers.Find<Semantics>()!;

        Assert.Equal(SemanticsRole.Slider, semantics.Role);
        Assert.Equal(new ProgressBarRangeInfo(30f, 0f, 100f, SmallStep: 1f), semantics.ProgressBarRangeInfo);
        Assert.Equal("30", semantics.EditableText);

        Assert.True(semantics.SetProgress!(45f));
        Assert.Equal(45f, node.Value);
        Assert.Equal("45", semantics.EditableText);

        // 越界钳制上报上限。
        Assert.True(semantics.SetProgress!(999f));
        Assert.Equal(100f, node.Value);
    }

    static void TypeText(FocusOwner owner, string text)
    {
        foreach (var ch in text)
            Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: ch.ToString())));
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

    /// <summary>回归（§7.2 #5）：新建节点默认态不得画悬停底（_hoverButton 默认 0 会让上钮常亮）。</summary>
    [Fact]
    public void Fresh_Node_Draws_No_Hover_Fill()
    {
        var node = new NumericUpDownNode(new FixedTextShaper(), 5f, _ => { });
        Layout(node, 160, 32);

        var list = new DrawList();
        node.DrawSelf(list, new DrawContext());

        // 钮悬停底按钮矩形宽 ≤32 识别（暗色下整框常态底与 SubtleFillColorSecondary 同值，颜色单独不可判）。
        var hoverFill = ThemeAmbient.Current.SubtleFillColorSecondary;
        Assert.DoesNotContain(list.Ops.OfType<FillRoundedRectOp>(),
            op => op.Fill is SolidColor solid && solid.Color == hoverFill && op.Rect.Width <= 32);
    }

    /// <summary>模板回归（§7.3）：默认态底为 TextControl 常态 ControlFillColorDefault（旧实现常态即 InputActive）；指针进入后切悬停底 Secondary。</summary>
    [Fact]
    public void Fresh_Node_Draws_DefaultFill_And_Hovers()
    {
        var node = new NumericUpDownNode(new FixedTextShaper(), 5f, _ => { });
        Layout(node, 160, 32);

        var theme = ThemeAmbient.Current;
        var list = new DrawList();
        node.DrawSelf(list, new DrawContext());
        Assert.Contains(list.Ops.OfType<FillRoundedRectOp>(),
            op => op.Fill is SolidColor s && s.Color == theme.ControlFillColorDefault && op.Rect.Width > 32);
        Assert.DoesNotContain(list.Ops.OfType<FillRoundedRectOp>(),
            op => op.Fill is SolidColor s && s.Color == theme.ControlFillColorInputActive);

        // 指针移入框内（字段区）→ 整框切悬停底；Exit 后复位（暗色下两令牌同值，靠矩形+令牌值双判）。
        var processor = new PointerInputEventProcessor();
        Send(processor, node, PointerEventType.Move, new Point(40, 16));
        var hovered = new DrawList();
        node.DrawSelf(hovered, new DrawContext());
        Assert.Contains(hovered.Ops.OfType<FillRoundedRectOp>(),
            op => op.Fill is SolidColor s && s.Color == theme.ControlFillColorSecondary && op.Rect.Width > 32);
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
