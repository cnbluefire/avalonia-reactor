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
        Action? onDone = null)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new TextFieldSlot(interaction));
        slot.Enabled = enabled;

        var theme = ThemeAmbient.Current;
        var effectiveStyle = style.Equals(default(TextStyle)) ? TextStyle.Default : style;

        var input = new TextInput
        {
            Value = value,
            OnValueChange = onValueChange,
            Style = effectiveStyle,
            Enabled = enabled,
            SingleLine = singleLine,
            Password = password,
            OnDone = onDone,
            InteractionSource = interaction.Source,
        };

        Element[] children = value.Length == 0 && placeholder is not null
            ? new Element[]
            {
                input,
                new Text { Value = placeholder, Style = effectiveStyle.WithColor(theme.TextFillColorTertiary) },
            }
            : new Element[] { input };

        return new Container
        {
            Layout = LayoutKind.Box,
            // Stretch 排列：输入子层填满内容区（bounds 为整框、空白处点击亦聚焦），量测仍取自然尺寸。
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = Modifier.Empty
                .CustomDraw(slot, slot.Draw)
                .Then(new MinSizeElement(null, TextFieldMinHeight))
                .Then(new PaddingElement(TextFieldPadding)),
            Children = children,
        };
    }

    /// <summary>样式壳槽位：交互源跨渲染稳定，边框绘制读其快照（聚焦/悬停/禁用）。</summary>
    internal sealed class TextFieldSlot
    {
        internal TextFieldSlot(InteractionState interaction) => Interaction = interaction;

        internal InteractionState Interaction { get; }

        internal bool Enabled { get; set; } = true;

        internal void Draw(DrawScope scope)
        {
            // 边框/底色/聚焦下边：自原 TextFieldNode chrome 绘制逐条移植（WinUI TextBox 模板令牌）。
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            var state = Interaction.Source.CaptureState(theme, Enabled);
            scope.Fill(
                bounds,
                radius,
                Enabled ? theme.ControlFillColorInputActive : theme.ControlFillColorDisabled);
            scope.Stroke(
                bounds,
                radius,
                Enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled,
                1);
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
