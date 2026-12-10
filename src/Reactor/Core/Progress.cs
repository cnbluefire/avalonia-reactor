using System;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using AvaloniaVector = global::Avalonia.Vector;
using AvaloniaVector3D = global::Avalonia.Vector3D;

namespace Reactor.Core;

/// <summary>进度指示器种类（线性/圆形，共用同一进度状态与绘制委托，仅尺寸与绘制不同）。</summary>
internal enum ProgressKind
{
    Linear,
    Circular,
}

/// <summary>
/// 进度状态持有者（纯状态对象，对应 WinUI3 <c>ProgressBar</c>/<c>ProgressRing</c>）：
/// 持有进度分数；量测时按种类给期望尺寸（线性 200×3、圆形 40×40），绘制时按种类画轨道/弧
/// （执行由通用 CustomDraw 委托承载）。不确定型动画全部在 composition 服务端（子树视觉平移/旋转），
/// 本类只存纯状态（进度与动画活跃标志，不持有 Node）：模板子层恒常驻绘制，画什么由本状态决定；
/// 无渲染层绑定时不确定型只静态画弧/留白（不回退 UI 线程逐帧动画）。
/// 不确定型参数：线性 2000ms 双指示器（ProgressBar.xaml 故事板）；圆形扫掠固定 160°、3s 一圈
/// （ModernWpf 默认扫掠，周期为手感调整值）。圆环几何同源：设计尺寸 32、椭圆半径 8、描边 1.5、
/// 形状缩放 1.77（乘资源描边 4 的归一），非固定像素（见 RingGeometry）。
/// 语义范围信息由 <see cref="ProgressControl"/> 同步到同链语义节点。
/// </summary>
internal sealed class ProgressState
{
    /// <summary>不确定型扫掠角（ModernWpf ProgressRingIndicator 默认值）。</summary>
    private const double CircularIndeterminateSweepDegrees = 160;

    /// <summary>合成旋转周期（毫秒）：3s 一圈（用户手感调整，慢于 ModernWpf 的 1.6s）。</summary>
    private const double CircularRotationDurationMs = 3000;

    // 圆环几何（ModernWpf ProgressRingIndicator 的 Lottie 设计常量）：32 设计尺寸下椭圆半径 8、描边 1.5，
    // 整体缩放 1.77，资源描边 ProgressRingStrokeThickness=4 归一为 1。
    private const double LottieDesignSide = 32.0;
    private const double LottieShapeScale = 1.77;
    private const double LottieEllipseRadius = 8.0;
    private const double LottieStrokeThickness = 1.5;

    // 线性不确定型（WinUI ProgressBar.xaml:94-112 故事板 + ProgressBar.cpp:223-230 端点公式）：
    // 指示器1 宽 40%、由 -100% 平移到 300%（以自身宽为单位）、1.5s 到位后停留至 2s 周期 end；
    // 指示器2 宽 60%、0.75s 前停在 -150%、2s 平移到 166%。两段共用 KeySpline (0.4,0,0.6,1)。
    internal const double LinearIndicator1WidthFraction = 0.4;
    internal const double LinearIndicator2WidthFraction = 0.6;

    private float? _progress;

    internal ProgressState(ProgressKind kind, float? progress)
    {
        Kind = kind;
        _progress = Normalize(progress);
    }

    internal ProgressKind Kind { get; }

    /// <summary>宿主绘制失效回调（工厂在挂载后接线）。</summary>
    internal Action? InvalidateDraw { get; set; }

    /// <summary>
    /// 圆形前景弧子节点的合成引用（工厂接线）：不确定型绑定后只旋转前景弧子视觉
    /// （ModernWpf 模式：背景椭圆静态、前景弧起始角动画），服务端推进、不通知 UI。
    /// </summary>
    internal CompositionRef? ForegroundRef { get; set; }

    private bool _rotationStarted;
    private CompositionVisual? _rotationVisual;

    // 线性不确定型 composition 指示器（工厂接线）：两指示器子节点各一份合成引用，
    // 绑定后服务端平移关键帧推进（UI 零通知）。
    internal CompositionRef? Indicator1Ref { get; set; }

    internal CompositionRef? Indicator2Ref { get; set; }

    private bool _linearStarted;
    private CompositionVisual? _linearVisual1;
    private CompositionVisual? _linearVisual2;
    private double _linearWidth = -1;

