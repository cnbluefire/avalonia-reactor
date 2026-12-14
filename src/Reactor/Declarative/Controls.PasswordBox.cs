using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>密码框（函数组件，与 TextBox 平级）：样式壳的密码形态——掩码输入 + 右侧显示/隐藏钮
/// （模板 RevealButton），右键菜单仅粘贴/全选。边框/裁剪/占位等共用壳由
/// <see cref="BuildTextControlShell"/> 组装，不经 TextBox。</summary>
public static partial class Controls
{
    [Composable]
    public static Element PasswordBox_Render(
        RenderContext ctx, string value, Action<string> onValueChange,
        string? placeholder = null, bool enabled = true, Action? onDone = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new TextBoxSlot(interaction));
        var scrollState = ctx.UseMemo(() => new ScrollState());

        // 显示切换（模板 RevealButton）：有文本时帧内眼钮切换掩码，清空即复位。
        var revealInteraction = ctx.UseInteraction();
        var (revealed, setRevealed) = ctx.UseState(false);
        ctx.UseEffect(() =>
        {
            if (value.Length == 0 && revealed)
                setRevealed(false);
        }, value.Length == 0);

        Element? revealButton = value.Length > 0
            ? BuildRevealButton(revealInteraction, enabled, revealed, () => setRevealed(!revealed))
            : null;

        return BuildTextControlShell(
            slot, scrollState, value, onValueChange, placeholder, default,
            enabled, singleLine: true, masked: !revealed, onDone,
            squareBottomCorners: false, revealButton,
            BuildEditMenuItems(slot, passwordOnly: true, enabled));
    }

    /// <summary>显示/隐藏切换钮（帧内）：32 宽、无边框（模板 Margin 0,4,4,4 的眼钮改由行拉伸给出高度，字形 U+F78D 16px）。</summary>
    static Element BuildRevealButton(
        InteractionState revealInteraction, bool enabled, bool revealed, Action toggle)
    {
        var revealSemantics = new SemanticsConfiguration();
        revealSemantics.Set(SemanticsProperties.Role, SemanticsRole.Button);
        return new Box {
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
                        toggle();
                }) { Enabled = enabled, InteractionSource = revealInteraction.Source })
                .Then(new SemanticsElement(revealSemantics))
                .Then(new SizeElement(32, null))};
    }
}
