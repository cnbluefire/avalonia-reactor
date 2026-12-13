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

        var header = new Controls.TextField(
            query,
            value =>
            {
                onQueryChanged(value);
                setOpen(true);
            },
            placeholder, default, enabled, true, false, null)
        {
            Modifier = Modifier.Empty
                .Then(new PopupFocusBridgeElement(FocusFirstFocusable))
                .Then(new SizeElement(width, null)),
        };

        return AttachSelectionPopup(header, scrollState, open && filtered.Count > 0, filtered,
            onDismissRequest: () => setOpen(false), onClosed: null);
    }
}