    /// <summary>进度分数 0..1（null=不确定型；NaN 视为不确定型，越界值钳到 [0,1]）。</summary>
    internal float? Progress
    {
        get => _progress;
        set
        {
            var normalized = Normalize(value);
            if (_progress == normalized)
                return;

            _progress = normalized;
            SyncCompositionMode();
            InvalidateDraw?.Invoke();
        }
    }

    /// <summary>是否不确定型。</summary>
    internal bool IsIndeterminate => _progress is null;

    /// <summary>圆形前景弧旋转是否在跑（前景子节点绘制与测试断言用）。</summary>
    internal bool RotationActive => _rotationStarted;

    /// <summary>线性双指示器平移是否在跑（指示器子节点绘制与测试断言用）。</summary>
    internal bool IndicatorsActive => _linearStarted;

    /// <summary>
    /// 在给定视觉上启动圆形前景弧无限旋转（幂等；仅不确定型）。由合成引用的变化回调调用
    /// （Mounted/Resized 均可到——挂载可能早于量测，枢轴以比例声明由同步兑现，不依赖挂载时尺寸）。
    /// </summary>
    internal void StartRotation(CompositionVisual visual)
    {
        if (!IsIndeterminate || (_rotationStarted && ReferenceEquals(_rotationVisual, visual)))
            return;

        _rotationStarted = true;
        _rotationVisual = visual;

        // 直接在视觉上起无限旋转：绕中心顺时针，周期 3s（RotationAngle 单位是弧度，一圈 2π）。
        visual.AnchorPoint = new AvaloniaVector(0, 0);
        visual.CenterPoint = new AvaloniaVector3D(visual.Size.X / 2, visual.Size.Y / 2, 0);
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(CircularRotationDurationMs);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        animation.IterationCount = 1;
        animation.Direction = PlaybackDirection.Normal;
        var easing = new LinearEasing();
        animation.InsertKeyFrame(0f, 0f, easing);
        animation.InsertKeyFrame(1f, (float)(2 * Math.PI), easing);
        visual.StartAnimation("RotationAngle", animation);

        // 绝对枢轴只按当下尺寸落一次；再以比例声明交给树同步每趟兑现
        // （挂载可能早于量测、尺寸事后可能变化，比例不会过期）。
        if (ReferenceEquals(ForegroundRef?.BoundVisual, visual))
            ForegroundRef.PivotFraction = new AvaloniaVector(0.5, 0.5);
    }

    /// <summary>停止给定视觉上的前景弧旋转并复位角度（挂载回调的卸载侧与模式切换共用）。</summary>
    internal void StopRotation(CompositionVisual visual)
    {
        visual.StopAnimation("RotationAngle");
        visual.RotationAngle = 0f;
        if (ReferenceEquals(ForegroundRef?.BoundVisual, visual))
            ForegroundRef.PivotFraction = null;

        if (ReferenceEquals(_rotationVisual, visual))
        {
            _rotationStarted = false;
            _rotationVisual = null;
        }
    }

    /// <summary>
    /// 模式切换同步（Progress setter 调用）：转确定型停播（圆形复位角度、线性停双指示器）；
    /// 转不确定型且已绑定时启动。绑定时刻的启动由挂载回调负责，不在这里轮询。
    /// </summary>
    internal void SyncCompositionMode()
    {
        if (Kind == ProgressKind.Linear)
        {
            if (!IsIndeterminate && _linearStarted)
                StopLinearIndicators();

            return;
        }

        if (IsIndeterminate)
        {
            if (ForegroundRef?.BoundVisual is { } visual)
                StartRotation(visual);
        }
        else if (_rotationStarted && _rotationVisual is { } visual)
        {
            StopRotation(visual);
        }
    }

    /// <summary>
    /// 线性不确定型 composition 同步（绘制期调用，宽度取自当前边界）：
    /// 两指示器引用都已绑定且（未启动/目标换绑/宽度变化）时按模板端点启动服务端平移关键帧；
    /// 转确定型由 SyncCompositionMode 停播。
    /// </summary>
    internal void SyncLinearIndeterminate(double width)
    {
        if (Kind != ProgressKind.Linear)
            return;

        var attached = Indicator1Ref?.IsAttached == true && Indicator2Ref?.IsAttached == true;
        if (IsIndeterminate && attached && width > 0 &&
            (!_linearStarted ||
             !ReferenceEquals(_linearVisual1, Indicator1Ref!.BoundVisual) ||
             !ReferenceEquals(_linearVisual2, Indicator2Ref!.BoundVisual) ||
             !_linearWidth.Equals(width)))
        {
            _linearStarted = true;
            _linearVisual1 = Indicator1Ref!.BoundVisual;
            _linearVisual2 = Indicator2Ref!.BoundVisual;
            _linearWidth = width;
            StartLinearIndicators(width);
        }
    }

