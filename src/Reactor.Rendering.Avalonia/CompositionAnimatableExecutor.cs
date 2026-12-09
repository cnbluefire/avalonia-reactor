using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using AvaloniaVector3D = Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 组合执行器：动画由组合层关键帧在服务端插值（显示速率、无 UI 帧），
/// 快照值通过传入的时钟低频回写（隔帧同步），供命中测试、滚动条与逻辑读取（与画面同公式、差 ≤1 节拍）。
///
/// 终值先行：启动时先把视觉基础值写到终点再播动画，停止/完成都落在终值；
/// 取消时基础值停留在最近一次同步值（先写后停，停在原地）。
/// 只接管 Tween 规格（其余规格回落时钟执行器，行为不变）。
/// </summary>
internal sealed class CompositionAnimatableExecutor : IAnimationExecutor
{
    private readonly CompositionVisual _visual;
    private readonly ScrollOrientation _orientation;

    public CompositionAnimatableExecutor(
        CompositionVisual visual,
        ScrollOrientation orientation)
    {
        _visual = visual ?? throw new ArgumentNullException(nameof(visual));
        _orientation = orientation;
    }

    public CompositionVisual Visual => _visual;

    public async Task ExecuteAsync<T, V>(
        Animatable<T, V> animatable,
        T target,
        AnimationSpec<T> spec,
        MonotonicFrameClock clock,
        CancellationToken cancellationToken)
        where V : AnimationVector
    {
        if (animatable is not Animatable<float, AnimationVector1D> floatAnimatable ||
            target is not float targetValue ||
            spec is not TweenSpec<float> tween ||
            VisualAnimationBinder.MapEasing(tween.Easing) is not { } easing)
        {
            await ClockAnimationExecutor.Instance.ExecuteAsync(animatable, target, spec, clock, cancellationToken);
            return;
        }

        var converter = TwoWayConverters.Float;
        var startValue = floatAnimatable.PeekValue();
        var startVector = converter.ConvertToVector(startValue);
        var targetVector = converter.ConvertToVector(targetValue);
        var startVelocity = floatAnimatable.VelocityVectorInternal;
        var vectorized = tween.Vectorize(converter);
        var durationNanos = vectorized.GetDurationNanos(startVector, targetVector, startVelocity);

        // 终值先行：基础属性写终点，动画从当前显示值插向终点（服务端起点自动捕获）。
        var finalOffset = ToOffset(targetValue);
        _visual.Offset = finalOffset;

        var animation = _visual.Compositor.CreateVector3DKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(Math.Max(1, tween.DurationMillis));
        animation.DelayTime = TimeSpan.FromMilliseconds(tween.DelayMillis);
        animation.InsertKeyFrame(1f, finalOffset, easing);
        _visual.StartAnimation("Offset", animation);

        try
        {
            // 与时钟执行器同构的起点锁定；续体回到调用方时钟的同步上下文。
            var startTimeNanos = await clock.WithFrameNanos(time => time, cancellationToken);

            var frame = 0;
            while (true)
            {
                var playTimeNanos = await clock.WithFrameNanos(
                    time => time - startTimeNanos,
                    cancellationToken);

                if (playTimeNanos >= durationNanos)
                {
                    floatAnimatable.SetFromDriver(targetValue, (AnimationVector1D)targetVector.NewVector());
                    return;
                }

                // 低频回写：隔帧同步一次（60Hz 源约 30Hz），只为逻辑读数，画面由组合层插值。
                if ((++frame & 1) == 1)
                {
                    floatAnimatable.SetFromDriver(
                        converter.ConvertFromVector(vectorized.GetValueFromNanos(
                            playTimeNanos, startVector, targetVector, startVelocity)),
                        vectorized.GetVelocityFromNanos(playTimeNanos, startVector, targetVector, startVelocity));
                }
            }
        }
        finally
        {
            _visual.StopAnimation("Offset");
        }
    }

    AvaloniaVector3D ToOffset(float value) => _orientation == ScrollOrientation.Vertical
        ? new AvaloniaVector3D(0, -value, 0)
        : new AvaloniaVector3D(-value, 0, 0);
}
