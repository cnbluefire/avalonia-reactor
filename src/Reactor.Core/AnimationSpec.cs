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