    private void StartLinearIndicators(double width)
    {
        var w = (float)width;
        var width1 = w * (float)LinearIndicator1WidthFraction;
        var width2 = w * (float)LinearIndicator2WidthFraction;
        StartIndicatorTranslation(
            Indicator1Ref!.BoundVisual!,
            (0f, -width1), (0.75f, width1 * 3f), (1f, width1 * 3f));
        StartIndicatorTranslation(
            Indicator2Ref!.BoundVisual!,
            (0f, width2 * -1.5f), (0.375f, width2 * -1.5f), (1f, width2 * 1.66f));
    }

    /// <summary>双指示器共用：2s 一周期无限重复平移（WinUI 故事板 KeySpline (0.4,0,0.6,1)）。</summary>
    static void StartIndicatorTranslation(CompositionVisual visual, params (float Offset, float X)[] frames)
    {
        var animation = visual.Compositor.CreateVector3DKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(2000);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        animation.IterationCount = 1;
        animation.Direction = PlaybackDirection.Normal;
        var easing = new SplineEasing(0.4, 0, 0.6, 1);
        foreach (var (offset, x) in frames)
            animation.InsertKeyFrame(offset, new AvaloniaVector3D(x, 0, 0), easing);

        visual.StartAnimation("Translation", animation);
    }

    private void StopLinearIndicators()
    {
        if (Indicator1Ref?.BoundVisual is { } visual1)
            visual1.StopAnimation("Translation");

        if (Indicator2Ref?.BoundVisual is { } visual2)
            visual2.StopAnimation("Translation");
        _linearStarted = false;
        _linearVisual1 = null;
        _linearVisual2 = null;
        _linearWidth = -1;
    }

    /// <summary>期望尺寸（对应模板默认尺寸：线性 200×3、圆形 40×40）。</summary>
    Size DesiredSize => Kind == ProgressKind.Linear ? new Size(200, 3) : new Size(40, 40);

    internal MeasureResult Measure(MeasureScope scope, Measurable content, Constraints constraints)
    {
        var size = constraints.Constrain(DesiredSize);
        // 子层（线性指示器/圆形前景弧）必须以定后尺寸量测：按可用宽量测会把段宽放大到数倍。
        var contentConstraints = Constraints.Loose(size.Width, size.Height);
        var placeable = content.Measure(contentConstraints);
        // 线性指示器子层（高 3）在高条内垂直居中，与快照轨道/指示条的居中口径一致。
        var offsetY = Kind == ProgressKind.Linear
            ? Math.Max(0, (size.Height - placeable.Height) / 2)
            : 0;
        return scope.Layout(size.Width, size.Height, s => s.Place(placeable, 0, offsetY));
    }

    internal void Draw(DrawScope scope)
    {
        if (Kind == ProgressKind.Linear)
            DrawLinear(scope);
        else
            DrawCircular(scope);
    }

    void DrawLinear(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;

        if (_progress is not { } fraction)
        {
            SyncLinearIndeterminate(bounds.Width);

            // 本节点快照什么都不画：模板不确定态轨道 opacity=0，两指示器由子节点经服务端
            // 平移动画呈现（未绑定时留白，无 UI 线程逐帧兜底动画）。
            return;
        }

        // WinUI 模板：轨道是居中 1px 线（ProgressBarTrackHeight），指示条占 MinHeight(3) 高、圆角 1.5。
        var trackHeight = Math.Min(1.0, bounds.Height);
        var activeHeight = Math.Min(3.0, bounds.Height);
        var trackTop = bounds.Y + (bounds.Height - trackHeight) / 2;
        var activeTop = bounds.Y + (bounds.Height - activeHeight) / 2;
        var track = new Rect(bounds.X, trackTop, bounds.Width, trackHeight);
        scope.Fill(track, CornerRadius.All(trackHeight / 2), theme.ControlStrongStrokeColorDefault);

        var activeWidth = bounds.Width * fraction;
        if (activeWidth > 0)
        {
            scope.Fill(
                new Rect(bounds.X, activeTop, activeWidth, activeHeight),
                CornerRadius.All(activeHeight / 2),
                theme.AccentFillColorDefault);
        }
    }

