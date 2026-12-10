using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 合成引用契约（无视觉绑定侧）：未绑定时所有动画调用为无操作。
/// 已绑定行为（直达 CompositionVisual、挂载/卸载回调）由渲染层测试覆盖。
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
}
