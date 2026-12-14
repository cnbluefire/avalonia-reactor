using System;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using AvaloniaVector = Avalonia.Vector;
using AvaloniaVector3D = Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// <see cref="IAnimatedVisual"/> 的 Avalonia 实现：直接透传到承载节点的 <see cref="CompositionVisual"/>。
/// 组合对象只在这里出现，绑定器因此不依赖真实合成器。
/// </summary>
internal sealed class AvaloniaAnimatedVisual : IAnimatedVisual
{
    private readonly CompositionVisual _visual;

    public AvaloniaAnimatedVisual(CompositionVisual visual) =>
        _visual = visual ?? throw new ArgumentNullException(nameof(visual));

    public AvaloniaVector Size
    {
        get => _visual.Size;
        set => _visual.Size = value;
    }

    public float Opacity
    {
        get => _visual.Opacity;
        set => _visual.Opacity = value;
    }

    public AvaloniaVector3D Translation
    {
        get => _visual.Translation;
        set => _visual.Translation = value;
    }

    public AvaloniaVector3D Scale
    {
        get => _visual.Scale;
        set => _visual.Scale = value;
    }

    public float RotationAngle
    {
        get => _visual.RotationAngle;
        set => _visual.RotationAngle = value;
    }

    public AvaloniaVector3D CenterPoint
    {
        get => _visual.CenterPoint;
        set => _visual.CenterPoint = value;
    }

    public AvaloniaVector AnchorPoint
    {
        get => _visual.AnchorPoint;
        set => _visual.AnchorPoint = value;
    }

    public void StartAnimation(string property, IVisualAnimation animation)
    {
        if (animation is not AvaloniaVisualAnimation adapter)
            throw new ArgumentException($"动画对象不是 Avalonia 实现：{animation.GetType().Name}", nameof(animation));

        _visual.StartAnimation(property, adapter.Animation);
    }

    public void StopAnimation(string property) => _visual.StopAnimation(property);
}

/// <summary><see cref="IVisualAnimation"/> 的 Avalonia 实现：包一层关键帧动画。</summary>
internal sealed class AvaloniaVisualAnimation : IVisualAnimation
{
    public AvaloniaVisualAnimation(KeyFrameAnimation animation) =>
        Animation = animation ?? throw new ArgumentNullException(nameof(animation));

    internal KeyFrameAnimation Animation { get; }

    public TimeSpan Duration
    {
        set => Animation.Duration = value;
    }

    public TimeSpan DelayTime
    {
        set => Animation.DelayTime = value;
    }

    public AnimationDelayBehavior DelayBehavior
    {
        set => Animation.DelayBehavior = value;
    }

    public AnimationIterationBehavior IterationBehavior
    {
        set => Animation.IterationBehavior = value;
    }

    public int IterationCount
    {
        set => Animation.IterationCount = value;
    }

    public PlaybackDirection Direction
    {
        set => Animation.Direction = value;
    }

    public void InsertKeyFrame(float progress, float value, IEasing? easing)
    {
        if (Animation is not ScalarKeyFrameAnimation scalar)
            throw new InvalidOperationException("标量关键帧写进了向量动画。");

        scalar.InsertKeyFrame(progress, value, easing!);
    }

    public void InsertKeyFrame(float progress, AvaloniaVector3D value, IEasing? easing)
    {
        if (Animation is not Vector3DKeyFrameAnimation vector)
            throw new InvalidOperationException("向量关键帧写进了标量动画。");

        vector.InsertKeyFrame(progress, value, easing!);
    }
}

/// <summary><see cref="IVisualAnimationFactory"/> 的 Avalonia 实现。</summary>
internal sealed class AvaloniaVisualAnimationFactory : IVisualAnimationFactory
{
    private readonly Compositor _compositor;

    public AvaloniaVisualAnimationFactory(Compositor compositor) =>
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));

    public IVisualAnimation CreateScalar() =>
        new AvaloniaVisualAnimation(_compositor.CreateScalarKeyFrameAnimation());

    public IVisualAnimation CreateVector3D() =>
        new AvaloniaVisualAnimation(_compositor.CreateVector3DKeyFrameAnimation());
}
