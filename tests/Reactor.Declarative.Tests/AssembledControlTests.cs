using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 自组装控件契约：控件经组件 + 通用标记元素进树（工厂无控件专属分支）；
/// 父重渲染后组装根节点被复用（状态不重置），自持子层不被协调器删改。
/// </summary>
public sealed class AssembledControlTests
{
    [Fact]
    public void Toggle_Assembly_Root_Is_Reused_Across_Renders()
    {
        var toggle = new ToggleComponent();
        var hostComponent = new ToggleHost(toggle);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(hostComponent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        var before = AssemblyRootOf(host.Root!);
        Assert.False(ToggleControl.StateOf((ContainerNode)before).Checked);

        hostComponent.SetChecked!(true);
        scheduler.RunFrame();

        var after = AssemblyRootOf(host.Root!);
        Assert.Same(before, after);
        Assert.True(ToggleControl.StateOf((ContainerNode)after).Checked);
    }

    [Fact]
    public void Progress_Self_Owned_Children_Survive_ReRender()
    {
        var progress = new ProgressComponent();
        var hostComponent = new ProgressHost(progress);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(hostComponent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        var before = AssemblyRootOf(host.Root!);

        hostComponent.SetTick!(1);
        scheduler.RunFrame();

        var after = AssemblyRootOf(host.Root!);
        Assert.Same(before, after);
        // 不确定型前景弧子层是组装自持的：重渲染后仍在（协调器不得按元素树删改）。
        Assert.Single(after.Children);
        Assert.True(ProgressControl.StateOf((ContainerNode)after).IsIndeterminate);
    }

    static Node AssemblyRootOf(Node? root)
    {
        // 根组件输出即控件元素：根节点是组件包装节点，组装根是其唯一子节点。
        Assert.NotNull(root);
        Assert.Single(root!.Children);
        return root.Children[0];
    }

    private sealed class ToggleHost(ToggleComponent toggle) : Component
    {
        public Action<bool>? SetChecked;

        public override Element Render()
        {
            var (value, set) = UseState(false);
            SetChecked = set;
            return new ComponentElement<ToggleProps>(
                toggle, new ToggleProps(ToggleKind.Switch, value, false, true, null));
        }
    }

    private sealed class ProgressHost(ProgressComponent progress) : Component
    {
        public Action<int>? SetTick;

        public override Element Render()
        {
            var (tick, set) = UseState(0);
            SetTick = set;
            _ = tick;
            return new ComponentElement<ProgressProps>(
                progress, new ProgressProps(ProgressKind.Circular, null));
        }
    }
}
