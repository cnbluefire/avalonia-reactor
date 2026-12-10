namespace Reactor.Core;

/// <summary>
/// 浮层面板阴影（对应 WinUI 弹出层的 FlyoutPresenter 投影）：快照绘制没有模糊原语，
/// 以分层扩边的半透明圆角矩形近似高斯边缘（外层淡、内层浓，下沉偏移模拟光源）。
/// 阴影向面板外扩 <see cref="Margin"/>：宿主内嵌模式直接画出界即可见；呈现器独立窗口模式下
/// 推出界的部分会被窗界裁掉，须由 PopupNode 在弹窗树模式预留同宽边距（<see cref="PopupNode.ShadowMargin"/>）。
/// </summary>
public static class PopupShadow
{
    /// <summary>阴影外扩边距（像素）：呈现器模式的预留边距与此一致。</summary>
    public const double Margin = 12;

    /// <summary>面板绘制委托（静态方法引用，描述符相等性稳定）：在面板底色之前绘制。</summary>
    public static void Draw(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var baseRadius = UiTheme.ControlCornerRadius;
        for (var i = 5; i >= 1; i--)
        {
            var expand = i * (Margin / 5);
            // 外层几不可见、贴边层最浓；逐层下沉一点模拟光源高度差。
            var alpha = (byte)(14 + (5 - i) * 9);
            var rect = new Rect(
                bounds.X - expand,
                bounds.Y - expand + i * 0.9,
                bounds.Width + expand * 2,
                bounds.Height + expand * 2);
            scope.Fill(rect, CornerRadius.All(baseRadius + expand), new Color(alpha, 0, 0, 0));
        }
    }
}
