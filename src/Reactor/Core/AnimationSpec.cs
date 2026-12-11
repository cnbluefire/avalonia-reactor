using System;

namespace Reactor.Core;

/// <summary>
/// 时间曲线：输入归一化进度 <c>[0,1]</c>，输出仍应落在 <c>[0,1]</c>。
/// 对应 Compose 的 <c>Easing</c>；这里用委托而不是接口，调用点更轻。
/// </summary>
public delegate float Easing(float fraction);

/// <summary>
/// 常用时间曲线。对应 Compose 的 <c>EasingFunctions</c> 和 <c>CubicBezierEasing</c>。
/// 贝塞尔控制点与 Material 的默认曲线一致。
/// </summary>
public static class EasingFunctions
{
    public static readonly Easing Linear = fraction => fraction;

    public static readonly Easing FastOutSlowIn = CubicBezier(0.4f, 0f, 0.2f, 1f);

    public static readonly Easing LinearOutSlowIn = CubicBezier(0f, 0f, 0.2f, 1f);

    public static readonly Easing FastOutLinearIn = CubicBezier(0.4f, 0f, 1f, 1f);

    public static readonly Easing EaseIn = CubicBezier(0.42f, 0f, 1f, 1f);

    public static readonly Easing EaseOut = CubicBezier(0f, 0f, 0.58f, 1f);

    public static readonly Easing EaseInOut = CubicBezier(0.42f, 0f, 0.58f, 1f);

    /// <summary>WinUI ProgressBar 不确定型故事板的 KeySpline（0.4, 0.0, 0.6, 1.0，ProgressBar.xaml:103）。</summary>
    public static readonly Easing ProgressBarIndeterminate = CubicBezier(0.4f, 0f, 0.6f, 1f);

    /// <summary>WinUI ControlFastOutSlowInKeySpline（0, 0, 0, 1）：主题动画通用快入缓停曲线（SplitOpen/Popup 入场同款）。</summary>
    public static readonly Easing WinUiFastOutSlowIn = CubicBezier(0f, 0f, 0f, 1f);

    /// <summary>
    /// 三次贝塞尔曲线。两个端点是 (0,0) 和 (1,1)，参数是中间两个控制点。
    /// 对 x 求参数 t，再用同一个 t 求 y；x 上往返使用牛顿迭代，失败时退化为二分。
    /// </summary>
    public static Easing CubicBezier(float x1, float y1, float x2, float y2)
    {
        return fraction =>
        {
            if (fraction <= 0f)
                return 0f;
            if (fraction >= 1f)
                return 1f;

            var t = SolveParameter(x1, x2, fraction);
            return Bezier(y1, y2, t);
        };
    }

    private static float SolveParameter(float x1, float x2, float x)
    {
        var t = x;

        // 牛顿迭代：曲线在常见控制点下很平滑，通常 3~4 次就收敛。
        for (var i = 0; i < 8; i++)
        {
            var error = Bezier(x1, x2, t) - x;
            if (MathF.Abs(error) < 1e-6f)
                return t;

            var derivative = BezierDerivative(x1, x2, t);
            if (MathF.Abs(derivative) < 1e-6f)
                break;

            t -= error / derivative;
            t = Math.Clamp(t, 0f, 1f);
        }

        // 退化时用二分保证有解。
        var low = 0f;
        var high = 1f;
        for (var i = 0; i < 20; i++)
        {
            var value = Bezier(x1, x2, t);
            if (MathF.Abs(value - x) < 1e-6f)
                return t;

            if (value < x)
                low = t;
            else
                high = t;

            t = (low + high) / 2f;
        }

        return t;
    }

    private static float Bezier(float p1, float p2, float t)
    {
        var u = 1f - t;
        return 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t;
    }

    private static float BezierDerivative(float p1, float p2, float t)
    {
        var u = 1f - t;
        return 3f * u * u * p1 + 6f * u * t * (p2 - p1) + 3f * t * t * (1f - p2);
    }
}

