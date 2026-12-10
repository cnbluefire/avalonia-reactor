using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 合成引用令牌契约（无视觉绑定侧）：未绑定时未附件、解绑为无操作且不触发回调。
/// 已绑定行为（挂载/卸载回调拿到原始 CompositionVisual）由渲染层测试覆盖。
/// </summary>
public sealed class CompositionRefTests
{
    [Fact]
    public void Detached_Token_Is_Not_Attached_And_Unbind_Is_NoOp()
    {
        var mounts = 0;
        var unmounts = 0;
        var reference = new CompositionRef(_ => mounts++, _ => unmounts++);

        Assert.False(reference.IsAttached);
        reference.UnbindVisual();

        Assert.False(reference.IsAttached);
        Assert.Equal(0, mounts);
        Assert.Equal(0, unmounts);
    }
}
