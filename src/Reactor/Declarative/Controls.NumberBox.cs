using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>数值框（函数组件）：WinUI NumberBox 壳（标题头 + 数值步进框本体）。步进/编辑/校验全在 NumericUpDown 节点。</summary>
public static partial class Controls
{
    [Composable]
    public static Element NumberBox_Render(
        RenderContext ctx, float value, Action<float>? onValueChange,
        float min = 0f, float max = 100f, float step = 1f,
        string? header = null,
        NumberBoxSpinButtonPlacementMode spinButtonPlacementMode =
            NumberBoxSpinButtonPlacementMode.Compact,
        bool enabled = true, double width = 160, TextStyle style = default)
    {
        _ = ctx;
        var input = new NumericUpDown
        {
            Value = value,
            OnValueChange = onValueChange ?? (_ => { }),
            Min = min,
            Max = max,
            Step = step,
            Enabled = enabled,
            Width = width,
            Style = style,
            SpinButtonPlacementMode = spinButtonPlacementMode,
        };

        if (string.IsNullOrEmpty(header))
            return input;

        var theme = ThemeAmbient.Current;
        return new Container
        {
            Layout = LayoutKind.Column,
            // 模板头边距 TextBoxTopHeaderMargin = 0,0,0,8。
            Spacing = 8,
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
                input,
            },
        };
    }
}
