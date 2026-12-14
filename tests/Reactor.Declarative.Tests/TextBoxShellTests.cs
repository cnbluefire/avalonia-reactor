using System;
using System.Linq;
using Reactor.Core;
using Xunit;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative.Tests;

/// <summary>样式壳 TextBox 契约：边框/底色/聚焦下边由函数组件绘制，占位符叠加与最小高归壳层。</summary>
public sealed class TextBoxShellTests
{
    [Fact]
    public void Placeholder_Contributes_Measured_Size_And_MinHeight()
    {
        var engine = Mount(new TextBoxHost("", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(200, 100), new MeasureContext());

        // 占位 "PH" 两字符 × 8 + 两侧内边距 16 = 32；高触发壳层最小高 32（TextControlThemeMinHeight）。
        // 外层依次是宿主包装与 TextBox 包装，组装根在内层：取最内层容器量测尺寸经包装 Box 汇总即根尺寸。
        Assert.Equal(32, root.MeasuredSize.Width);
        Assert.Equal(32, root.MeasuredSize.Height);
    }

    /// <summary>单行占位纵向居中：占位文本行盒中心须与壳内容区中心一致（与输入文本同心），
    /// 而非顶对齐（顶对齐时行盒中心高出内容中心 (21−16)/2 ≈ 2.5px，截图即因此显得偏下/不对齐）。</summary>
    [Fact]
    public void Placeholder_IsVerticallyCenteredInShellContent()
    {
        var engine = Mount(new TextBoxHost("", "密码"));
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(200, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var placeholder = Find<TextNode>(root);
        Assert.Equal("密码", placeholder.Text);

        // 壳高 32、内边距上 5 下 6 → 内容区中心 = root.Y + 5 + (32−11)/2。
        var contentCenterY = root.Position.Y + 5 + (root.Size.Height - 11) / 2;
        var textCenterY = placeholder.Position.Y + placeholder.Size.Height / 2;
        Assert.True(Math.Abs(textCenterY - contentCenterY) <= 1,
            $"占位行盒中心 Y={textCenterY:F1} 应与内容区中心 Y={contentCenterY:F1} 一致（顶对齐时高约 2.5px）");
    }

    [Fact]
    public void Chrome_Draws_Border_And_Focus_Underline()
    {
        var engine = Mount(new TextBoxHost("hi", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Loose(200, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var theme = ThemeAmbient.Peek;
        var before = DrawOps(root);
        // 模板状态底（§7.3）：未聚焦为 ControlFillColorDefault，InputActive 仅聚焦态。
        Assert.Contains(before.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.ControlFillColorDefault);
        Assert.DoesNotContain(before.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.ControlFillColorInputActive);
        Assert.Contains(before.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == theme.ControlStrokeColorDefault);
        Assert.DoesNotContain(before.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == theme.AccentFillColorDefault && op.Width == 2);

        var owner = new FocusOwner(root);
        Assert.True(owner.MoveFocus(FocusDirection.Next));

        var after = DrawOps(root);
        Assert.Contains(after.OfType<FillRoundedRectOp>(), op =>
            op.Fill is SolidColor color && color.Color == theme.ControlFillColorInputActive);
        // 聚焦底边（WinUI BorderElement 口径）：裁底部 2px 条 + 内缩圆角路径描边随弧收尾。
        Assert.Contains(after.OfType<StrokeRoundedRectOp>(), op =>
            op.Stroke is SolidColor color && color.Color == theme.AccentFillColorDefault && op.Width == 2 &&
            op.Radius == new CornerRadius(3, 3, 3, 3));
        Assert.Contains(after.OfType<PushClipOp>(), op => op.Rect.Height == 2);
    }

    /// <summary>壳拉高时输入节点填满内容区高度（命中区完整、空白处点击可聚焦；文本居中由输入节点内部承担）。</summary>
    [Fact]
    public void Input_Fills_Shell_Height_When_Shell_Is_Taller()
    {
        var engine = Mount(new TextBoxHost("hi", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        root.Measure(Constraints.Tight(200, 60), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var input = Find<TextInputNode>(root);
        // 内容区高 60-(5+6)=49，节点填满之（空文本亦然，见 Core 侧空行高兜底）。
        Assert.Equal(49, input.Size.Height, 1);
    }

    /// <summary>PasswordBox 回归（§7.3）：眼钮切换掩码（模板 RevealButton），文本值不变；再点复原。</summary>
    [Fact]
    public void PasswordReveal_Toggles_Mask()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new PasswordHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var field = Find<TextInputNode>(root);
        Assert.True(field.Password);

        // 眼钮在字段右侧 32 宽区（壳右内边距 6）：点其中心。
        var processor = new PointerInputEventProcessor();
        var eyePoint = new Point(root.ArrangedSize.Width - 22, root.ArrangedSize.Height / 2);
        Click(processor, root, eyePoint);
        scheduler.RunFrame();
        Layout(root);
        Assert.False(Find<TextInputNode>(root).Password);
        Assert.Equal("secret", Find<TextInputNode>(root).Value);

        Click(processor, root, eyePoint);
        scheduler.RunFrame();
        Layout(root);
        Assert.True(Find<TextInputNode>(root).Password);
    }

    /// <summary>壳裁剪契约：内容（溢出文本）裁到边框圆角内，不画出框外。</summary>
    [Fact]
    public void Shell_ClipsContentToCornerRadius()
    {
        var engine = Mount(new TextBoxHost("hi", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var ops = DrawOps(root);
        Assert.Contains(ops.OfType<PushClipOp>(), op => op.Radius == CornerRadius.All(UiTheme.ControlCornerRadius));
    }

    /// <summary>整框可点回归：点击边框/内边距区（输入节点之外）应转发落点并聚焦，光标就近钳制，不失焦。</summary>
    [Fact]
    public void Shell_PaddingClick_FocusesInput_AndClampsCaret()
    {
        var engine = Mount(new TextBoxHost("hello", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);
        DrawOps(root); // 绘制回填壳槽宿主（真机交互前必经绘制）
        var processor = new PointerInputEventProcessor();
        var owner = new FocusOwner(root);

        var input = Find<TextInputNode>(root);
        var midY = input.Position.Y + input.Size.Height / 2;

        // 先点框内聚焦并落光标中段。
        Click(processor, root, new Point(input.Position.X + 24, midY));
        Assert.True(Find<TextInputNode>(root).IsFocused);

        // 左内边距区（输入节点左界外 5px）：仍聚焦，光标钳到文首。
        Click(processor, root, new Point(input.Position.X - 5, midY));
        input = Find<TextInputNode>(root);
        Assert.True(input.IsFocused);
        Assert.Equal(0, input.CaretOffset);

        // 右内边距区：仍聚焦，光标钳到文末。
        Click(processor, root, new Point(input.Position.X + input.Size.Width + 3, midY));
        input = Find<TextInputNode>(root);
        Assert.True(input.IsFocused);
        Assert.Equal(5, input.CaretOffset);
    }

    /// <summary>分层契约：壳把同一 ScrollState 注入纯输入（滚动条与输入偏移同源），边框仍由壳槽绘制。</summary>
    [Fact]
    public void TextBox_WiresExternalScrollStateIntoInput()
    {
        var engine = Mount(new TextBoxHost("hi", "PH"));
        using var _ = engine;
        var root = engine.Root!;
        Layout(root);

        var input = Find<TextInputNode>(root);
        Assert.NotNull(input.ExternalScrollState);
    }

    static void SecondaryClick(PointerInputEventProcessor processor, Node root, Point position)
    {
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, position, position, pressed: true, previousPressed: false) },
            PointerButtons.Secondary));
        processor.Process(root, new PointerEvent(
            PointerEventType.Release,
            new[] { new PointerInputChange(1, position, position, pressed: false, previousPressed: true) },
            PointerButtons.Secondary));
    }

    static System.Collections.Generic.List<string> CollectTexts(Node root)
    {
        var texts = new System.Collections.Generic.List<string>();

        void Walk(Node node)
        {
            if (node is TextNode text)
                texts.Add(text.Text);

            foreach (var child in node.Children)
                Walk(child);
        }

        Walk(root);
        return texts;
    }

    /// <summary>右键菜单归壳层：TextBox 展开含剪切/复制/粘贴/全选，PasswordBox 仅粘贴/全选。</summary>
    [Fact]
    public void TextBox_ContextMenu_OpensWithEditItems()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new TextBoxHost("hello", "PH"), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        SecondaryClick(processor, root, new Point(30, 16));
        scheduler.RunFrame();

        var anchor = FindAnchor(root);
        Assert.True(anchor.IsOpen);
        var texts = CollectTexts(anchor.ContentRoot);
        Assert.Contains("剪切", texts);
        Assert.Contains("复制", texts);
        Assert.Contains("粘贴", texts);
        Assert.Contains("全选", texts);
    }

    [Fact]
    public void PasswordBox_ContextMenu_HasOnlyPasteAndSelectAll()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new PasswordHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();
        SecondaryClick(processor, root, new Point(30, 16));
        scheduler.RunFrame();

        var anchor = FindAnchor(root);
        Assert.True(anchor.IsOpen);
        var texts = CollectTexts(anchor.ContentRoot);
        Assert.Contains("粘贴", texts);
        Assert.Contains("全选", texts);
        Assert.DoesNotContain("剪切", texts);
        Assert.DoesNotContain("复制", texts);
    }


    /// <summary>找浮层锚修饰符节点（挂在节点修饰符链上，非节点本身）。</summary>
    static PopupAnchorModifierNode FindAnchor(Node root)
    {
        if (root.Modifiers.Find<PopupAnchorModifierNode>() is { } found)
            return found;

        foreach (var child in root.Children)
        {
            try { return FindAnchor(child); }
            catch (InvalidOperationException) { }
        }

        if (root is ContainerNode container && container.Modifiers.Find<PopupAnchorModifierNode>() is { } hostFound)
            return hostFound;

        throw new InvalidOperationException("未找到 PopupAnchorModifierNode。");
    }

    /// <summary>命中范围回归（对照 WinUI 窗口化 Popup）：右键菜单保留原生弹窗窗（可溢出宿主窗界），
    /// 外距收紧到 WinUI 窗口化内距（10,2,10,18）而非完整模糊外溢（18,10,18,26），量测范围恰为面板+该外距。</summary>
    [Fact]
    public void ContextMenu_HitBoundsEqualPanelPlusWindowedExtent()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new TextBoxHost("hello", "PH"), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);
        DrawOps(root);

        var processor = new PointerInputEventProcessor();
        SecondaryClick(processor, root, new Point(30, 16));
        scheduler.RunFrame();

        var anchor = FindAnchor(root);
        Assert.False(anchor.State.UseOverlayLayer);

        var contentRoot = anchor.ContentRoot;
        contentRoot.Measure(Constraints.Loose(2000, 2000), new MeasureContext());
        var decorated = contentRoot.Children[0];
        var panel = decorated.Children[0];
        var extent = ThemeShadow.WindowedPopupExtent;
        Assert.Equal(panel.MeasuredSize.Width + extent.Horizontal, decorated.MeasuredSize.Width, 1);
        Assert.Equal(panel.MeasuredSize.Height + extent.Vertical, decorated.MeasuredSize.Height, 1);
    }

    /// <summary>回归：密码框输入首字显钮出现不得换掉输入节点（焦点与光标须连续保留）。</summary>
    [Fact]
    public void PasswordBox_FirstChar_KeepsNodeFocusAndCaret()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new EmptyPasswordHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);
        DrawOps(root);
        var owner = new FocusOwner(root);
        var processor = new PointerInputEventProcessor();

        var before = Find<TextInputNode>(root);
        Click(processor, root, new Point(before.Position.X + 20, before.Position.Y + 10));
        scheduler.RunFrame();
        var focused = Find<TextInputNode>(root);
        Assert.True(focused.IsFocused);

        Assert.True(owner.DispatchKeyEvent(
            new KeyEvent(Key.Unknown, KeyEventType.KeyDown, KeyboardModifiers.None, "a")));
        scheduler.RunFrame();
        Layout(root);

        var after = Find<TextInputNode>(root);
        Assert.Same(focused, after);
        Assert.True(after.IsFocused);
        Assert.Equal(1, after.CaretOffset);
        Assert.Equal("a", after.Value);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(400, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static void Click(PointerInputEventProcessor processor, Node root, Point position)
    {
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[] { new PointerInputChange(1, position, position, pressed: true, previousPressed: false) }));
        processor.Process(root, new PointerEvent(
            PointerEventType.Release,
            new[] { new PointerInputChange(1, position, position, pressed: false, previousPressed: true) }));
    }

    static T Find<T>(Node root) where T : Node
    {
        if (root is T typed)
            return typed;

        foreach (var child in root.Children)
        {
            try { return Find<T>(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到 {typeof(T).Name}。");
    }

    static ComponentEngine Mount(TextBoxHost host)
    {
        var engine = new ComponentEngine(host, new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        return engine;
    }

    static System.Collections.Generic.List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return list.Ops.ToList();
    }

    private sealed record TextBoxHost(string initial, string placeholder) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, _) = ctx.UseState(initial);
            return new TextBox(value, _ => { }, Placeholder: placeholder);
        }
    }

    private sealed record PasswordHost() : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, _) = ctx.UseState("secret");
            return new PasswordBox(value, _ => { });
        }
    }

    private sealed record EmptyPasswordHost() : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState("");
            return new PasswordBox(value, setValue, Placeholder: "密码");
        }
    }
}
