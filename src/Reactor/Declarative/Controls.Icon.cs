using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>图标（函数组件，对应 Compose <c>Icon(ImageVector)</c> / WinUI <c>FontIcon</c> 静态面）：
/// 矢量图元素 + 主题染色（未给 tint 时取主文字色，禁用取禁用色）；字形素材见 <see cref="IconImages"/>。</summary>
public static partial class Controls
{
    [Composable]
    public static Element Icon_Render(
        RenderContext ctx, VectorImage image, double size = 16,
        Color? tint = null, bool enabled = true, string? contentDescription = null)
    {
        _ = ctx;
        var theme = ThemeAmbient.Current;
        return new VectorImageElement
        {
            Image = image,
            TintColor = tint ?? (enabled ? theme.TextFillColorPrimary : theme.TextFillColorDisabled),
            DesiredSize = new Size(size, size),
            ContentDescription = contentDescription,
        };
    }
}
