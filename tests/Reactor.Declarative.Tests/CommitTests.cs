using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

public sealed class CommitTests
{
    private static TextElement Text(string value) => new() { Text = value };

    private static ContainerElement Column(params Element[] children) => new()
    {
        Layout = LayoutKind.Column,
        Children = children,
    };

    [Fact]
    public void Commit_Applies_Immediately_And_Tracks_Touched_Nodes()
    {
        var parent = new ContainerNode();
        var child = new TextNode(new FixedTextShaper(), "a", TextStyle.Default);
        var commit = new Commit();

        commit.AddChild(parent, child);

        Assert.Same(child, Assert.Single(parent.Children));
        Assert.Equal(1, commit.Count);
        Assert.True(commit.IsDirty);
        Assert.Contains(parent, commit.TouchedNodes);
        Assert.Contains(child, commit.TouchedNodes);
    }

    [Fact]
    public void Commit_Ignores_Unchanged_Properties()
    {
        var node = new TextNode(new FixedTextShaper(), "a", TextStyle.Default);
        var commit = new Commit();

        commit.SetOpacity(node, 2);

        Assert.False(commit.IsDirty);
        Assert.Equal(0, commit.Count);

        commit.SetOpacity(node, 0.5);

        Assert.True(commit.IsDirty);
        Assert.Equal(1, commit.Count);
    }

    [Fact]
    public void Reconciler_Records_Structural_Changes_Into_Commit()
    {
        var recycler = new Reconciler(new NodeFactory(new FixedTextShaper()));
        var root = recycler.Reconcile(null, Column(Text("a")));

        var added = new Commit();
        recycler.Reconcile(root, Column(Text("a"), Text("b")), added);

        Assert.Equal(2, root.Children.Count);
        Assert.True(added.IsDirty);
        Assert.Contains(root.Children[1], added.TouchedNodes);
    }

    [Fact]
    public void ComponentEngine_Raises_Committed_With_Change_Set()
    {
        var component = new StateComponent();
        var host = new ComponentEngine(component, new FixedTextShaper());

        Commit? raised = null;
        host.Committed += commit => raised = commit;

        host.Mount();

        Assert.NotNull(raised);
        Assert.Same(host.LastCommit, raised);
    }

    private sealed record StateComponent : Element
    {
        public System.Action<int>? Set;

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
