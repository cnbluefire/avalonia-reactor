using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>页指示点（函数组件）：基 PagerState 的当前页指示与点击跳页。</summary>
public static partial class Controls
{
    [Composable]
    public static Element PipsPager_Render(
        RenderContext ctx, PagerState state, int pageCount,
        double dotSize = 6, double spacing = 5, bool enabled = true)
    {
        _ = state.Offset;
        var current = state.CurrentPage;
        var theme = ThemeAmbient.Current;

        var dots = new System.Collections.Generic.List<Element>(pageCount);
        for (var i = 0; i < pageCount; i++)
        {
            var index = i;
            var selected = i == current;
            var w = selected ? dotSize * 2.4 : dotSize;
            dots.Add(new Box {
                Modifier = Modifier.Empty
                    .Then(new CustomDrawElement(null, scope =>
                    {
                        var bounds = scope.SpaceBounds;
                        scope.Fill(
                            bounds,
                            CornerRadius.All(bounds.Height / 2),
                            selected ? theme.AccentFillColorDefault : theme.ControlStrongStrokeColorDefault);
                    }))
                    .Then(new ClickableElement(() =>
                    {
                        if (enabled)
                            state.ScrollToItem(index);
                    }) { Enabled = enabled })
                    .Then(new SizeElement(w, dotSize))});
        }

        return new Row {
            Spacing = spacing,
            VerticalContentAlignment = VerticalAlignment.Center,
            Children = dots};
    }
}