/// <summary>
/// 动画规格：描述“从当前值到目标值要走多久、走什么曲线”。
/// 对应 Compose 的 <c>AnimationSpec&lt;T&gt;</c>。
///
/// 规格本身不知道目标类型如何插值；<see cref="Vectorize{V}"/> 用转换器把值变成向量，
/// 之后的时间计算都在 <see cref="VectorizedAnimationSpec{V}"/> 上完成。
/// </summary>
public abstract class AnimationSpec<T>
{
    /// <summary>把面向具体类型的规格转成面向向量的规格。</summary>
    public abstract VectorizedAnimationSpec<V> Vectorize<V>(TwoWayConverter<T, V> converter)
        where V : AnimationVector;
}

/// <summary>
/// 已向量化的动画规格。对应 Compose 的 <c>VectorizedAnimationSpec&lt;V&gt;</c>。
/// 时间是单调的纳秒时间，速度单位是“值/秒”。
/// </summary>
public abstract class VectorizedAnimationSpec<V> where V : AnimationVector
{
    /// <summary>从 <paramref name="start"/> 到 <paramref name="target"/> 的总时长（含延迟）。</summary>
    public abstract long GetDurationNanos(V start, V target, V initialVelocity);

    /// <summary>在 <paramref name="playTimeNanos"/> 时刻的值。</summary>
    public abstract V GetValueFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity);

    /// <summary>在 <paramref name="playTimeNanos"/> 时刻的速度（值/秒）。</summary>
    public abstract V GetVelocityFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity);
}

/// <summary>
/// 补间规格。对应 Compose 的 <c>TweenSpec&lt;T&gt;</c>：固定时长，可选延迟和时间曲线，
/// 不关心初始速度，从起点匀速/曲线地走到终点。
/// </summary>
public sealed class TweenSpec<T> : AnimationSpec<T>
{
    public TweenSpec(int durationMillis, int delayMillis = 0, Easing? easing = null)
    {
        if (durationMillis < 0)
            throw new ArgumentOutOfRangeException(nameof(durationMillis));
        if (delayMillis < 0)
            throw new ArgumentOutOfRangeException(nameof(delayMillis));

        DurationMillis = durationMillis;
        DelayMillis = delayMillis;
        Easing = easing ?? EasingFunctions.FastOutSlowIn;
    }

    public int DurationMillis { get; }

    public int DelayMillis { get; }

    public Easing Easing { get; }

    public override VectorizedAnimationSpec<V> Vectorize<V>(TwoWayConverter<T, V> converter) =>
        new VectorizedTweenSpec<V>(DurationMillis, DelayMillis, Easing);
}

/// <summary>
/// 向量版补间。对应 Compose 的 <c>VectorizedTweenSpec&lt;V&gt;</c>。
/// 值的计算公式是 <c>start + (target - start) * easing(fraction)</c>。
/// </summary>
public sealed class VectorizedTweenSpec<V> : VectorizedAnimationSpec<V> where V : AnimationVector
{
    private readonly long _durationNanos;
    private readonly long _delayNanos;
    private readonly Easing _easing;

    public VectorizedTweenSpec(int durationMillis, int delayMillis, Easing easing)
    {
        _durationNanos = (long)durationMillis * 1_000_000L;
        _delayNanos = (long)delayMillis * 1_000_000L;
        _easing = easing ?? throw new ArgumentNullException(nameof(easing));
    }

    public long DurationNanos => _durationNanos;

    public long DelayNanos => _delayNanos;

    public override long GetDurationNanos(V start, V target, V initialVelocity) =>
        _delayNanos + _durationNanos;

    public override V GetValueFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity)
    {
        var elapsed = playTimeNanos - _delayNanos;
        if (elapsed <= 0)
            return (V)start.Copy();

        if (_durationNanos == 0 || elapsed >= _durationNanos)
            return (V)target.Copy();

        var fraction = (float)elapsed / _durationNanos;
        var eased = _easing(fraction);
        return (V)start.Plus(target.Minus(start).Scale(eased));
    }

    public override V GetVelocityFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity)
    {
        var elapsed = playTimeNanos - _delayNanos;
        if (elapsed <= 0 || _durationNanos == 0 || elapsed >= _durationNanos)
            return (V)start.NewVector();

        var fraction = (float)elapsed / _durationNanos;
        var delta = 1e-3f;
        var low = _easing(Math.Max(0f, fraction - delta));
        var high = _easing(Math.Min(1f, fraction + delta));
        var slope = (high - low) / (Math.Min(1f, fraction + delta) - Math.Max(0f, fraction - delta));

        // 速度单位是值/秒，所以斜率还要除以时长（秒）。
        var seconds = _durationNanos / 1_000_000_000f;
        var perSecond = slope / seconds;
        return (V)target.Minus(start).Scale(perSecond);
    }
}