    void DrawCircular(DrawScope scope)
    {
        // 本体永远只画轨道全圆；accent 弧恒由前景子节点绘制（DrawForegroundArc），
        // 两种模式不在父/子之间切换绘制责任。
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var (center, radius, strokeWidth) = RingGeometry(bounds);
        if (radius <= 0 || strokeWidth <= 0)
            return;

        scope.StrokeArc(center, radius, 0, 360, strokeWidth, theme.ControlStrongStrokeColorDefault);
    }

    /// <summary>圆环几何：半径/描边随边长比例缩放（ModernWpf 公式，40px 时半径 17.7、描边约 3.32）。</summary>
    static (Point Center, double Radius, double StrokeWidth) RingGeometry(Rect bounds)
    {
        var side = Math.Min(bounds.Width, bounds.Height);
        var radius = side * LottieEllipseRadius * LottieShapeScale / LottieDesignSide;
        var strokeWidth = side * LottieStrokeThickness * LottieShapeScale / LottieDesignSide;
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        return (center, radius, strokeWidth);
    }

    /// <summary>
    /// 前景子节点的绘制：确定型画 fraction 扫掠（静态）；不确定型画固定 160° 扫掠，
    /// 旋转由子视觉的合成动画承担（未绑定时静止在顶部，无逐帧兜底）。
    /// </summary>
    internal void DrawForegroundArc(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var (center, radius, strokeWidth) = RingGeometry(bounds);
        if (radius <= 0 || strokeWidth <= 0)
            return;

        var sweep = _progress is { } fraction
            ? fraction * 360
            : CircularIndeterminateSweepDegrees;
        if (sweep <= 0)
            return;

        scope.StrokeArc(
            center,
            radius,
            -90,
            sweep,
            strokeWidth,
            ThemeAmbient.Current.AccentFillColorDefault);
    }

    static float? Normalize(float? value)
    {
        if (value is null || float.IsNaN(value.Value))
            return null;

        return Math.Clamp(value.Value, 0f, 1f);
    }
}

/// <summary>
/// 线性不确定型指示器子节点的量测策略：宽取父可用宽的固定比例，高封顶 MinHeight(3)。
/// （模板口径：指示器宽分别为条宽 40%/60%，高占 MinHeight。）
/// </summary>
internal sealed class LinearIndicatorMeasurePolicy(double widthFraction) : MeasurePolicy
{
    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var width = double.IsFinite(constraints.MaxWidth)
            ? constraints.MaxWidth * widthFraction
            : 200 * widthFraction;
        var height = double.IsFinite(constraints.MaxHeight)
            ? Math.Min(3.0, constraints.MaxHeight)
            : 3.0;
        var size = constraints.Constrain(new Size(width, height));
        return scope.Layout(size.Width, size.Height, _ => { });
    }
}

/// <summary>圆形前景弧子节点的量测策略：填满包装给定的可用尺寸（包装已按期望尺寸定后）。</summary>
internal sealed class CircularForegroundMeasurePolicy : MeasurePolicy
{
    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var width = double.IsFinite(constraints.MaxWidth) ? constraints.MaxWidth : 40;
        var height = double.IsFinite(constraints.MaxHeight) ? constraints.MaxHeight : 40;
        var size = constraints.Constrain(new Size(width, height));
        return scope.Layout(size.Width, size.Height, _ => { });
    }
}

