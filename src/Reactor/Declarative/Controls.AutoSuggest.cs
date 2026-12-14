using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>自动建议框（函数组件）：文本输入外的建议下拉（调用方提供全量建议，构建器按查询过滤）。</summary>
public static partial class Controls
{
    static bool FocusFirstFocusable(Node subtree)
    {
        if (subtree.Modifiers.Find<Focusable>() is { } focusable && focusable.RequestFocus())
            return true;

        foreach (var child in subtree.Children)
        {
            if (FocusFirstFocusable(child))
                return true;
        }

        return false;
    }

    [Composable]
    public static Element AutoSuggestBox_Render(
        RenderContext ctx, string query, Action<string> onQueryChanged,
        IReadOnlyList<string> suggestions, Action<string>? onSuggestionChosen = null,
        string? placeholder = null, bool enabled = true, double width = 320)
    {
        var (open, setOpen) = ctx.UseState(false);

        var filtered = new List<Element>();
        foreach (var suggestion in suggestions)
        {
            if (query.Length > 0 && !suggestion.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            var captured = suggestion;
            filtered.Add(new Controls.DropdownMenuItem(
                () =>
                {
                    if (!enabled)
                        return;
                    onSuggestionChosen?.Invoke(captured);
                    onQueryChanged(captured);
                    setOpen(false);
                },
                enabled,
                Children: new Element[] { new Text { Value = captured } }));
        }

        var scrollState = ctx.UseMemo(() => new ScrollState());
        var expanded = open && filtered.Count > 0;

        var header = new Controls.TextField(
            query,
            value =>
            {
                onQueryChanged(value);
                setOpen(true);
            },
            placeholder, default, enabled, true, false, null, SquareBottomCorners: expanded)
        {
            Modifier = Modifier.Empty
                .Then(new PopupFocusBridgeElement(FocusFirstFocusable))
                .Then(new SizeElement(width, null)),
        };

        // WinUI：建议容器宽恒等于控件宽（原生代码 put_Width(ActualWidth)），列表高封顶
        // AutoSuggestListMaxHeight 374（容器上下内边距 2+2 另计）；展开时输入框底角与
        // 面板顶角同去圆角，拼成视觉整块（接缝底边一条直线贯通）。
        return AttachSelectionPopup(header, scrollState, expanded, filtered,
            onDismissRequest: () => setOpen(false), onClosed: null,
            maxPopupHeight: 378, anchorWidthExact: true, squareTopCorners: true);
    }
}
