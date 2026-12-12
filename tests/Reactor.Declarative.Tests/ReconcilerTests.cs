using System;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

public sealed class ReconcilerTests
{
    private static TextElement Text(string value, string? key = null) =>
        new()
        {
            Text = value,
            Key = ElementKey.From(key),
        };

    private static ContainerElement Column(params Element[] children) =>
        new()
        {
            Layout = LayoutKind.Column,
            Children = children,
        };

    [Fact]
    public void Creates_Node_Tree()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var reconciler = new Reconciler(factory);

        var root = reconciler.Reconcile(null, Column(Text("a"), Text("b")));

        var container = Assert.IsType<ContainerNode>(root);
        Assert.Equal(2, container.Children.Count);
        Assert.Equal("a", Assert.IsType<TextNode>(container.Children[0]).Text);
        Assert.Equal("b", Assert.IsType<TextNode>(container.Children[1]).Text);
    }

    [Fact]
    public void Reuses_Node_When_Element_Shape_Is_Same()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var reconciler = new Reconciler(factory);
        var element = Column(Text("a"));

        var first = reconciler.Reconcile(null, element);
        var second = reconciler.Reconcile(first, element);

        Assert.Same(first, second);
        Assert.Same(first.Children[0], second.Children[0]);
    }

    [Fact]
    public void Updates_Text_In_Place()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var reconciler = new Reconciler(factory);
        var root = reconciler.Reconcile(null, Column(Text("a")));
        var textNode = Assert.IsType<TextNode>(root.Children[0]);

        reconciler.Reconcile(root, Column(Text("hello")));

        Assert.Same(textNode, root.Children[0]);
        Assert.Equal("hello", textNode.Text);
    }

    [Fact]
    public void Removes_Missing_Children()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var reconciler = new Reconciler(factory);
        var root = reconciler.Reconcile(null, Column(Text("a"), Text("b")));

        reconciler.Reconcile(root, Column(Text("a")));

        Assert.Single(root.Children);
        Assert.Equal("a", Assert.IsType<TextNode>(root.Children[0]).Text);
    }

    [Fact]
    public void Keyed_Reorder_Reuses_And_Moves_Nodes()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var reconciler = new Reconciler(factory);
        var initial = Column(Text("A", "a"), Text("B", "b"));

        var root = reconciler.Reconcile(null, initial);
        var a = root.Children[0];
        var b = root.Children[1];

        reconciler.Reconcile(root, Column(Text("B", "b"), Text("A", "a")));

        Assert.Same(b, root.Children[0]);
        Assert.Same(a, root.Children[1]);
    }

    [Fact]
    public void Keyed_Child_Is_Reused_When_Index_Changes()
    {
        var factory = new NodeFactory(new FixedTextShaper());
        var reconciler = new Reconciler(factory);
        var root = reconciler.Reconcile(null, Column(Text("A", "a"), Text("B", "b")));
        var b = root.Children[1];

        reconciler.Reconcile(root, Column(Text("X", "x"), Text("B", "b")));

        Assert.Same(b, root.Children[1]);
    }

    [Fact]
    public void ComponentEngine_Renders_And_Updates_State()
    {
        var component = new StateComponent();
        var host = new ComponentEngine(component, new FixedTextShaper());

        host.Mount();
        // 根为宿主包装节点，文本节点在其展开子层根处。
        Assert.Equal("0", Assert.IsType<TextNode>(host.Root!.Children[0]).Text);

        component.Set!.Invoke(5);

        Assert.Equal("5", Assert.IsType<TextNode>(host.Root!.Children[0]).Text);
    }

    [Fact]
    public void ComponentEngine_Reuses_Root_Node_Across_Renders()
    {
        var component = new StateComponent();
        var host = new ComponentEngine(component, new FixedTextShaper());

        host.Mount();
        var first = host.Root;
        component.Set!.Invoke(1);

        Assert.Same(first, host.Root);
    }

    [Fact]
    public void Modifier_Is_Applied_And_Reused_Across_Reconcile()
    {
        var reconciler = new Reconciler(new NodeFactory(new FixedTextShaper()));
        var element = new ContainerElement
        {
            Modifier = new BackgroundElement(Color.FromRgb(1, 2, 3)),
        };

        var node = reconciler.Reconcile(null, element);
        var background = Assert.IsType<Background>(Assert.Single(node.Modifiers));
        Assert.Equal(Color.FromRgb(1, 2, 3), background.Color);
        Assert.Same(node, background.Host);

        var sameNode = reconciler.Reconcile(
            node,
            element with { Modifier = new BackgroundElement(Color.FromRgb(4, 5, 6)) });

        Assert.Same(node, sameNode);
        Assert.Same(background, Assert.Single(sameNode.Modifiers));
        Assert.Equal(Color.FromRgb(4, 5, 6), background.Color);
    }

    [Fact]
    public void Focus_Modifiers_Are_Applied_To_Node()
    {
        var reconciler = new Reconciler(new NodeFactory(new FixedTextShaper()));
        var requester = new FocusRequester();
        var element = new ContainerElement
        {
            Modifier = Modifier.Empty
                .FocusRequester(requester)
                .FocusGroup()
                .FocusProperties(properties => properties.CanFocus = false),
        };

        var node = reconciler.Reconcile(null, element);

        var requesterNode = Assert.Single(node.Modifiers.OfType<FocusRequesterModifierNode>());
        Assert.Same(requester, requesterNode.Requester);
        Assert.Single(node.Modifiers.OfType<FocusGroupNode>());
        Assert.Single(node.Modifiers.OfType<FocusPropertiesModifierNode>());
    }

    [Fact]
    public void Exiting_Child_Is_Retained_And_Callback_Fired()
    {
        Node? exitingNode = null;
        var durationNanos = -1L;
        var calls = 0;
        var reconciler = new Reconciler(
            new NodeFactory(new FixedTextShaper()),
            onNodeExiting: (node, nanos) =>
            {
                exitingNode = node;
                durationNanos = nanos;
                calls++;
            });
        var spec = new TweenSpec<float>(250, easing: EasingFunctions.Linear);

        ContainerElement Panel() =>
            new()
            {
                Key = ElementKey.From("panel"),
                Modifier = new TransitionElement(Transition.Fade, spec),
                Children = new Element[] { Text("p") },
            };

        var root = reconciler.Reconcile(null, Column(Panel()));
        var panel = root.Children[0];

        reconciler.Reconcile(root, Column());

        Assert.Same(panel, Assert.Single(root.Children));
        Assert.Same(panel, exitingNode);
        Assert.Equal(1, calls);
        Assert.Equal(250_000_000L, durationNanos);
    }

    [Fact]
    public void Exiting_Child_Revival_Cancels_Exit()
    {
        var cancelled = 0;
        var reconciler = new Reconciler(
            new NodeFactory(new FixedTextShaper()),
            onNodeExiting: (_, _) => { },
            onNodeExitCancelled: _ => cancelled++);
        var spec = new TweenSpec<float>(250, easing: EasingFunctions.Linear);

        ContainerElement Panel() =>
            new()
            {
                Key = ElementKey.From("panel"),
                Modifier = new TransitionElement(Transition.Fade, spec),
                Children = new Element[] { Text("p") },
            };

        var root = reconciler.Reconcile(null, Column(Panel()));
        var panel = root.Children[0];

        reconciler.Reconcile(root, Column());
        reconciler.Reconcile(root, Column(Panel()));

        Assert.Same(panel, Assert.Single(root.Children));
        Assert.Equal(1, cancelled);
    }

    private sealed record StateComponent : Element
    {
        public Action<int>? Set;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (value, setValue) = ctx.UseState(0);
            Set = setValue;
            return new TextElement { Text = value.ToString() };
        }
    }
}
