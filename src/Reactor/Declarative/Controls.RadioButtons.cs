using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>单选组与密码框（函数组件）：RadioButtons 纵/横排列一组单选并带可选组头；
/// PasswordBox 即样式壳 TextField 的密码形态。</summary>
public static partial class Controls
{
    [Composable]
    public static Element RadioButtons_Render(
        RenderContext ctx, IReadOnlyList<string> options, int selectedIndex,
        Action<int>? onSelectionChanged, string? header = null,
        bool enabled = true, bool vertical = true)
    {
        var theme = ThemeAmbient.Current;

        var items = new System.Collections.Generic.List<Element>(options.Count);
        for (var i = 0; i < options.Count; i++)
        {
            var index = i;
            items.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                // 整行可点选（标签区亦命中；单选钮自身先消费，不重复触发）。
                Modifier = new ClickableElement(() =>
                {
                    if (enabled)
                        onSelectionChanged?.Invoke(index);
                }) { Enabled = enabled },
                Children = new Element[]
                {
                    new Controls.Toggle(
                        ToggleKind.RadioButton, selectedIndex == i, false, enabled,
                        _ => onSelectionChanged?.Invoke(index)),
                    new Text
                    {
                        Value = options[i],
                        Style = LocalTextStyle.Current with
                        {
                            Color = enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled,
                        },
                    },
                },
            });
        }

        var group = new Container
        {
            Layout = vertical ? LayoutKind.Column : LayoutKind.Row,
            Spacing = vertical ? 8 : 16,
            VerticalAlignment = vertical ? VerticalAlignment.Top : VerticalAlignment.Center,
            Children = items,
        };

        if (string.IsNullOrEmpty(header))
            return group;

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 6,
            Children = new Element[]
            {
                new Text
                {
                    Value = header,
                    Style = LocalTextStyle.Current with { Color = theme.TextFillColorPrimary },
                },
                group,
            },
        };
    }

    [Composable]
    public static Element PasswordBox_Render(
        RenderContext ctx, string value, Action<string> onValueChange,
        string? placeholder = null, bool enabled = true, Action? onDone = null)
    {
        return new Controls.TextField(
            value, onValueChange, placeholder, default, enabled, true, true, onDone);
    }
}