/// <summary>
/// 重复模式（对应 Compose 的 <c>RepeatMode</c>）：每轮重启，或往返播放。
/// </summary>
public enum RepeatMode
{
    Restart,
    Reverse,
}

/// <summary>
/// 弹簧规格。对应 Compose 的 <c>SpringSpec&lt;T&gt;</c>：
/// 二阶阻尼振子，刚度 <see cref="Stiffness"/>、阻尼比 <see cref="DampingRatio"/>。
/// 阻尼比 1 为临界阻尼（最快无过冲），小于 1 过冲回弹，大于 1 过阻尼慢速逼近，0 为无阻尼（永不 settling）。
/// 位置与速度都用闭式解逐维求值，因此重定向时速度连续.
/// </summary>
public sealed class SpringSpec<T> : AnimationSpec<T>
{
    public SpringSpec(float dampingRatio = 1f, float stiffness = 200f, float visibilityThreshold = 0.01f)
    {
        if (dampingRatio < 0)
            throw new ArgumentOutOfRangeException(nameof(dampingRatio));
        if (stiffness <= 0)
            throw new ArgumentOutOfRangeException(nameof(stiffness));
        if (visibilityThreshold <= 0)
            throw new ArgumentOutOfRangeException(nameof(visibilityThreshold));

        DampingRatio = dampingRatio;
        Stiffness = stiffness;
        VisibilityThreshold = visibilityThreshold;
    }

    public float DampingRatio { get; }

    public float Stiffness { get; }

    /// <summary>判定“停稳”的位置阈值（绝对值）；速度阈值按刚度同比缩放。</summary>
    public float VisibilityThreshold { get; }

    public override VectorizedAnimationSpec<V> Vectorize<V>(TwoWayConverter<T, V> converter) =>
        new VectorizedSpringSpec<V>(DampingRatio, Stiffness, VisibilityThreshold);
}

/// <summary>
/// 有限次重复规格。对应 Compose 的 <c>RepeatableSpec&lt;T&gt;</c>。
/// </summary>
public sealed class RepeatableSpec<T> : AnimationSpec<T>
{
    public RepeatableSpec(int iterations, AnimationSpec<T> animation, RepeatMode repeatMode = RepeatMode.Restart)
    {
        if (iterations <= 0)
            throw new ArgumentOutOfRangeException(nameof(iterations));

        Iterations = iterations;
        Animation = animation ?? throw new ArgumentNullException(nameof(animation));
        RepeatMode = repeatMode;
    }

    public int Iterations { get; }

    public AnimationSpec<T> Animation { get; }

    public RepeatMode RepeatMode { get; }

    public override VectorizedAnimationSpec<V> Vectorize<V>(TwoWayConverter<T, V> converter) =>
        new VectorizedRepeatableSpec<V>(Animation.Vectorize(converter), Iterations, RepeatMode, infinite: false);
}

/// <summary>
/// 无限重复规格。对应 Compose 的 <c>InfiniteRepeatableSpec&lt;T&gt;</c>（动画永不完成，直到被停止/替换）。
/// </summary>
public sealed class InfiniteRepeatableSpec<T> : AnimationSpec<T>
{
    public InfiniteRepeatableSpec(AnimationSpec<T> animation, RepeatMode repeatMode = RepeatMode.Restart)
    {
        Animation = animation ?? throw new ArgumentNullException(nameof(animation));
        RepeatMode = repeatMode;
    }

    public AnimationSpec<T> Animation { get; }

    public RepeatMode RepeatMode { get; }

