using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>展开器（函数组件）：标题行 + 可展开内容。</summary>
public static partial class Controls
{
    private sealed class ExpanderSlot
    {
        public required InteractionState Interaction { get; init; }
        public bool Expanded { get; set; }
        public bool Enabled { get; set; } = true;
        public Node? Host { get; set; }

        public void DrawChevron(DrawScope scope)
        {
            Host = scope.Node;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            scope.FillGlyph(
                Expanded ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
                new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
        }
    }

    [Composable]
    public static Element Expander_Render(
        RenderContext ctx, string header, Element content, bool expanded,
        Action<bool>? onExpandedChanged, bool enabled = true)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new ExpanderSlot { Interaction = interaction });
        slot.Expanded = expanded;
        slot.Enabled = enabled;

        var theme = ThemeAmbient.Current;
        var headerRow = new Row {
            Spacing = 8,
            VerticalContentAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new ClickableElement(() =>
                {
                    if (enabled)
                        onExpandedChanged?.Invoke(!expanded);
                }) { Enabled = enabled, InteractionSource = interaction.Source })
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new PaddingElement(new Thickness(8, 6, 8, 6))),
            Children = new Element[]
            {
                new Text
                {
                    Value = header,
                    Style = LocalTextStyle.Current with
                    {
                        Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                    },
                },
                new Spacer(),
                new Box {
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(slot, slot.DrawChevron))
                        .Then(new SizeElement(12, 12))},
            }};

        var children = new System.Collections.Generic.List<Element> { headerRow };
        if (expanded)
            children.Add(content);

        return new Column {
            Children = children};
    }

}
