namespace Reactor.Core;

/// <summary>
/// 投影分层绘制（对应 WinUI 弹出层的 FlyoutPresenter 投影外观）：快照绘制没有模糊原语，
/// 以分层扩边的半透明圆角矩形近似高斯边缘（外层淡、内层浓，逐层下沉一点模拟光源）。
/// 具体阴影行为由通用 <see cref="DropShadow"/> modifier 承担；本类只留浮层共用的边距常量与绘制实现。
/// </summary>
public static class PopupShadow
{
    /// <summary>浮层阴影外扩边距（像素）：呈现器模式的预留边距与此一致。</summary>
    public const double Margin = 12;

    /// <summary>
    /// 按参数绘制分层投影：共 5 层由外向内扩边递减、alpha 递增；
    /// 每层在外扩基础上再下沉一点（量随模糊半径缩放），最终合成近似柔和边缘。
    /// </summary>
    internal static void DrawShadow(DrawScope scope, double blurRadius, Color color, CornerRadius radius, Point offset)
    {
        if (blurRadius <= 0 || color.A == 0)
            return;

        var bounds = scope.SpaceBounds;
        for (var i = 5; i >= 1; i--)
        {
            var expand = i * (blurRadius / 5);
            // 与既有浮层阴影同一浓淡曲线：最外层几不可见、贴边层最浓（相对 color.A 缩放）。
            var alpha = (byte)(color.A * ((14 + (5 - i) * 9) / 255.0));
            // 下沉量只在层内消化（缩短高度），层底贴 bounds+expand——否则最外层底边越过预留边距被窗界裁掉。
            var sink = i * 0.9 * (blurRadius / Margin);
            var rect = new Rect(
                bounds.X - expand + offset.X,
                bounds.Y - expand + offset.Y + sink,
                bounds.Width + expand * 2,
                bounds.Height + expand * 2 - sink);
            var layerRadius = new CornerRadius(
                radius.TopLeft + expand, radius.TopRight + expand,
                radius.BottomRight + expand, radius.BottomLeft + expand);
            scope.Fill(rect, layerRadius, color.WithAlpha(alpha));
        }
    }
}
