using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>带边框样式的文本字段（函数组件）：槽位持有交互源，组装容器画边框/底色，
/// 子层为纯输入 <see cref="EditableText"/> 与空值占位符文本。对应 WinUI <c>TextBox</c> 模板形。
/// 与 PasswordBox 平级：共用壳组装见 <see cref="BuildTextControlShell"/>，密码形态归 PasswordBox 文件。</summary>
public static partial class Controls
{
    // WinUI TextControlThemePadding / TextControlThemeMinHeight（原 TextFieldNode 内置几何，拆分后归壳层）。
    private static readonly Thickness TextFieldPadding = new(10, 5, 6, 6);
    private const double TextFieldMinHeight = 32;

    [Composable]
    public static Element TextBox_Render(
        RenderContext ctx, string value, Action<string> onValueChange,
        string? placeholder = null, TextStyle style = default,
        bool enabled = true, bool singleLine = true,
        Action? onDone = null, bool squareBottomCorners = false)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new TextBoxSlot(interaction));
        // 滚动状态归壳持有：纯输入 EditableText 只消费偏移，壳据此挂滚动条
        // （单行永不显示、多行按需竖条；无壳直用 EditableText 时节点内部自持）。
        var scrollState = ctx.UseMemo(() => new ScrollState());

        return BuildTextControlShell(
            slot, scrollState, value, onValueChange, placeholder, style,
            enabled, singleLine, masked: false, onDone, squareBottomCorners,
            trailing: null, BuildEditMenuItems(slot, passwordOnly: false, enabled));
    }

    /// <summary>文本控件共用壳组装（TextBox/PasswordBox 共用）：边框槽 + 圆角裁剪 + 内边距、
    /// 纯输入 <see cref="EditableText"/>、占位符、多行滚动条与右键菜单挂载。
    /// 形态差异（掩码、尾随钮、菜单项集）由调用方传入，本件不感知明文/密码概念。
    /// <paramref name="trailing"/> 非空时输入行包 Row（尾随元素恒在：密码框空值传零宽占位保结构恒定）。</summary>
    internal static Element BuildTextControlShell(
        TextBoxSlot slot, ScrollState scrollState,
        string value, Action<string> onValueChange, string? placeholder,
        TextStyle style, bool enabled, bool singleLine, bool masked,
        Action? onDone, bool squareBottomCorners,
        Element? trailing, IReadOnlyList<Element> menuItems)
    {
        slot.Enabled = enabled;
        if (slot.SquareBottomCorners != squareBottomCorners)
        {
            slot.SquareBottomCorners = squareBottomCorners;
            // 角半径变了必须失效绘制（仅改字段不重绘会留住上次的直角/圆角填充缓存）。
            slot.Host?.InvalidateDraw();
        }

        var theme = ThemeAmbient.Current;
        var effectiveStyle = style.MergeOver(LocalTextStyle.Current);

        var input = new EditableText
        {
            Value = value,
            OnValueChange = onValueChange,
            Style = effectiveStyle,
            Enabled = enabled,
            SingleLine = singleLine,
            Password = masked,
            OnDone = onDone,
            InteractionSource = slot.Interaction.Source,
            ScrollState = scrollState,
        };

        Element content = input;
        if (trailing is not null)
        {
            // 输入槽占满剩余宽（Weight 1）：显示钮恒贴最右侧（WinUI RevealButton 右内边距布局），不跟文本走位。
            var inputSlot = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { input }}.Weight(1);
            content = new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { inputSlot, trailing }};
        }

        var childList = new List<Element> { content };
        if (value.Length == 0 && placeholder is not null)
        {
            childList.Add(new Text { Value = placeholder, Style = effectiveStyle.WithColor(theme.TextFillColorSecondary) });
        }

        // 滚动条（WinUI TextBox 口径）：单行模式永不显示（横向溢出仅内部滚动跟随光标）；
        // 多行模式按需显示右侧竖滚动条（Auto 空时折叠、覆盖式压边不占位）。
        if (!singleLine)
        {
            var scrollbar = new Controls.Scrollbar(
                scrollState, ScrollOrientation.Vertical, 12, null, null, ScrollbarVisibility.Auto);
            childList.Add(scrollbar.AlignRight());
        }

        // 内容裁剪到边框圆角内（溢出文本/滚动条不画出框外，与边框绘制同半径口径）。
        var shellCorner = squareBottomCorners
            ? new CornerRadius(UiTheme.ControlCornerRadius, UiTheme.ControlCornerRadius, 0, 0)
            : CornerRadius.All(UiTheme.ControlCornerRadius);
        Element shell = new Box {
            // Stretch 排列：输入子层填满内容区（bounds 为整框、空白处点击亦聚焦），量测仍取自然尺寸；
            // 文本纵向居中由 TextInputNode 内部承担（拉高时居中、空文本亦占一行命中区）。
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new PointerHandlerElement((pointerEvent, pass, size) =>
                {
                    // 边框/内边距区点击转发（整框可点，对照 WinUI 模板整控件命中）：落在内容区内由
                    // 输入节点自己处理（不在此重复落点，避免点击链双计）；区外转发落点并就近钳制。
                    // 主键判定用按下标记（右键按下时 Pressed 为假、只带 Secondary 位）。
                    if (pass != PointerEventPass.Main ||
                        pointerEvent.Type != PointerEventType.Press ||
                        pointerEvent.Changes.Count == 0 ||
                        !pointerEvent.Changes[0].Pressed)
                    {
                        return;
                    }

                    var change = pointerEvent.Changes[0];
                    var innerX = change.Position.X - TextFieldPadding.Left;
                    var innerY = change.Position.Y - TextFieldPadding.Top;
                    var contentWidth = Math.Max(0, size.Width - TextFieldPadding.Left - TextFieldPadding.Right);
                    var contentHeight = Math.Max(0, size.Height - TextFieldPadding.Top - TextFieldPadding.Bottom);
                    if (innerX >= 0 && innerY >= 0 && innerX < contentWidth && innerY < contentHeight)
                        return;

                    var input = FindInputNode(slot.Host);
                    if (input is null || !input.Enabled)
                        return;

                    input.OnPointerPress(new Point(
                        Math.Clamp(innerX, 0, contentWidth),
                        Math.Clamp(innerY, 0, contentHeight)));
                    change.Consume();
                }))
                .Then(new ClipElement(radius: shellCorner))
                .Then(new MinSizeElement(null, TextFieldMinHeight))
                .Then(new PaddingElement(TextFieldPadding)),
            Children = childList.ToArray()};

        // 右键菜单归壳层（菜单项集由调用方按形态构建）。壳自对齐 Stretch：
        // 菜单包装层为自然尺寸时无行为变化，包装层被撑满时壳随之填满（整框可点）。
        return new Controls.ContextMenu(
            shell.Align(HorizontalAlignment.Stretch, VerticalAlignment.Stretch),
            menuItems, FlyoutPlacementMode.Top, enabled);
    }

    /// <summary>编辑右键菜单项构建：动作经壳宿主子树找到纯输入节点执行（菜单点击时节点必已绘制挂载）。
    /// passwordOnly 时仅粘贴/全选（PasswordBox 口径，剪切/复制在结构上不存在）；否则剪切/复制/粘贴/全选。</summary>
    internal static Element[] BuildEditMenuItems(TextBoxSlot slot, bool passwordOnly, bool enabled)
    {
        Element Item(string text, string? shortcut, Action action) =>
            new Controls.DropdownMenuItem(action, enabled,
                Children: new Element[] { new Text { Value = text } }, ShortcutText: shortcut);

        if (passwordOnly)
        {
            return new Element[]
            {
                Item("粘贴", "Ctrl+V", () => { _ = FindInputNode(slot.Host)?.PasteAsync(); }),
                Item("全选", "Ctrl+A", () => FindInputNode(slot.Host)?.SelectAll()),
            };
        }

        return new Element[]
        {
            Item("剪切", "Ctrl+X", () => FindInputNode(slot.Host)?.CutSelection()),
            Item("复制", "Ctrl+C", () => FindInputNode(slot.Host)?.CopySelection()),
            Item("粘贴", "Ctrl+V", () => { _ = FindInputNode(slot.Host)?.PasteAsync(); }),
            Item("全选", "Ctrl+A", () => FindInputNode(slot.Host)?.SelectAll()),
        };
    }

    /// <summary>在壳子树中找纯输入节点（深搜；显钮行等包装层不影响）。</summary>
    static TextInputNode? FindInputNode(Node? root)
    {
        if (root is null)
            return null;

        if (root is TextInputNode input)
            return input;

        foreach (var child in root.Children)
        {
            if (FindInputNode(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>样式壳槽位：交互源跨渲染稳定，边框绘制读其快照（聚焦/悬停/禁用）。</summary>
    internal sealed class TextBoxSlot
    {
        internal TextBoxSlot(InteractionState interaction) => Interaction = interaction;

        internal InteractionState Interaction { get; }

        internal bool Enabled { get; set; } = true;

        /// <summary>底角直角（AutoSuggestBox 展开与建议面板拼成整块时，由组装层置位）。</summary>
        internal bool SquareBottomCorners { get; set; }

        /// <summary>绘制宿主节点（状态变化时失效绘制用，绘制期回填）。</summary>
        internal Node? Host { get; set; }

        internal void Draw(DrawScope scope)
        {
            Host = scope.Node;
            // 边框/底色/聚焦下边：自原 TextFieldNode chrome 绘制逐条移植（WinUI TextBox 模板令牌）。
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = SquareBottomCorners
                ? new CornerRadius(UiTheme.ControlCornerRadius, UiTheme.ControlCornerRadius, 0, 0)
                : CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);
            // TextControl 状态底（perf2026）：常态 Default / 悬停 Secondary / 聚焦 InputActive / 禁用 Disabled。
            var fill = !Enabled ? theme.ControlFillColorDisabled
                : state.Focused ? theme.ControlFillColorInputActive
                : state.Hovered ? theme.ControlFillColorSecondary
                : theme.ControlFillColorDefault;
            scope.Fill(bounds, radius, fill);
            scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);
            if (state.Focused && Enabled)
            {
                // 聚焦底边加粗为 Accent（对照 WinUI BorderElement：同一圆角边框、聚焦只加厚底边 2px，
                // 底边随圆角弧收尾）：裁底部 2px 条 + 内缩圆角路径描边随弧收尾，弧段自然跟随底角；
                // 方角拼接态底半径为 0，条带内底边贯通贴边。
                var accentRadius = new CornerRadius(
                    Math.Max(0, radius.TopLeft - 1),
                    Math.Max(0, radius.TopRight - 1),
                    Math.Max(0, radius.BottomRight - 1),
                    Math.Max(0, radius.BottomLeft - 1));
                scope.PushClip(
                    new Rect(bounds.X, bounds.Bottom - 2, bounds.Width, 2),
                    CornerRadius.Zero);
                try
                {
                    scope.Stroke(bounds.Inflate(Thickness.All(-1)), accentRadius, theme.AccentFillColorDefault, 2);
                }
                finally
                {
                    scope.Pop();
                }
            }
        }
    }
}
