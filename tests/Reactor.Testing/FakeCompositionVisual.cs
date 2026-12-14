using System;
using System.Collections.Generic;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Rendering.Composition.Animations;
using Reactor.Core;
using Reactor.Rendering.Avalonia;
using AvaloniaVector = Avalonia.Vector;
using AvaloniaVector3D = Avalonia.Vector3D;

namespace Reactor.Testing;

/// <summary>
/// 假组合视觉树：严格镜像“一个 Node 一个视觉、子节点按结构嵌套”。
///
/// 只记录**我们向 composition 发出的请求**（属性写入、动画起播/停播、规格），
/// 不回读组合状态——动画在 server 侧推进，client 侧属性不保证回写，
/// 断言“播完后的视觉值”会测到假象。布局与命中同样由 Core 独立计算，视觉层不做位置运算。
/// </summary>
internal sealed class FakeVisual : IAnimatedVisual
{
    private readonly List<FakeVisual> _children = new();

    public IReadOnlyList<FakeVisual> Children => _children;

    /// <summary>按发生顺序记录的全部组合请求（属性写入 / 动画起播 / 停播）。</summary>
    public List<FakeVisualRequest> Requests { get; } = new();

    public AvaloniaVector Size { get; set; }

    public float Opacity
    {
        get => field;
        set
        {
            field = value;
            Record(nameof(Opacity), value);
        }
    } = 1f;

    public AvaloniaVector3D Translation
    {
        get => field;
        set
        {
            field = value;
            Record(nameof(Translation), value);
        }
    }

    public AvaloniaVector3D Scale
    {
        get => field;
        set
        {
            field = value;
            Record(nameof(Scale), value);
        }
    } = new(1, 1, 1);

    public float RotationAngle
    {
        get => field;
        set
        {
            field = value;
            Record(nameof(RotationAngle), value);
        }
    }

    public AvaloniaVector3D CenterPoint
    {
        get => field;
        set
        {
            field = value;
            Record(nameof(CenterPoint), value);
        }
    }

    public AvaloniaVector AnchorPoint
    {
        get => field;
        set
        {
            field = value;
            Record(nameof(AnchorPoint), value);
        }
    }

    public void AddChild(FakeVisual child) => _children.Add(child);

    public void StartAnimation(string property, IVisualAnimation animation)
    {
        if (animation is not FakeVisualAnimation fake)
            throw new ArgumentException($"动画对象不是假实现：{animation.GetType().Name}", nameof(animation));

        Requests.Add(new FakeVisualRequest(FakeVisualRequestKind.StartAnimation, property, fake));
    }

    public void StopAnimation(string property) =>
        Requests.Add(new FakeVisualRequest(FakeVisualRequestKind.StopAnimation, property, null));

    /// <summary>某属性最后一次起播的动画（没有则为 null）。</summary>
    public FakeVisualAnimation? LastAnimation(string property)
    {
        for (var i = Requests.Count - 1; i >= 0; i--)
        {
            if (Requests[i].Kind == FakeVisualRequestKind.StartAnimation && Requests[i].Property == property)
                return Requests[i].Animation;
        }

        return null;
    }

    /// <summary>某属性最后一次写入的请求（没有则为 null）。</summary>
    public FakeVisualRequest? LastWrite(string property)
    {
        for (var i = Requests.Count - 1; i >= 0; i--)
        {
            if (Requests[i].Kind == FakeVisualRequestKind.SetProperty && Requests[i].Property == property)
                return Requests[i];
        }

        return null;
    }

    private void Record(string property, object value) =>
        Requests.Add(new FakeVisualRequest(FakeVisualRequestKind.SetProperty, property, null, value));

    /// <summary>
    /// 按 Core 节点树建同构假视觉树（只镜像嵌套，不复制位置）。
    ///
    /// 边界：<c>CompositionRef</c> 的回调对象保持真实 <c>CompositionVisual</c>（见 CompositionRef 契约），
    /// 假树不代理它；该路径仍由真实合成器测试覆盖，本替身不做假装。
    /// </summary>
    public static FakeVisual FromNode(Node node)
    {
        var visual = new FakeVisual
        {
            Size = new AvaloniaVector(node.Size.Width, node.Size.Height),
        };

        foreach (var child in node.Children)
            visual.AddChild(FromNode(child));

        return visual;
    }
}

internal enum FakeVisualRequestKind
{
    SetProperty,
    StartAnimation,
    StopAnimation,
}

/// <summary>一条组合请求。属性写入的值为 <see cref="Value"/>；动画请求的规格在 <see cref="Animation"/>。</summary>
internal readonly record struct FakeVisualRequest(
    FakeVisualRequestKind Kind,
    string Property,
    FakeVisualAnimation? Animation,
    object? Value = null);

/// <summary>假动画对象：记录配置项与关键帧（请求载荷），不代表组合实际推进结果。</summary>
internal sealed class FakeVisualAnimation : IVisualAnimation
{
    public FakeVisualAnimation(bool isVector) => IsVector = isVector;

    public bool IsVector { get; }

    public TimeSpan Duration { get; set; }

    public TimeSpan DelayTime { get; set; }

    public AnimationDelayBehavior DelayBehavior { get; set; }

    public AnimationIterationBehavior IterationBehavior { get; set; }

    public int IterationCount { get; set; } = 1;

    public PlaybackDirection Direction { get; set; }

    public List<FakeKeyFrame> KeyFrames { get; } = new();

    public void InsertKeyFrame(float progress, float value, IEasing? easing) =>
        KeyFrames.Add(new FakeKeyFrame(progress, value, default, easing));

    public void InsertKeyFrame(float progress, AvaloniaVector3D value, IEasing? easing) =>
        KeyFrames.Add(new FakeKeyFrame(progress, 0, value, easing));
}

internal readonly record struct FakeKeyFrame(
    float Progress,
    float Scalar,
    AvaloniaVector3D Vector,
    IEasing? Easing);

/// <summary>假动画工厂：每次创建返回可记录的动画对象（测试从请求里取出断言）。</summary>
internal sealed class FakeVisualAnimationFactory : IVisualAnimationFactory
{
    public int ScalarCount { get; private set; }

    public int VectorCount { get; private set; }

    public IVisualAnimation CreateScalar()
    {
        ScalarCount++;
        return new FakeVisualAnimation(isVector: false);
    }

    public IVisualAnimation CreateVector3D()
    {
        VectorCount++;
        return new FakeVisualAnimation(isVector: true);
    }
}
