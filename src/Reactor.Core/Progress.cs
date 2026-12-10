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
/// 不确定型循环周期 2000ms：ProgressBar 模板两指示器故事板总时长 2s（ProgressBar.xaml:100-110），
/// ProgressRing 动画视觉时长 20000000 ticks = 2s（ProgressRingIndeterminate.cpp:51）。
/// 语义范围信息由 <see cref="ProgressControl"/> 同步到同链语义节点。
/// </summary>
internal sealed class ProgressState
{
    private static readonly InfiniteRepeatableSpec<float> IndeterminateSpec = new(
        new TweenSpec<float>(2000, easing: EasingFunctions.Linear),
        RepeatMode.Restart);

    private const double StrokeWidth = 4;
    private const double LinearSegmentFraction = 0.3;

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
    /// 合成引用（工厂接线）：圆形不确定型绑定后改走合成无限旋转（服务端推进、不通知 UI），
    /// 未绑定时（无渲染层/测试）走相位循环回退。
    /// </summary>
    internal CompositionRef? CompositionRef { get; set; }

    private bool _rotationStarted;
    private ICompositionTarget? _rotationTarget;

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

    /// <summary>相位值 0..1（不确定型绘制读取；测试断言推进）。</summary>
    internal float PhaseValue => _phase.Value;

    /// <summary>量测时调用：不确定且有钟时启动相位循环（幂等）。</summary>
    internal void EnsureIndeterminateLoop()
    {
        SyncCompositionMode();
        if (!IsIndeterminate || _rotationStarted || _phase.BoundClock is null || _loopRunning)
            return;

        _loopRunning = true;
        _ = RunLoopAsync();
    }

    /// <summary>
    /// 合成旋转同步（圆形不确定型）：引用已绑定时停相位循环、启动无限旋转（服务端推进、UI 零通知）；
    /// 转确定型时停播并复位角度。量测与绘制期都会调用（绑定发生在首次树同步后，绘制期兜底接入）。
    /// </summary>
    internal void SyncCompositionMode()
    {
        if (Kind != ProgressKind.Circular)
            return;

        if (IsIndeterminate && CompositionRef?.IsAttached == true &&
            (!_rotationStarted || !ReferenceEquals(_rotationTarget, CompositionRef.Target)))
        {
            _rotationStarted = true;
            _rotationTarget = CompositionRef.Target;
            StopLoop();
            CompositionRef.StartInfiniteRotation(2000);
        }
        else if (!IsIndeterminate && _rotationStarted)
        {
            _rotationStarted = false;
            _rotationTarget = null;
            CompositionRef?.StopAnimation("RotationAngle");
            CompositionRef?.SetProperty("RotationAngle", 0f);
        }
    }

    async Task RunLoopAsync()
    {
        try
        {
            await _phase.AnimateTo(1f, IndeterminateSpec);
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
        var placeable = content.Measure(constraints);
        var size = constraints.Constrain(DesiredSize);
        return scope.Layout(size.Width, size.Height, s => s.Place(placeable, 0, 0));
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
        // WinUI 模板：轨道是居中 1px 线（ProgressBarTrackHeight），指示条占 MinHeight(3) 高、圆角 1.5。
        var trackHeight = Math.Min(1.0, bounds.Height);
        var activeHeight = Math.Min(3.0, bounds.Height);
        var trackTop = bounds.Y + (bounds.Height - trackHeight) / 2;
        var activeTop = bounds.Y + (bounds.Height - activeHeight) / 2;
        var track = new Rect(bounds.X, trackTop, bounds.Width, trackHeight);
        scope.Fill(track, CornerRadius.All(trackHeight / 2), theme.ControlStrongStrokeColorDefault);

        double activeLeft;
        double activeWidth;
        if (_progress is { } fraction)
        {
            activeLeft = bounds.X;
            activeWidth = bounds.Width * fraction;
        }
        else
        {
            var startFraction = PhaseValue * (1 + LinearSegmentFraction) - LinearSegmentFraction;
            var start = bounds.X + bounds.Width * startFraction;
            var end = start + bounds.Width * LinearSegmentFraction;
            activeLeft = Math.Max(start, bounds.X);
            activeWidth = Math.Min(end, bounds.Right) - activeLeft;
        }

        if (activeWidth > 0)
        {
            scope.Fill(
                new Rect(activeLeft, activeTop, activeWidth, activeHeight),
                CornerRadius.All(activeHeight / 2),
                theme.AccentFillColorDefault);
        }
    }

    void DrawCircular(DrawScope scope)
    {
        SyncCompositionMode();

        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var center = new Point(
            bounds.X + bounds.Width / 2,
            bounds.Y + bounds.Height / 2);
        var radius = Math.Min(bounds.Width, bounds.Height) / 2 - StrokeWidth / 2;
        if (radius <= 0)
            return;

        scope.StrokeArc(center, radius, 0, 360, StrokeWidth, theme.ControlStrongStrokeColorDefault);

        if (_rotationStarted)
        {
            // 合成旋转模式：扫掠角固定（视觉整体在服务端无限旋转），UI 线程零帧通知。
            scope.StrokeArc(center, radius, -90, 270, StrokeWidth, theme.AccentFillColorDefault);
            return;
        }

        if (_progress is { } fraction)
        {
            if (fraction > 0)
                scope.StrokeArc(center, radius, -90, fraction * 360, StrokeWidth, theme.AccentFillColorDefault);
        }
        else
        {
            // 扫掠角在 60°..270° 间呼吸，起始角整周旋转（相位驱动）。
            var phase = PhaseValue;
            var sweep = 60 + 210 * Math.Sin(phase * Math.PI);
            var start = -90 + phase * 360;
            scope.StrokeArc(center, radius, start, sweep, StrokeWidth, theme.AccentFillColorDefault);
        }
    }

    static float? Normalize(float? value)
    {
        if (value is null || float.IsNaN(value.Value))
            return null;

        return Math.Clamp(value.Value, 0f, 1f);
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
        var container = new ContainerNode(null, NodeKind.Progress);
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
        var compositionRef = new CompositionRef();
        state.CompositionRef = compositionRef;

        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(custom);
        container.Modifiers.AddPinned(new CompositionRefModifierNode(compositionRef));
        return container;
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
