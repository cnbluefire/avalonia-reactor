using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 合成引用令牌契约（无视觉绑定侧）：未绑定时未附件、解绑为无操作且不发出变化事件。
/// 已绑定行为（Mounted/Resized/Unmounted 载荷）由渲染层测试覆盖。
/// </summary>
public sealed class CompositionRefTests
{
    [Fact]
    public void Detached_Token_Is_Not_Attached_And_Unbind_Is_NoOp()
    {
        var changes = new List<CompositionRefChange>();
        var reference = new CompositionRef(changes.Add);

        Assert.False(reference.IsAttached);
        reference.UnbindVisual();

        Assert.False(reference.IsAttached);
        Assert.Empty(changes);
    }
}
