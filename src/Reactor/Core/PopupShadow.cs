namespace Reactor.Core;

/// <summary>
/// 浮层阴影配方（对齐 WinUI ThemeShadow 的窗口浮层口径）：
/// 深度档 Medium（ elevation 16，菜单/下拉浮层；ToolTip 为 Small）。
/// 配方溯源 `dxaml/xcp/components/graphics/inc/DropShadowRecipe.h`：
/// elevation = Translation.Z/2 = 16 时 ambient 不透明度为 0（只有 directional 一层），
/// DirectionalBlurRadius = Elevation（16，实际合成时 +1 补偿 = 17）、
/// DirectionalYOffset = Elevation × 0.5 = 8、透明度 Light 0.14 / Dark 0.26（纯黑）。
/// 预留边距溯源 `CThemeShadow::GetInsetsForWindowedPopup(Medium)`（手工紧包可见阴影）：
/// 左 10、上 2、右 10、下 18——上边小是因为阴影向下偏移。
/// </summary>
public static class PopupShadow
{
    /// <summary>浮层装饰预留边距（WinUI Medium 紧包边距）：定位排除此范围，阴影画在此空间内。</summary>
    public static readonly Thickness Insets = new(10, 2, 10, 18);

    /// <summary>Medium 档阴影规格（单层 directional）：模糊 17、向下偏移 8、纯黑按主题透明度。</summary>
    public static BoxShadowSpec[] ShadowsFor(bool dark) =>
        new[] { new BoxShadowSpec(0, 8, 17, 0, new Color(dark ? (byte)66 : (byte)36, 0, 0, 0)) };

    /// <summary>
    /// 入场滑动过渡规格（WinUI PopupThemeTransition 口径：250ms + ControlFastOutSlowInKeySpline）。
    /// 共享同一实例（描述符相等按引用，保逐趟复用同一动画）。
    /// </summary>
    public static readonly TweenSpec<float> EntranceSlideSpec =
        new(250, 0, EasingFunctions.WinUiFastOutSlowIn);
}
