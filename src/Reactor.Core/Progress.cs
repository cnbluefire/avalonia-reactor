using System;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 进度指示器基类（对应 Compose Material3 <c>LinearProgressIndicator</c>/<c>CircularProgressIndicator</c>）：
/// <see cref="Progress"/> 为 null 表示不确定型（indeterminate），由帧时钟驱动相位循环；
/// 非 null 为确定型（钳到 0..1），并在语义上暴露 <c>ProgressBarRangeInfo(值, 0, 1)</c>（只读）。
/// 相位循环只在不确定且已量测、且注入了帧时钟时运行；转回确定型立即停止。
/// </summary>
public abstract class ProgressIndicatorNode : Node
{
    private static readonly InfiniteRepeatableSpec<float> IndeterminateSpec = new(
        new TweenSpec<float>(1200, easing: EasingFunctions.Linear),
        RepeatMode.Restart);

    protected static readonly Color Accent = Color.FromRgb(0x00, 0x78, 0xD4);
    protected static readonly Color TrackColor = Color.FromRgb(0x3A, 0x3A, 0x40);

    private readonly MonotonicFrameClock? _clock;
    private readonly Semantics _semantics = new();
    private readonly Animatable<float, AnimationVector1D> _phase = new(0f, TwoWayConverters.Float);

    private float? _progress;
    private bool _loopRunning;

    protected ProgressIndicatorNode(float? progress, MonotonicFrameClock? clock)
        : base(NodeKind.Custom)
    {
        _clock = clock;
        _progress = Normalize(progress);
        RefreshSemantics();
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>进度分数 0..1（null=不确定型；NaN 视为不确定型，越界值钳到 [0,1]）。</summary>
    public float? Progress
    {
        get => _progress;
        set
        {
            var normalized = Normalize(value);
            if (_progress == normalized)
                return;

            _progress = normalized;
            RefreshSemantics();
            if (normalized is not null)
                StopLoop();

            InvalidateDraw();
        }
    }

    /// <summary>是否不确定型。</summary>
    internal bool IsIndeterminate => _progress is null;

    /// <summary>相位值 0..1（不确定型绘制读取；测试断言推进）。</summary>
    internal float PhaseValue => _phase.Value;

    /// <summary>量测时调用：不确定且有钟时启动相位循环（幂等）。</summary>
    protected void EnsureIndeterminateLoop()
    {
        if (!IsIndeterminate || _clock is null || _loopRunning)
            return;

        _loopRunning = true;
        _ = RunLoopAsync();
    }

    async Task RunLoopAsync()
    {
        try
        {
            await _phase.AnimateTo(1f, IndeterminateSpec, _clock!);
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

    void RefreshSemantics()
    {
        if (_progress is { } value)
            _semantics.ProgressBarRangeInfo = new ProgressBarRangeInfo(value, 0f, 1f);
        else
            _semantics.Configuration.Remove(SemanticsProperties.ProgressBarRangeInfo);
    }

    static float? Normalize(float? value)
    {
        if (value is null || float.IsNaN(value.Value))
            return null;

        return Math.Clamp(value.Value, 0f, 1f);
    }
}

/// <summary>
/// 线性进度条（对应 Compose Material3 <c>LinearProgressIndicator</c>）：水平轨道，
/// 高 4（上限 8）、圆角随高；不确定型为一截滑块沿轨道往返滑过。
/// </summary>
public sealed class LinearProgressNode : ProgressIndicatorNode
{
    private const double SegmentFraction = 0.3;

    public LinearProgressNode(float? progress = null, MonotonicFrameClock? clock = null)
        : base(progress, clock)
    {
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        EnsureIndeterminateLoop();
        var size = constraints.Constrain(new Size(200, 8));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var trackHeight = Math.Min(8, bounds.Height);
        var trackTop = bounds.Y + (bounds.Height - trackHeight) / 2;
        var radius = CornerRadius.All(trackHeight / 2);
        var track = new Rect(bounds.X, trackTop, bounds.Width, trackHeight);
        scope.Fill(track, radius, TrackColor);

        double activeLeft;
        double activeWidth;
        if (Progress is { } fraction)
        {
            activeLeft = bounds.X;
            activeWidth = bounds.Width * fraction;
        }
        else
        {
            var startFraction = PhaseValue * (1 + SegmentFraction) - SegmentFraction;
            var start = bounds.X + bounds.Width * startFraction;
            var end = start + bounds.Width * SegmentFraction;
            activeLeft = Math.Max(start, bounds.X);
            activeWidth = Math.Min(end, bounds.Right) - activeLeft;
        }

        if (activeWidth > 0)
        {
            scope.Fill(
                new Rect(activeLeft, trackTop, activeWidth, trackHeight),
                radius,
                Accent);
        }
    }
}

/// <summary>
/// 圆形进度（对应 Compose Material3 <c>CircularProgressIndicator</c>）：40×40、描边宽 4，
/// 确定型从顶部顺时针扫过；不确定型为一段弧沿逆时针方向旋转一周（扫掠角随相位呼吸）。
/// </summary>
public sealed class CircularProgressNode : ProgressIndicatorNode
{
    private const double StrokeWidth = 4;

    public CircularProgressNode(float? progress = null, MonotonicFrameClock? clock = null)
        : base(progress, clock)
    {
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        EnsureIndeterminateLoop();
        var size = constraints.Constrain(new Size(40, 40));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var center = new Point(
            bounds.X + bounds.Width / 2,
            bounds.Y + bounds.Height / 2);
        var radius = Math.Min(bounds.Width, bounds.Height) / 2 - StrokeWidth / 2;
        if (radius <= 0)
            return;

        scope.StrokeArc(center, radius, 0, 360, StrokeWidth, TrackColor);

        if (Progress is { } fraction)
        {
            if (fraction > 0)
                scope.StrokeArc(center, radius, -90, fraction * 360, StrokeWidth, Accent);
        }
        else
        {
            // 扫掠角在 60°..270° 间呼吸，起始角整周旋转（相位驱动）。
            var phase = PhaseValue;
            var sweep = 60 + 210 * Math.Sin(phase * Math.PI);
            var start = -90 + phase * 360;
            scope.StrokeArc(center, radius, start, sweep, StrokeWidth, Accent);
        }
    }
}
