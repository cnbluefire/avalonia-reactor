using System;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>进度指示器种类（线性/圆形，共用同一进度状态与绘制委托，仅尺寸与绘制不同）。</summary>
internal enum ProgressKind
{
    Linear,
    Circular,
}

/// <summary>
/// 进度状态持有者（纯状态对象，对应 WinUI3 <c>ProgressBar</c>/<c>ProgressRing</c>）：
/// 持有进度分数与不确定型相位动画；量测时按种类给期望尺寸（线性 200×3、圆形 40×40）并启动相位循环，
/// 绘制时按种类画轨道/弧（执行由通用 CustomDraw 委托承载）。转回确定型立即停循环。
/// 不确定型周期：线性 2000ms（ProgressBar 模板两指示器故事板总时长 2s，ProgressBar.xaml:100-110）；
/// 圆形扫掠固定 160°（ModernWpf ProgressRingIndicator.cs 默认 IndeterminateSweepAngle=160；
/// 故事板原为 1.6s 一圈，手感调整后放慢到 3s 一圈）。圆环几何同源：设计尺寸 32、椭圆半径 8、
/// 描边 1.5、形状缩放 1.77（乘资源描边 4 的归一），非固定像素（见 DrawCircular）。
/// 语义范围信息由 <see cref="ProgressControl"/> 同步到同链语义节点。
/// </summary>
internal sealed class ProgressState
{
    private static readonly InfiniteRepeatableSpec<float> LinearIndeterminateSpec = new(
        new TweenSpec<float>(2000, easing: EasingFunctions.Linear),
        RepeatMode.Restart);

    private static readonly InfiniteRepeatableSpec<float> CircularIndeterminateSpec = new(
        new TweenSpec<float>(3000, easing: EasingFunctions.Linear),
        RepeatMode.Restart);

    /// <summary>不确定型扫掠角（ModernWpf ProgressRingIndicator 默认值）。</summary>
    private const double CircularIndeterminateSweepDegrees = 160;

    /// <summary>合成旋转周期（毫秒）：与相位兜底的圆形规格同为 3s 一圈（用户手感调整，慢于 ModernWpf 的 1.6s）。</summary>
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
    private const double LinearIndeterminateDurationMs = 2000;

    private static readonly InfiniteRepeatableSpec<float> LinearCompositionSpec = new(
        new TweenSpec<float>(2000, easing: EasingFunctions.ProgressBarIndeterminate),
        RepeatMode.Restart);

    private readonly Animatable<float, AnimationVector1D> _phase;
    private float? _progress;
    private bool _loopRunning;

    internal ProgressState(ProgressKind kind, float? progress, MonotonicFrameClock? clock)
    {
        Kind = kind;
        _phase = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
        _progress = Normalize(progress);
    }

    internal ProgressKind Kind { get; }

    /// <summary>宿主绘制失效回调（工厂在挂载后接线）。</summary>
    internal Action? InvalidateDraw { get; set; }

    /// <summary>
    /// 圆形前景弧子节点的合成引用（工厂接线）：不确定型绑定后只旋转前景弧子视觉
    /// （ModernWpf 模式：背景椭圆静态、前景弧起始角动画），服务端推进、不通知 UI；
    /// 未绑定时（无渲染层/测试）走相位循环在快照里画旋转弧的回退。
    /// </summary>
    internal CompositionRef? ForegroundRef { get; set; }

    internal ContainerNode? ForegroundNode { get; set; }

    private bool _rotationStarted;
    private Avalonia.Rendering.Composition.CompositionVisual? _rotationVisual;

    // 线性不确定型 composition 指示器（工厂接线）：两指示器子节点各一份合成引用，
    // 绑定后服务端平移关键帧推进（UI 零通知）；未绑定走相位公式逐帧重录兜底（同公式同端点）。
    internal CompositionRef? Indicator1Ref { get; set; }

