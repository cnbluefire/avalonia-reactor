namespace Reactor.Core;

/// <summary>
/// 主题阴影配方（对齐 WinUI ThemeShadow）：深度档规格与可见外溢推导。
/// 溯源 `dxaml/xcp/components/graphics/inc/DropShadowRecipe.h`：
/// Medium 档 elevation = Translation.Z/2 = 16 时 ambient 不透明度为 0（只有 directional 一层），
/// DirectionalBlurRadius = Elevation（16，实际合成时 +1 补偿 = 17）、
/// DirectionalYOffset = Elevation × 0.5 = 8、透明度 Light 0.14 / Dark 0.26（纯黑）。
/// 浮层内容手填装饰边距时用 <see cref="MediumExtent"/>（由规格按渲染层模糊外溢推导）：
/// Popup 会裁剪自身窗界外的内容，装饰区必须声明进界内（摆放排除、窗界包含）；
/// 阴影本身挂在内容的具体节点上，Popup 机制不感知、不假设其位置。
/// </summary>
public static class ThemeShadow
{
    /// <summary>Medium 档阴影规格（单层 directional）：模糊 17、向下偏移 8、纯黑按主题透明度。</summary>
    public static BoxShadowSpec[] Medium(bool dark) =>
        new[] { new BoxShadowSpec(0, 8, 17, 0, new Color(dark ? (byte)66 : (byte)36, 0, 0, 0)) };

    /// <summary>Medium 档的可见外溢范围（四边）：供浮层内容手填装饰预留边距。</summary>
    public static readonly Thickness MediumExtent = ExtentOf(Medium(false));

    /// <summary>
    /// 一组 outset 阴影规格的可见外溢范围（四边）：Avalonia Skia 后端的模糊换算为 σ=0.288675·Blur+0.5
    /// （DrawingContextImpl.SkBlurRadiusToSigma），可见外扩取 3σ 再按扩散与偏移平移，另加 2px 余量。
    /// 内嵌规格不计。独立阴影视觉的画布外扩与浮层装饰预留边距共用此口径。
    /// </summary>
    public static Thickness ExtentOf(IReadOnlyList<BoxShadowSpec> specs)
    {
        double left = 0, top = 0, right = 0, bottom = 0;
        foreach (var spec in specs)
        {
            if (spec.IsInset)
                continue;

            var sigma = spec.Blur <= 0 ? 0 : 0.288675 * spec.Blur + 0.5;
            var reach = spec.Spread + 3 * sigma + 2;
            left = Math.Max(left, reach - spec.OffsetX);
            right = Math.Max(right, reach + spec.OffsetX);
            top = Math.Max(top, reach - spec.OffsetY);
            bottom = Math.Max(bottom, reach + spec.OffsetY);
        }

        return new Thickness(left, top, right, bottom);
    }
}
