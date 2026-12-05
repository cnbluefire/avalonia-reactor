using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class NodeMutatorTests
{
    [Fact]
    public void Add_And_Remove_Maintain_Parent()
    {
        var root = new ContainerNode();
        var child = new FixedNode(new Size(10, 10));
        var mutator = new NodeMutator();

        mutator.AddChild(root, child);

        Assert.Same(root, child.Parent);
        Assert.Same(child, Assert.Single(root.Children));

        mutator.RemoveChild(root, child);

        Assert.Null(child.Parent);
        Assert.Empty(root.Children);
    }

    [Fact]
    public void Move_Changes_Order()
    {
        var root = new ContainerNode();
        var a = new FixedNode(new Size(10, 10));
        var b = new FixedNode(new Size(10, 10));
        var c = new FixedNode(new Size(10, 10));
        var mutator = new NodeMutator();

        mutator.AddChild(root, a);
        mutator.AddChild(root, b);
        mutator.AddChild(root, c);
        mutator.MoveChild(root, c, 0);

        Assert.Same(c, root.Children[0]);
        Assert.Same(a, root.Children[1]);
        Assert.Same(b, root.Children[2]);
    }

    [Fact]
    public void Replace_Keeps_Index()
    {
        var root = new ContainerNode();
        var a = new FixedNode(new Size(10, 10));
        var b = new FixedNode(new Size(10, 10));
        var replacement = new FixedNode(new Size(20, 20));
        var mutator = new NodeMutator();

        mutator.AddChild(root, a);
        mutator.AddChild(root, b);
        mutator.ReplaceChild(root, a, replacement);

        Assert.Same(replacement, root.Children[0]);
        Assert.Same(root, replacement.Parent);
        Assert.Null(a.Parent);
    }

    [Fact]
    public void Property_Mutations_Invalidate_Draw()
    {
        var node = new FixedNode(new Size(10, 10));
        var mutator = new NodeMutator();

        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        node.Draw(new DrawList(), new DrawContext());
        Assert.True(node.IsDrawValid);

        mutator.SetZIndex(node, 2);

        Assert.False(node.IsDrawValid);
        Assert.Equal(2, node.ZIndex);
    }

    [Fact]
    public void Opacity_Is_Clamped()
    {
        var node = new FixedNode(new Size(10, 10));
        var mutator = new NodeMutator();

        mutator.SetOpacity(node, 2);

        Assert.Equal(1, node.Opacity);
    }
}