    internal CompositionRef? Indicator2Ref { get; set; }

    internal ContainerNode? Indicator1Node { get; set; }

    internal ContainerNode? Indicator2Node { get; set; }

    private bool _linearStarted;
    private Avalonia.Rendering.Composition.CompositionVisual? _linearVisual1;
    private Avalonia.Rendering.Composition.CompositionVisual? _linearVisual2;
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
            if (normalized is not null)
                StopLoop();

            SyncCompositionMode();
            InvalidateDraw?.Invoke();
        }
    }

    /// <summary>是否不确定型。</summary>
    internal bool IsIndeterminate => _progress is null;

    /// <summary>圆形前景弧旋转是否在跑（树同步据此在子视觉复位后恢复旋转中心点）。</summary>
    internal bool RotationActive => _rotationStarted;

    /// <summary>相位值 0..1（不确定型绘制读取；测试断言推进）。</summary>
    internal float PhaseValue => _phase.Value;

    /// <summary>量测时调用：不确定且有钟时启动相位循环（幂等）。</summary>
    internal void EnsureIndeterminateLoop()
    {
        SyncCompositionMode();
        if (!IsIndeterminate || _rotationStarted || _linearStarted || _phase.BoundClock is null || _loopRunning)
            return;

        _loopRunning = true;
        _ = RunLoopAsync();
    }

    /// <summary>
    /// 合成旋转同步（圆形不确定型）：前景引用已绑定时停相位循环、启动无限旋转（服务端推进、UI 零通知）；
    /// 转确定型时停播并复位角度。量测与绘制期都会调用（绑定发生在首次树同步后，绘制期兜底接入）。
    /// </summary>
    internal void SyncCompositionMode()
    {
        if (Kind == ProgressKind.Linear)
        {
            if (!IsIndeterminate && _linearStarted)
                StopLinearIndicators();

            return;
        }

        if (IsIndeterminate && ForegroundRef?.IsAttached == true &&
            (!_rotationStarted || !ReferenceEquals(_rotationVisual, ForegroundRef.BoundVisual)))
        {
            _rotationStarted = true;
            _rotationVisual = ForegroundRef.BoundVisual;
            StopLoop();
            CompositionAnimations.StartRotation(ForegroundRef.BoundVisual!, CircularRotationDurationMs);
        }
        else if (!IsIndeterminate && _rotationStarted)
        {
            _rotationStarted = false;
            _rotationVisual = null;
            if (ForegroundRef?.BoundVisual is { } visual)
            {
                CompositionAnimations.Stop(visual, "RotationAngle");
                visual.RotationAngle = 0f;
            }
        }

        // 中心点恢复由树同步在子视觉复位之后做（见 CompositionNodeTree），本方法只启停与可见性。

        if (ForegroundNode is not null)
            ForegroundNode.IsVisible = _rotationStarted;
    }

    /// <summary>
    /// 线性不确定型 composition 同步（绘制期调用，宽度取自当前边界）：
    /// 两指示器引用都已绑定且（未启动/目标换绑/宽度变化）时按模板端点启动服务端平移关键帧；
    /// 转确定型由 SyncCompositionMode 停播。相位循环在启动时停掉，未绑定期间由绘制兜底。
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
            StopLoop();
            StartLinearIndicators(width);
        }

        SyncIndicatorVisibility();
    }

    private void StartLinearIndicators(double width)
    {
        var w = (float)width;
        var width1 = w * (float)LinearIndicator1WidthFraction;
        var width2 = w * (float)LinearIndicator2WidthFraction;
        CompositionAnimations.StartTranslation(
            Indicator1Ref!.BoundVisual!,
            new[]
            {
                new CompositionVectorKeyframe(0f, new AnimationVector3D(-width1, 0, 0)),
                new CompositionVectorKeyframe(0.75f, new AnimationVector3D(width1 * 3f, 0, 0)),
                new CompositionVectorKeyframe(1f, new AnimationVector3D(width1 * 3f, 0, 0)),
            },
            LinearCompositionSpec);
        CompositionAnimations.StartTranslation(
            Indicator2Ref!.BoundVisual!,
            new[]
            {
                new CompositionVectorKeyframe(0f, new AnimationVector3D(width2 * -1.5f, 0, 0)),
                new CompositionVectorKeyframe(0.375f, new AnimationVector3D(width2 * -1.5f, 0, 0)),
                new CompositionVectorKeyframe(1f, new AnimationVector3D(width2 * 1.66f, 0, 0)),
            },
            LinearCompositionSpec);
    }

    private void StopLinearIndicators()
    {
        if (Indicator1Ref?.BoundVisual is { } visual1)
            CompositionAnimations.Stop(visual1, "Translation");

        if (Indicator2Ref?.BoundVisual is { } visual2)
            CompositionAnimations.Stop(visual2, "Translation");
        _linearStarted = false;
        _linearVisual1 = null;
        _linearVisual2 = null;
        _linearWidth = -1;
        SyncIndicatorVisibility();
    }

    private void SyncIndicatorVisibility()
    {
        if (Indicator1Node is not null)
            Indicator1Node.IsVisible = _linearStarted;

        if (Indicator2Node is not null)
            Indicator2Node.IsVisible = _linearStarted;
    }

    async Task RunLoopAsync()
    {
        try
        {
            await _phase.AnimateTo(
                1f, Kind == ProgressKind.Circular ? CircularIndeterminateSpec : LinearIndeterminateSpec);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _loopRunning = false;
        }
    }

    void StopLoop()
    {
        _phase.Stop();
        _loopRunning = false;
    }

    /// <summary>期望尺寸（对应模板默认尺寸：线性 200×3、圆形 40×40）。</summary>
    Size DesiredSize => Kind == ProgressKind.Linear ? new Size(200, 3) : new Size(40, 40);

    internal MeasureResult Measure(MeasureScope scope, Measurable content, Constraints constraints)
    {
        EnsureIndeterminateLoop();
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
            if (!_linearStarted)
                DrawLinearIndeterminateFallback(scope, theme, bounds);

            // 已绑定时本节点快照什么都不画：模板不确定态轨道 opacity=0，
            // 两指示器由子节点经服务端平移动画呈现（上方 Sync 已启停并同步可见性）。
            return;
        }

        SyncCompositionMode();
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

    /// <summary>
    /// 相位兜底（未绑定 composition 时）：按模板端点公式逐帧画双指示器，轨道隐藏（模板不确定态口径）。
    /// 指示器1 全程平移、指示器2 前 37.5% 停在起点；越界段手动钳到条内（快照无裁剪）。
    /// </summary>
    void DrawLinearIndeterminateFallback(DrawScope scope, UiTheme theme, Rect bounds)
    {
        var w = bounds.Width;
        if (w <= 0)
            return;

        var p = PhaseValue;
        var ease = EasingFunctions.ProgressBarIndeterminate;
        var width1 = w * LinearIndicator1WidthFraction;
        var width2 = w * LinearIndicator2WidthFraction;
        var x1 = -width1 + (width1 * 3 + width1) * ease(Math.Min(p / 0.75f, 1f));
        var t2 = p <= 0.375f ? 0f : Math.Min((p - 0.375f) / 0.625f, 1f);
        var x2 = width2 * -1.5 + (width2 * 1.66 + width2 * 1.5) * ease(t2);
        FillLinearSegment(scope, theme, bounds, x1, width1);
        FillLinearSegment(scope, theme, bounds, x2, width2);
    }

    static void FillLinearSegment(DrawScope scope, UiTheme theme, Rect bounds, double relativeX, double segmentWidth)
    {
        var left = Math.Max(bounds.X + relativeX, bounds.X);
        var right = Math.Min(bounds.X + relativeX + segmentWidth, bounds.Right);
        if (right <= left)
            return;

        var height = Math.Min(3.0, bounds.Height);
        var top = bounds.Y + (bounds.Height - height) / 2;
        scope.Fill(
            new Rect(left, top, right - left, height),
            CornerRadius.All(height / 2),
            theme.AccentFillColorDefault);
    }

    void DrawCircular(DrawScope scope)
    {
        SyncCompositionMode();

        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var center = new Point(
            bounds.X + bounds.Width / 2,
            bounds.Y + bounds.Height / 2);
        // 半径/描边随边长比例缩放（ModernWpf ProgressRingIndicator 公式）：40px 时半径 17.7、描边约 3.32。
        var side = Math.Min(bounds.Width, bounds.Height);
        var radius = side * LottieEllipseRadius * LottieShapeScale / LottieDesignSide;
        var strokeWidth = side * LottieStrokeThickness * LottieShapeScale / LottieDesignSide;
        if (radius <= 0 || strokeWidth <= 0)
            return;

        scope.StrokeArc(center, radius, 0, 360, strokeWidth, theme.ControlStrongStrokeColorDefault);

        if (_rotationStarted)
        {
            // 合成模式：快照只画轨道全圆；前景弧在子节点里以固定扫掠 160° 服务端旋转
            // （等效 ModernWpf 故事板旋转起始角，轨道不转），UI 线程零帧通知。
            return;
        }

        if (_progress is { } fraction)
        {
            if (fraction > 0)
                scope.StrokeArc(center, radius, -90, fraction * 360, strokeWidth, theme.AccentFillColorDefault);
        }
        else
        {
            // 相位兜底：扫掠固定 160°，起始角随相位整周旋转（与合成模式同运动，仅驱动线程不同）。
            var start = -90 + PhaseValue * 360;
            scope.StrokeArc(center, radius, start, CircularIndeterminateSweepDegrees, strokeWidth, theme.AccentFillColorDefault);
        }
    }

    /// <summary>前景子节点的绘制：以包装中心画固定扫掠的前景弧，旋转由子视觉的合成动画承担。</summary>
    internal void DrawForegroundArc(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var side = Math.Min(bounds.Width, bounds.Height);
        var radius = side * LottieEllipseRadius * LottieShapeScale / LottieDesignSide;
        var strokeWidth = side * LottieStrokeThickness * LottieShapeScale / LottieDesignSide;
        if (radius <= 0 || strokeWidth <= 0)
            return;

        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        scope.StrokeArc(
            center,
            radius,
            -90,
            CircularIndeterminateSweepDegrees,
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
    internal static ContainerNode Create(ProgressKind kind, float? progress, MonotonicFrameClock? clock)
    {
        // 两类都在包装下带自持子层（线性双指示器 / 圆形前景弧），走 Box 通道量测子节点。
        var container = new ContainerNode(new BoxLayout(), NodeKind.Progress);
        var semantics = new Semantics();
        var state = new ProgressState(kind, progress, clock);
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
            state.Indicator1Node = indicator1;
            state.Indicator2Node = indicator2;
            container.Add(indicator1, indicator2);
        }
        else
        {
            state.ForegroundRef = new CompositionRef();
            state.ForegroundNode = CreateCircularForeground(state, state.ForegroundRef);
            container.Add(state.ForegroundNode);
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
        node.IsVisible = false;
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
                var bounds = scope.SpaceBounds;
                scope.Fill(
                    bounds,
                    CornerRadius.All(bounds.Height / 2),
                    ThemeAmbient.Current.AccentFillColorDefault);
            },
        };
        node.Modifiers.AddPinned(custom);
        node.Modifiers.AddPinned(new CompositionRefModifierNode(compositionRef));
        node.IsVisible = false;
        return node;
    }

    /// <summary>声明层更新路径：同步进度分数与语义范围信息（转回确定型由状态对象停相位循环）。</summary>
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
