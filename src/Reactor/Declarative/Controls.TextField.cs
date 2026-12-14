using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>带边框样式的文本字段（函数组件）：槽位持有交互源，组装容器画边框/底色，
/// 子层为纯输入 <see cref="TextInput"/> 与空值占位符文本。对应 WinUI <c>TextBox</c> 模板形。</summary>
public static partial class Controls
{
    // WinUI TextControlThemePadding / TextControlThemeMinHeight（原 TextFieldNode 内置几何，拆分后归壳层）。
    private static readonly Thickness TextFieldPadding = new(10, 5, 6, 6);
    private const double TextFieldMinHeight = 32;

    [Composable]
    public static Element TextField_Render(
        RenderContext ctx, string value, Action<string> onValueChange,
        string? placeholder = null, TextStyle style = default,
        bool enabled = true, bool singleLine = true, bool password = false,
        Action? onDone = null, bool squareBottomCorners = false)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new TextFieldSlot(interaction));
        slot.Enabled = enabled;
        slot.SquareBottomCorners = squareBottomCorners;

        var theme = ThemeAmbient.Current;
        var effectiveStyle = style.MergeOver(LocalTextStyle.Current);

        // PasswordBox 显示切换（模板 RevealButton）：有文本时帧内眼钮切换掩码，清空即复位。
        var revealInteraction = ctx.UseInteraction();
        var (revealed, setRevealed) = ctx.UseState(false);
        ctx.UseEffect(() =>
        {
            if (value.Length == 0 && revealed)
                setRevealed(false);
        }, value.Length == 0);
        var showReveal = password && value.Length > 0;
        var masked = password && !revealed;

        var input = new TextInput
        {
            Value = value,
            OnValueChange = onValueChange,
            Style = effectiveStyle,
            Enabled = enabled,
            SingleLine = singleLine,
            Password = masked,
            OnDone = onDone,
            InteractionSource = interaction.Source,
        };

        Element content = input;
        if (showReveal)
        {
            // 帧内切换钮：32 宽、无边框（模板 Margin 0,4,4,4 的眼钮改由行拉伸给出高度，字形 U+F78D 16px）。
            var revealSemantics = new SemanticsConfiguration();
            revealSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
            var revealButton = new Box {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Modifier = Modifier.Empty
                    .CustomDraw(revealInteraction.Source, scope =>
                    {
                        var b = scope.SpaceBounds;
                        var st = revealInteraction.Source.CaptureState(ThemeAmbient.Current, enabled);
                        if (enabled && (st.Hovered || st.Pressed))
                        {
                            scope.Fill(
                                new Rect(b.X + 2, b.Y + 4, Math.Max(0, b.Width - 6), Math.Max(0, b.Height - 8)),
                                CornerRadius.All(UiTheme.ControlCornerRadius),
                                st.Pressed ? ThemeAmbient.Current.SubtleFillColorTertiary : ThemeAmbient.Current.SubtleFillColorSecondary);
                        }

                        scope.FillGlyph(
                            IconGlyphs.Eye16,
                            new Point(b.X + b.Width / 2, b.Y + b.Height / 2),
                            !enabled ? ThemeAmbient.Current.TextFillColorDisabled
                                : revealed ? ThemeAmbient.Current.AccentFillColorDefault
                                : ThemeAmbient.Current.TextFillColorSecondary,
                            1);
                    })
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            setRevealed(!revealed);
                    }) { Enabled = enabled, InteractionSource = revealInteraction.Source })
                    .Then(new SemanticsElement(revealSemantics))
                    .Then(new SizeElement(32, null))};
            var inputSlot = new Box {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { input }};
            content = new Row {
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Children = new Element[] { inputSlot, revealButton }};
        }

        Element[] children = value.Length == 0 && placeholder is not null
            ? new Element[]
            {
                content,
                new Text { Value = placeholder, Style = effectiveStyle.WithColor(theme.TextFillColorSecondary) },
            }
            : new Element[] { content };

        return new Box {
            // Stretch 排列：输入子层填满内容区（bounds 为整框、空白处点击亦聚焦），量测仍取自然尺寸。
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new MinSizeElement(null, TextFieldMinHeight))
                .Then(new PaddingElement(TextFieldPadding)),
            Children = children};
    }

    /// <summary>样式壳槽位：交互源跨渲染稳定，边框绘制读其快照（聚焦/悬停/禁用）。</summary>
    internal sealed class TextFieldSlot
    {
        internal TextFieldSlot(InteractionState interaction) => Interaction = interaction;

        internal InteractionState Interaction { get; }

        internal bool Enabled { get; set; } = true;

        /// <summary>底角直角（AutoSuggestBox 展开与建议面板拼成整块时，由组装层置位）。</summary>
        internal bool SquareBottomCorners { get; set; }

        internal void Draw(DrawScope scope)
        {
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
                // 聚焦下边框加粗为 Accent（TextControlBorderThemeThicknessFocused 底边 2px 的近似）。
                scope.Fill(
                    new Rect(bounds.X + 1, bounds.Bottom - 3, Math.Max(0, bounds.Width - 2), 2),
                    CornerRadius.Zero,
                    theme.AccentFillColorDefault);
            }
        }
    }
}
