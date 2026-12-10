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

    /// <summary>面板绘制委托（静态方法引用，描述符相等性稳定）：在面板底色之前绘制（不带延时入场）。</summary>
    public static void Draw(DrawScope scope) => DrawScaled(scope, 1f);

    internal static void DrawScaled(DrawScope scope, float scale)
    {
        if (scale <= 0.001f)
            return;

        var bounds = scope.SpaceBounds;
        var baseRadius = UiTheme.ControlCornerRadius;
        for (var i = 5; i >= 1; i--)
        {
            var expand = i * (Margin / 5);
            // 外层几不可见、贴边层最浓；逐层下沉一点模拟光源高度差。
            var alpha = (byte)((14 + (5 - i) * 9) * scale);
            var rect = new Rect(
                bounds.X - expand,
                bounds.Y - expand + i * 0.9,
                bounds.Width + expand * 2,
                bounds.Height + expand * 2);
            scope.Fill(rect, CornerRadius.All(baseRadius + expand), new Color(alpha, 0, 0, 0));
        }
    }
}

/// <summary>
/// 带延时入场的阴影状态（对应 WinUI ComboBox：展示动画播完后阴影才入场）。
/// 面板首次绘制时启动：先等展示动画时长（SplitOpen 167ms），再用短程补间淡入；
/// 无绑定帧钟时按既有空钟契约直接到位。每次打开新建一个状态（关闭即弃，无常驻登记）。
/// </summary>
public sealed class PopupShadowState
{
    /// <summary>展示动画播完后阴影才开始入场的等待（毫秒，与面板 Split 时长 250 一致）。</summary>
    public const int ShowDelayMillis = 250;

    /// <summary>阴影淡入时长（毫秒）。</summary>
    public const int ShowDurationMillis = 200;

    private readonly Animatable<float, AnimationVector1D> _alpha;
    private bool _started;

    public PopupShadowState(MonotonicFrameClock? clock) =>
        _alpha = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);

    /// <summary>当前阴影强度（0 无、1 全；测试与绘制共用）。</summary>
    public float Alpha => _alpha.Value;

    /// <summary>启动延时淡入（幂等；绘制首帧自动调用）。</summary>
    internal void BeginShow()
    {
        if (_started)
            return;

        _started = true;
        _ = _alpha.AnimateTo(
            1f,
            new TweenSpec<float>(ShowDurationMillis, ShowDelayMillis, EasingFunctions.Linear));
    }

    /// <summary>面板绘制委托（实例方法引用，同一状态内描述符相等）：首帧启动延时淡入，强度缩放分层 alpha。</summary>
    public void Draw(DrawScope scope)
    {
        BeginShow();
        PopupShadow.DrawScaled(scope, _alpha.Value);
    }
}
