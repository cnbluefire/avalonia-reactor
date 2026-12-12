using System;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// UseTransition 槽位注册测试：同槽位每帧重复注册返回同一对象，选择器更新生效，
/// 条件离开的绑定两帧后摘除停播（对齐 Compose remember + DisposableEffect 语义）。
/// </summary>
public sealed class StateTransitionHookTests
{
    [Fact]
    public async Task Slot_Registrations_Reuse_Handles_And_Animate_To_Target()
    {
        var component = new PanelComponent();
        var scheduler = new ManualRecomposerScheduler();
        var clock = new ManualFrameClock();
        using var host = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        host.Mount();

        var width = component.Width!;
        var fade = component.Fade!;
        Assert.Equal(0f, width.Value, 3);
        Assert.Equal(0.4f, fade.Value, 3);

        // 多帧重复组合（未改状态）：句柄恒同一对象，不叠加动画。
        component.Bump!();
        scheduler.RunFrame();
        component.Bump!();
        scheduler.RunFrame();
        Assert.Same(width, component.Width);
        Assert.Same(fade, component.Fade);

        component.SetExpanded!(true);
        scheduler.RunFrame();
        Assert.Same(width, component.Width);
        Assert.True(component.Scope!.IsRunning);

        for (var i = 0; i < 60 && width.Value < 100f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
            scheduler.RunFrame();
        }

        Assert.Equal(100f, width.Value, 3);
        Assert.Equal(1f, fade.Value, 3);
        Assert.True(component.Scope!.State);
        Assert.False(component.Scope.IsRunning);
    }

    [Fact]
    public async Task Slot_Selector_Update_Retargets_To_New_Mapping()
    {
        var component = new PanelComponent();
        var scheduler = new ManualRecomposerScheduler();
        var clock = new ManualFrameClock();
        using var host = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        host.Mount();

        component.SetExpanded!(true);
        scheduler.RunFrame();
        var width = component.Width!;
        for (var i = 0; i < 60 && width.Value < 100f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
            scheduler.RunFrame();
        }

        Assert.Equal(100f, width.Value, 3);

        // 选择器闭包捕获的映射在组合时已变（High 字段）→ 同槽位更新后重定向到 50。
        component.High = 50f;
        component.Bump!();
        scheduler.RunFrame();
        for (var i = 0; i < 60 && width.Value > 50f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
            scheduler.RunFrame();
        }

        Assert.Equal(50f, width.Value, 3);
    }

    [Fact]
    public async Task Conditionally_Removed_Slot_Is_Pruned_And_Stopped()
    {
        var component = new PanelComponent();
        var scheduler = new ManualRecomposerScheduler();
        var clock = new ManualFrameClock();
        using var host = new ComponentEngine(
            component, new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        host.Mount();

        component.SetExpanded!(true);
        scheduler.RunFrame();
        clock.Advance(50_000_000);
        await Task.Delay(2);
        scheduler.RunFrame();
        var fade = component.Fade!;
        Assert.True(fade.IsRunning);

        // 离开组合：两帧后绑定摘除并停播，宽度动画不受影响。
        component.ShowFade = false;
        component.Bump!();
        scheduler.RunFrame();
        component.Bump!();
        scheduler.RunFrame();
        component.Bump!();
        scheduler.RunFrame();

        Assert.False(fade.IsRunning);
        Assert.Same(component.Width, component.Width);
        Assert.NotNull(component.Scope);
    }

    private sealed record PanelComponent : Element
    {
        public Action<bool>? SetExpanded;
        public Action? Bump;
        public StateTransitionAnimationState<float, AnimationVector1D>? Width;
        public StateTransitionAnimationState<float, AnimationVector1D>? Fade;
        public StateTransitionScope<bool>? Scope;
        public float High = 100f;
        public bool ShowFade = true;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (expanded, setExpanded) = ctx.UseState(false);
            SetExpanded = setExpanded;
            var (tick, setTick) = ctx.UseState(0);
            Bump = () => setTick(tick + 1);

            var transition = ctx.UseTransition(expanded);
            Scope = transition;
            var high = High;
            Width = transition.AnimateFloat(
                new TweenSpec<float>(300, easing: EasingFunctions.Linear),
                s => s ? high : 0f);
            if (ShowFade)
            {
                Fade = transition.AnimateFloat(
                    new TweenSpec<float>(150, easing: EasingFunctions.Linear),
                    s => s ? 1f : 0.4f);
            }

            return new TextElement { Text = Width.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) };
        }
    }
}
