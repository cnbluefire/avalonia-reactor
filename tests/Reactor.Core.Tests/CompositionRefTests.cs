using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 合成引用契约：未绑定时调用为无操作；绑定后动画/停播/写值原样转发到目标；
/// 无限旋转快捷入口生成 0→360° 的无限重复规格。目标用内部测试替身记录调用。
/// </summary>
public sealed class CompositionRefTests
{
    [Fact]
    public void Detached_Calls_Are_NoOps()
    {
        var reference = new CompositionRef();

        Assert.False(reference.IsAttached);
        reference.StartInfiniteRotation();
        reference.StartAnimation("Opacity", new[] { new CompositionKeyframe(0f, 0f) });
        reference.StopAnimation("Opacity");
        reference.StopAllAnimations();
        reference.SetProperty("Opacity", 1f);
    }

    [Fact]
    public void StartInfiniteRotation_Forwards_Rotation_Keyframes_And_Infinite_Spec()
    {
        var target = new RecordingCompositionTarget();
        var reference = new CompositionRef { Target = target };

        reference.StartInfiniteRotation(1500);

        var start = Assert.Single(target.ScalarStarts);
        Assert.Equal("RotationAngle", start.Property);
        Assert.Equal(2, start.Keyframes.Count);
        Assert.Equal(0f, start.Keyframes[0].Offset);
        Assert.Equal(0f, start.Keyframes[0].Value);
        Assert.Equal(1f, start.Keyframes[1].Offset);
        Assert.Equal(360f, start.Keyframes[1].Value);

        var spec = Assert.IsType<InfiniteRepeatableSpec<float>>(start.Spec);
        Assert.Equal(RepeatMode.Restart, spec.RepeatMode);
        var tween = Assert.IsType<TweenSpec<float>>(spec.Animation);
        Assert.Equal(1500, tween.DurationMillis);
    }

    [Fact]
    public void Start_Stop_And_SetProperty_Forward_To_Target()
    {
        var target = new RecordingCompositionTarget();
        var reference = new CompositionRef { Target = target };
        var frames = new[] { new CompositionKeyframe(0f, 0f), new CompositionKeyframe(1f, 1f) };

        reference.StartAnimation("Opacity", frames);
        reference.StopAnimation("Opacity");
        reference.SetProperty("RotationAngle", 45f);

        Assert.Equal(frames, Assert.Single(target.ScalarStarts).Keyframes);
        Assert.Equal(new[] { "Opacity" }, target.Stopped);
        Assert.Equal(("RotationAngle", 45f), Assert.Single(target.SetProperties));
    }
}

/// <summary>记录调用的合成目标替身（供进度环等状态对象测试共用）。</summary>
internal sealed class RecordingCompositionTarget : ICompositionTarget
{
    public List<(string Property, IReadOnlyList<CompositionKeyframe> Keyframes, AnimationSpec<float>? Spec)> ScalarStarts { get; } = new();

    public List<(string Property, IReadOnlyList<CompositionVectorKeyframe> Keyframes, AnimationSpec<float>? Spec)> VectorStarts { get; } = new();

    public List<string> Stopped { get; } = new();

    public List<(string Property, float Value)> SetProperties { get; } = new();

    public int StopAllCount { get; private set; }

    public void StartAnimation(string property, IReadOnlyList<CompositionKeyframe> keyframes, AnimationSpec<float>? spec = null) =>
        ScalarStarts.Add((property, keyframes, spec));

    public void StartVectorAnimation(string property, IReadOnlyList<CompositionVectorKeyframe> keyframes, AnimationSpec<float>? spec = null) =>
        VectorStarts.Add((property, keyframes, spec));

    public void StopAnimation(string property) => Stopped.Add(property);

    public void StopAllAnimations() => StopAllCount++;

    public void SetProperty(string property, float value) => SetProperties.Add((property, value));
}
