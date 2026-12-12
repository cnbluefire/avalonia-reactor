using System;
using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 组件作用域契约：子组件状态写只重渲染该子组件子树（父不重渲染）；
/// 父状态写走整树重组合并顺带重新渲染子组件；参数随父重渲染流到子组件。
/// </summary>
public sealed class ComponentScopeTests
{
    [Fact]
    public void Child_State_Write_ReRenders_Only_Child_Subtree()
    {
        var child = new CountingChild();
        var parent = new CountingParent(child);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(parent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        Assert.Equal(1, parent.RenderCount);
        Assert.Equal(1, child.RenderCount);
        Assert.Contains("child=0", Texts(host.Root!));

        child.SetCount!(7);
        Assert.True(scheduler.HasPending);
        scheduler.RunFrame();

        Assert.Equal(1, parent.RenderCount);
        Assert.Equal(2, child.RenderCount);
        Assert.Contains("child=7", Texts(host.Root!));
        Assert.Contains("parent=0", Texts(host.Root!));
    }

    [Fact]
    public void Parent_State_Write_ReRenders_Both()
    {
        var child = new CountingChild();
        var parent = new CountingParent(child);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(parent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        parent.SetParent!(3);
        scheduler.RunFrame();

        Assert.Equal(2, parent.RenderCount);
        Assert.Equal(2, child.RenderCount);
        Assert.Contains("parent=3", Texts(host.Root!));
    }

    [Fact]
    public void Props_Flow_To_Child_On_Parent_ReRender()
    {
        var child = new PropsChild();
        var parent = new PropsParent(child);
        var scheduler = new ManualRecomposerScheduler();
        using var host = new ComponentEngine(parent, new FixedTextShaper(), scheduler: scheduler);

        host.Mount();
        Assert.Contains("props=0", Texts(host.Root!));

        parent.SetValue!(5);
        scheduler.RunFrame();

        Assert.Equal(2, child.RenderCount);
        Assert.Contains("props=5", Texts(host.Root!));
    }

    static List<string> Texts(Node node)
    {
        var texts = new List<string>();
        Collect(node, texts);
        return texts;
    }

    static void Collect(Node node, List<string> texts)
    {
        if (node is TextNode text)
            texts.Add(text.Text);

        foreach (var child in node.Children)
            Collect(child, texts);
    }

    private sealed record CountingChild : Element
    {
        public int RenderCount;

        public Action<int>? SetCount;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            RenderCount++;
            var (count, set) = ctx.UseState(0);
            SetCount = set;
            return new TextElement { Text = $"child={count}" };
        }
    }

    private sealed record CountingParent(CountingChild child) : Element
    {
        public int RenderCount;

        public Action<int>? SetParent;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            RenderCount++;
            var (label, set) = ctx.UseState(0);
            SetParent = set;
            return new ContainerElement
            {
                Children = new Element[]
                {
                    new TextElement { Text = $"parent={label}" },
                    child,
                },
            };
        }
    }

    private sealed record PropsChild : Element
    {
        public int RenderCount;
        public int Props;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            RenderCount++;
            return new TextElement { Text = $"props={Props}" };
        }
    }

    private sealed record PropsParent(PropsChild child) : Element
    {
        public Action<int>? SetValue;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (value, set) = ctx.UseState(0);
            SetValue = set;
            child.Props = value;
            return new ContainerElement
            {
                Children = new Element[] { child },
            };
        }
    }
}
