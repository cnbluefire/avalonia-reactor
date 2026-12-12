using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

public sealed class TransitionEngineTests
{
    [Fact]
    public async Task Exiting_Node_Is_Removed_After_Spec_Duration()
    {
        var clock = new ManualFrameClock();
        var component = new PanelComponent();
        var engine = new ComponentEngine(component, new FixedTextShaper(), frameClock: clock);

        engine.Mount();
        var root = engine.Root!.Children[0];
        var panel = root.Children[1];

        component.SetShow!(false);

        // 协调同一拍内节点仍在树上：离场保留等播完才摘除。
        Assert.Same(panel, root.Children[1]);

        await AdvanceClockUntil(clock, () => root.Children.IndexOf(panel) < 0);

        Assert.Single(root.Children);
        engine.Dispose();
    }

    [Fact]
    public async Task Exiting_Node_Revived_Before_Duration_Is_Kept()
    {
        var clock = new ManualFrameClock();
        var component = new PanelComponent();
        var engine = new ComponentEngine(component, new FixedTextShaper(), frameClock: clock);

        engine.Mount();
        var root = engine.Root!.Children[0];
        var panel = root.Children[1];

        component.SetShow!(false);
        component.SetShow!(true);

        for (var i = 0; i < 50; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }

        Assert.Equal(2, root.Children.Count);
        Assert.Same(panel, root.Children[1]);
        engine.Dispose();
    }

    private static async Task AdvanceClockUntil(ManualFrameClock clock, Func<bool> isDone)
    {
        for (var i = 0; i < 200 && !isDone(); i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }
    }

    private sealed record PanelComponent : Element
    {
        private static readonly TweenSpec<float> Spec = new(200, easing: EasingFunctions.Linear);

        public Action<bool>? SetShow;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (show, setShow) = ctx.UseState(true);
            SetShow = setShow;

            var children = new List<Element>
            {
                new TextElement { Text = "anchor" },
            };
            if (show)
            {
                children.Add(new ContainerElement
                {
                    Key = ElementKey.From("panel"),
                    Modifier = new TransitionElement(Transition.Fade, Spec),
                    Children = new Element[] { new TextElement { Text = "panel" } },
                });
            }

            return new ContainerElement
            {
                Layout = LayoutKind.Column,
                Children = children,
            };
        }
    }
}