/// <summary>
/// 组合式进度指示器组装工厂（供声明层工厂与测试共用同一套接线）：
/// 通用容器节点（叶子量测，种类 Progress）+ 钉住的语义节点与通用绘制节点（量测/绘制委托）。
/// 确定型暴露 <c>ProgressBarRangeInfo(值, 0, 1)</c>（只读，无 SetProgress），
/// 不确定型语义范围信息为空。
/// </summary>
internal static class ProgressControl
{
    internal static ContainerNode Create(ProgressKind kind, float? progress)
    {
        // 两类都在包装下带自持子层（线性双指示器 / 圆形前景弧），走 Box 通道量测子节点。
        var container = new ContainerNode(new BoxLayout(), NodeKind.Progress);
        var semantics = new Semantics();
        var state = new ProgressState(kind, progress);
        RefreshSemantics(semantics, state.Progress);

        var custom = new CustomDrawModifierNode
        {
            Holder = state,
            DrawAction = state.Draw,
            MeasureAction = state.Measure,
        };
        state.InvalidateDraw = () => custom.Host?.InvalidateDraw();

        container.Modifiers.AddPinned(semantics);
        if (kind == ProgressKind.Linear)
            // 模板以 ClipRect 裁剪滑出条外的指示器段。必须钉在 CustomDraw（布局修饰符）之前：
            // 裁剪空间按链上在先的布局修饰符收窄到内容测量尺寸（120）会误裁到半条外。
            container.Modifiers.AddPinned(new Clip());

        container.Modifiers.AddPinned(custom);

        if (kind == ProgressKind.Linear)
        {
            state.Indicator1Ref = new CompositionRef();
            state.Indicator2Ref = new CompositionRef();
            var indicator1 = CreateLinearIndicator(state, ProgressState.LinearIndicator1WidthFraction, state.Indicator1Ref);
            var indicator2 = CreateLinearIndicator(state, ProgressState.LinearIndicator2WidthFraction, state.Indicator2Ref);
            container.Add(indicator1, indicator2);
        }
        else
        {
            // 绑定/尺寸变化时启动旋转（幂等，尺寸无关的枢轴由比例声明兑现）、解绑停播；
            // 模式切换时启停由状态同步负责。
            state.ForegroundRef = new CompositionRef(change =>
            {
                if (change.Type == CompositionRefUpdateType.Unmounted)
                {
                    if (change.OldVisual is { } old)
                        state.StopRotation(old);
                }
                else if (change.NewVisual is { } visual)
                {
                    state.StartRotation(visual);
                }
            });
            container.Add(CreateCircularForeground(state, state.ForegroundRef));
        }

        return container;
    }

    /// <summary>圆形前景弧子节点（ModernWpf 模式）：填满包装，绘制固定扫掠的前景弧，旋转由合成引用驱动。</summary>
    private static ContainerNode CreateCircularForeground(ProgressState state, CompositionRef compositionRef)
    {
        var node = new ContainerNode(new CircularForegroundMeasurePolicy(), NodeKind.Progress);
        var custom = new CustomDrawModifierNode
        {
            Holder = state,
            DrawAction = state.DrawForegroundArc,
        };
        node.Modifiers.AddPinned(custom);
        node.Modifiers.AddPinned(new CompositionRefModifierNode(compositionRef));
        return node;
    }

    /// <summary>线性指示器子节点：量测定比例宽/3 高，绘制整段圆角填充（主题色在绘制期读，主题切换自动重绘）。</summary>
    private static ContainerNode CreateLinearIndicator(
        ProgressState state,
        double widthFraction,
        CompositionRef compositionRef)
    {
        var node = new ContainerNode(new LinearIndicatorMeasurePolicy(widthFraction), NodeKind.Progress);
        var custom = new CustomDrawModifierNode
        {
            Holder = state,
            DrawAction = scope =>
            {
                // 子节点恒常驻：未启动平移（未绑定/已转确定）时此处不画，画与不画由状态决定。
                if (!state.IndicatorsActive)
                    return;

                var bounds = scope.SpaceBounds;
                scope.Fill(
                    bounds,
                    CornerRadius.All(bounds.Height / 2),
                    ThemeAmbient.Current.AccentFillColorDefault);
            },
        };
        node.Modifiers.AddPinned(custom);
        node.Modifiers.AddPinned(new CompositionRefModifierNode(compositionRef));
        return node;
    }

    /// <summary>声明层更新路径：同步进度分数与语义范围信息。</summary>
    internal static void Update(ContainerNode container, float? progress)
    {
        var state = StateOf(container);
        state.Progress = progress;

        var semantics = container.Modifiers.Find<Semantics>()!;
        RefreshSemantics(semantics, state.Progress);
    }

    internal static ProgressState StateOf(ContainerNode container) =>
        (ProgressState)container.Modifiers.Find<CustomDrawModifierNode>()!.Holder!;

    static void RefreshSemantics(Semantics semantics, float? progress)
    {
        if (progress is { } value)
            semantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(value, 0f, 1f);
        else
            semantics.Configuration.Remove(SemanticsProperties.ProgressBarRangeInfo);
    }
}
