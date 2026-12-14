using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition.Animations;
using AvaloniaVector = Avalonia.Vector;
using AvaloniaVector3D = Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 过渡/图层动画作用目标的最小视觉面：只暴露绑定器会写的基本属性与“起播”入口，
/// 不暴露组合视觉的父子容器、裁剪、绘制处理器等结构面。
///
/// 真实现包一层 Avalonia <c>CompositionVisual</c>；
/// 测试替身只需记录值的写入与嵌套关系（结构镜像），不需要任何位置运算——
/// 布局与命中在 Core 独立完成，视觉树只是下发属性的末端。
/// </summary>
internal interface IAnimatedVisual
{
    AvaloniaVector Size { get; set; }

    float Opacity { get; set; }

    AvaloniaVector3D Translation { get; set; }

    AvaloniaVector3D Scale { get; set; }

    float RotationAngle { get; set; }

    AvaloniaVector3D CenterPoint { get; set; }

    AvaloniaVector AnchorPoint { get; set; }

    void StartAnimation(string property, IVisualAnimation animation);

    void StopAnimation(string property);
}

/// <summary>
/// 一次组合关键帧动画的最小面：配置项 + 关键帧写入。
/// 真实现转交给 Avalonia 关键帧动画；替身记录成可断言的计划。
/// </summary>
internal interface IVisualAnimation
{
    TimeSpan Duration { set; }

    TimeSpan DelayTime { set; }

    AnimationDelayBehavior DelayBehavior { set; }

    AnimationIterationBehavior IterationBehavior { set; }

    int IterationCount { set; }

    PlaybackDirection Direction { set; }

    void InsertKeyFrame(float progress, float value, IEasing? easing);

    void InsertKeyFrame(float progress, AvaloniaVector3D value, IEasing? easing);
}

/// <summary>动画对象工厂：真实现用 Avalonia <c>Compositor</c>，替身直接发记录对象。</summary>
internal interface IVisualAnimationFactory
{
    IVisualAnimation CreateScalar();

    IVisualAnimation CreateVector3D();
}