    public override VectorizedAnimationSpec<V> Vectorize<V>(TwoWayConverter<T, V> converter) =>
        new VectorizedRepeatableSpec<V>(Animation.Vectorize(converter), 0, RepeatMode, infinite: true);
}

/// <summary>
/// 向量版弹簧。逐维闭式求解二阶阻尼振子（欠阻尼/临界/过阻尼三支）。
/// 时长用数值扫描确定（步长 1ms、上限 10s）：位置与速度同时进入阈值的第一时刻。
/// </summary>
public sealed class VectorizedSpringSpec<V> : VectorizedAnimationSpec<V> where V : AnimationVector
{
    private const double MaxSeconds = 10.0;

    private readonly float _dampingRatio;
    private readonly float _stiffness;
    private readonly float _threshold;

    public VectorizedSpringSpec(float dampingRatio, float stiffness, float visibilityThreshold)
    {
        _dampingRatio = dampingRatio;
        _stiffness = stiffness;
        _threshold = visibilityThreshold;
    }

    public override long GetDurationNanos(V start, V target, V initialVelocity)
    {
        if (_dampingRatio == 0f)
            return long.MaxValue;

        var dims = DimensionCount(start);
        var velocityThreshold = _threshold * Math.Max(1.0, Math.Sqrt(_stiffness));

        for (var step = 1; step <= 10_000; step++)
        {
            var t = step * 0.001;
            var settled = true;
            for (var i = 0; i < dims; i++)
            {
                var (x, v) = Evaluate(start[i], target[i], initialVelocity[i], t);
                if (Math.Abs(x - target[i]) > _threshold || Math.Abs(v) > velocityThreshold)
                {
                    settled = false;
                    break;
                }
            }

            if (settled)
                return (long)(t * 1_000_000_000);
        }

        return (long)(MaxSeconds * 1_000_000_000);
    }

    public override V GetValueFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity)
    {
        var t = Math.Max(0, playTimeNanos) / 1_000_000_000.0;
        var dims = DimensionCount(start);
        var components = new float[dims];
        for (var i = 0; i < dims; i++)
            components[i] = (float)Evaluate(start[i], target[i], initialVelocity[i], t).X;

        return BuildVector(start, components);
    }

    public override V GetVelocityFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity)
    {
        var t = Math.Max(0, playTimeNanos) / 1_000_000_000.0;
        var dims = DimensionCount(start);
        var components = new float[dims];
        for (var i = 0; i < dims; i++)
            components[i] = (float)Evaluate(start[i], target[i], initialVelocity[i], t).V;

        return BuildVector(start, components);
    }

    static int DimensionCount(V vector) => vector switch
    {
        AnimationVector1D => 1,
        AnimationVector2D => 2,
        AnimationVector3D => 3,
        AnimationVector4D => 4,
        _ => throw new NotSupportedException($"不支持的向量类型：{vector.GetType().Name}"),
    };

    static V BuildVector(V template, float[] components) => template switch
    {
        AnimationVector1D => (V)(AnimationVector)new AnimationVector1D(components[0]),
        AnimationVector2D => (V)(AnimationVector)new AnimationVector2D(components[0], components[1]),
        AnimationVector3D => (V)(AnimationVector)new AnimationVector3D(components[0], components[1], components[2]),
        AnimationVector4D => (V)(AnimationVector)new AnimationVector4D(components[0], components[1], components[2], components[3]),
        _ => throw new NotSupportedException($"不支持的向量类型：{template.GetType().Name}"),
    };

    private (double X, double V) Evaluate(double start, double target, double v0, double t)
    {
        if (t <= 0)
            return (start, v0);

        var w = Math.Sqrt(_stiffness);
        var d = start - target;
        var zeta = (double)_dampingRatio;

        if (zeta < 1.0 - 1e-6)
        {
            var wd = w * Math.Sqrt(1.0 - zeta * zeta);
            var a = d;
            var b = (v0 + zeta * w * d) / wd;
            var e = Math.Exp(-zeta * w * t);
            var cos = Math.Cos(wd * t);
            var sin = Math.Sin(wd * t);
            var x = target + e * (a * cos + b * sin);
            var v = e * ((b * wd - zeta * w * a) * cos + (-a * wd - zeta * w * b) * sin);
            return (x, v);
        }

        if (zeta <= 1.0 + 1e-6)
        {
            var e = Math.Exp(-w * t);
            var c = v0 + w * d;
            var x = target + e * (d + c * t);
            var v = e * (v0 - w * c * t);
            return (x, v);
        }

        var s = Math.Sqrt(zeta * zeta - 1.0);
        var r1 = -w * (zeta + s);
        var r2 = -w * (zeta - s);
        var coeffA = (v0 - r2 * d) / (r1 - r2);
        var coeffB = d - coeffA;
        var e1 = Math.Exp(r1 * t);
        var e2 = Math.Exp(r2 * t);
        return (target + coeffA * e1 + coeffB * e2, coeffA * r1 * e1 + coeffB * r2 * e2);
    }
}

