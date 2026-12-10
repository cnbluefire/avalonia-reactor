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
/// 纯 UI 线程 Animatable 驱动（不需要组合层 Delay）：面板首次绘制时启动延时淡入；
/// 节点离场后反向短淡出与面板退场同拍。每次打开新建一个状态（关闭即弃，无常驻登记）。
/// 阴影本身是面板外层的独立 element（独立视觉），绘制委托即此状态的方法。
/// </summary>
public sealed class PopupShadowState
{
    /// <summary>展示动画播完后阴影才开始入场的等待（毫秒，与面板 Split 时长 250 一致）。</summary>
    public const int ShowDelayMillis = 250;

    /// <summary>阴影淡入时长（毫秒）。</summary>
    public const int ShowDurationMillis = 200;

    private static readonly AnimationSpec<float> ShowSpec =
        new TweenSpec<float>(ShowDurationMillis, ShowDelayMillis, EasingFunctions.Linear);
    private static readonly AnimationSpec<float> HideSpec =
        new TweenSpec<float>(120, 0, EasingFunctions.Linear);

    private readonly Animatable<float, AnimationVector1D> _alpha;
    private int _target = -1;

    public PopupShadowState(MonotonicFrameClock? clock) =>
        _alpha = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);

    /// <summary>当前阴影强度（0 无、1 全；测试与绘制共用）。</summary>
    public float Alpha => _alpha.Value;

    /// <summary>启动延时淡入（幂等；绘制首帧自动调用）。</summary>
    internal void BeginShow()
    {
        if (_target == 1)
            return;

        _target = 1;
        _ = _alpha.AnimateTo(1f, ShowSpec);
    }

    /// <summary>
    /// 阴影层绘制委托（实例方法引用，同一状态内描述符相等）：按节点离场态选目标值
    ///（未离场启动延时淡入、离场反向短淡出），再按强度缩放分层 alpha。
    /// </summary>
    public void Draw(DrawScope scope)
    {
        if (scope.Node.Exiting)
        {
            if (_target != 0)
            {
                _target = 0;
                _ = _alpha.AnimateTo(0f, HideSpec);
            }
        }
        else
        {
            BeginShow();
        }

        PopupShadow.DrawScaled(scope, _alpha.Value);
    }
}