/// <summary>
/// 向量版重复规格。按内层规格时长切片轮换：Restart 每轮从起点重播，Reverse 奇数轮倒放。
/// 无限重复时总时长为 <see cref="long.MaxValue"/>（动画永不完成，直到被停止/替换）。
/// </summary>
public sealed class VectorizedRepeatableSpec<V> : VectorizedAnimationSpec<V> where V : AnimationVector
{
    private readonly VectorizedAnimationSpec<V> _inner;
    private readonly int _iterations;
    private readonly RepeatMode _repeatMode;
    private readonly bool _infinite;

    public VectorizedRepeatableSpec(
        VectorizedAnimationSpec<V> inner,
        int iterations,
        RepeatMode repeatMode,
        bool infinite)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _iterations = iterations;
        _repeatMode = repeatMode;
        _infinite = infinite;
    }

    public override long GetDurationNanos(V start, V target, V initialVelocity)
    {
        if (_infinite)
            return long.MaxValue;

        var innerDuration = _inner.GetDurationNanos(start, target, initialVelocity);
        if (innerDuration == long.MaxValue)
            return long.MaxValue;

        try
        {
            return checked(innerDuration * _iterations);
        }
        catch (OverflowException)
        {
            return long.MaxValue;
        }
    }

    public override V GetValueFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity)
    {
        var innerDuration = _inner.GetDurationNanos(start, target, initialVelocity);
        if (innerDuration <= 0)
            return (V)target.Copy();

        if (!_infinite && playTimeNanos >= InnerTotal(innerDuration))
            return FinalValue(start, target);

        var (local, reversed) = Map(playTimeNanos, innerDuration);
        return reversed
            ? _inner.GetValueFromNanos(innerDuration - local, start, target, initialVelocity)
            : _inner.GetValueFromNanos(local, start, target, initialVelocity);
    }

    public override V GetVelocityFromNanos(
        long playTimeNanos,
        V start,
        V target,
        V initialVelocity)
    {
        var innerDuration = _inner.GetDurationNanos(start, target, initialVelocity);
        if (innerDuration <= 0 ||
            (!_infinite && playTimeNanos >= InnerTotal(innerDuration)))
        {
            return (V)start.NewVector();
        }

        var (local, reversed) = Map(playTimeNanos, innerDuration);
        var velocity = reversed
            ? _inner.GetVelocityFromNanos(innerDuration - local, start, target, initialVelocity)
            : _inner.GetVelocityFromNanos(local, start, target, initialVelocity);

        return reversed ? (V)velocity.Scale(-1f) : velocity;
    }

    V FinalValue(V start, V target) =>
        _repeatMode == RepeatMode.Reverse && !_infinite && _iterations % 2 == 0
            ? (V)start.Copy()
            : (V)target.Copy();

    long InnerTotal(long innerDuration) =>
        innerDuration == long.MaxValue ? long.MaxValue : innerDuration * _iterations;

    (long Local, bool Reversed) Map(long playTimeNanos, long cycleDuration)
    {
        var cycle = playTimeNanos / cycleDuration;
        var local = playTimeNanos % cycleDuration;
        var reversed = _repeatMode == RepeatMode.Reverse && (cycle & 1) == 1;
        return (local, reversed);
    }
}
