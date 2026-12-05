using System.Numerics;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class CompositionNodeVisualTests
{
    static CompositionNodeVisualTests() => TestPlatform.Initialize();

    [Fact]
    public void Update_Creates_One_Visual_Per_Node_With_Size_And_Offset()
    {
        var (root, first, second) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var rootVisual = Assert.IsType<CompositionNodeVisual>(tree.RootVisual);
        Assert.Equal(100, rootVisual.Visual.Size.X, 3);
        Assert.Equal(50, rootVisual.Visual.Size.Y, 3);
        Assert.Equal(0, rootVisual.Visual.Offset.X, 3);
        Assert.Equal(0, rootVisual.Visual.Offset.Y, 3);

        Assert.Equal(2, rootVisual.Children.Count);
        var firstVisual = rootVisual.Children[0];
        var secondVisual = rootVisual.Children[1];

        Assert.Same(first, firstVisual.Node);
        Assert.Same(second, secondVisual.Node);

        Assert.Equal(20, firstVisual.Visual.Size.X, 3);
        Assert.Equal(10, firstVisual.Visual.Size.Y, 3);
        Assert.Equal(0, firstVisual.Visual.Offset.Y, 3);

        Assert.Equal(30, secondVisual.Visual.Size.X, 3);
        Assert.Equal(15, secondVisual.Visual.Size.Y, 3);
        Assert.Equal(10, secondVisual.Visual.Offset.Y, 3);
    }

    [Fact]
    public void Update_Reorders_Children_By_ZIndex()
    {
        var (root, first, second) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        first.ZIndex = 5;
        tree.Update();

        var rootVisual = tree.RootVisual!;
        Assert.Same(second, rootVisual.Children[0].Node);
        Assert.Same(first, rootVisual.Children[1].Node);
    }

    [Fact]
    public void Update_Reuses_Visuals_Across_Frames()
    {
        var (root, first, _) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var rootVisual = tree.RootVisual!;
        var firstVisual = rootVisual.Children[0];

        first.InvalidateDraw();
        tree.Update();

        Assert.Same(rootVisual, tree.RootVisual);
        Assert.Same(firstVisual, tree.RootVisual!.Children[0]);
    }

    [Fact]
    public void Update_Prunes_Removed_Children()
    {
        var (root, _, second) = BuildColumn();

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();
        Assert.Equal(2, tree.RootVisual!.Children.Count);

        root.Children.Remove(second);
        tree.Update();

        Assert.Single(tree.RootVisual!.Children);
        Assert.Single(tree.RootVisual!.Visual.Children);
    }

    [Fact]
    public void Update_Prunes_Child_But_Keeps_Overlay_Visual()
    {
        var (root, first, second) = BuildColumn();
        first.Modifiers.Add(new Border(Color.FromRgb(200, 200, 200)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var rootVisual = tree.RootVisual!;
        var firstVisual = rootVisual.Children[0];
        var overlay = firstVisual.OverlayVisual;
        Assert.NotNull(overlay);

        root.Children.Remove(second);
        tree.Update();

        Assert.Single(rootVisual.Children);
        Assert.Same(overlay, Assert.Single(firstVisual.Visual.Children));
    }

    [Fact]
    public void Update_Records_Self_Content_Only_When_Invalid()
    {
        var (root, first, _) = BuildColumn();
        var counter = new CountingModifier();
        first.Modifiers.Add(counter);

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        Assert.Equal(1, counter.DrawCount);
        Assert.True(first.IsSelfDrawValid);

        tree.Update();
        Assert.Equal(1, counter.DrawCount);

        first.InvalidateDraw();
        tree.Update();

        Assert.Equal(2, counter.DrawCount);
        Assert.True(first.IsSelfDrawValid);
    }

    [Fact]
    public void Update_Creates_Overlay_Visual_For_Post_Content_Draws()
    {
        var (root, first, second) = BuildColumn();
        first.Modifiers.Add(new Border(Color.FromRgb(200, 200, 200)));

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var firstVisual = tree.RootVisual!.Children[0];
        var secondVisual = tree.RootVisual!.Children[1];

        Assert.NotNull(firstVisual.OverlayVisual);
        Assert.Contains(firstVisual.OverlayVisual, firstVisual.Visual.Children);
        Assert.Equal(
            firstVisual.Visual.Children.Count - 1,
            firstVisual.Visual.Children.IndexOf(firstVisual.OverlayVisual!));

        // 没有内容后绘制的节点不应付出覆盖视觉的成本。
        Assert.Null(secondVisual.OverlayVisual);
    }

    [Fact]
    public void Update_Maps_Clip_Opacity_Visibility_And_Layer_Transform()
    {
        var (root, first, _) = BuildColumn();
        first.Modifiers.Add(new Clip());
        first.Modifiers.Add(new GraphicsLayer
        {
            Opacity = 0.5,
            Transform = Matrix3x2.CreateTranslation(3, 4),
        });
        first.Opacity = 0.5;

        var tree = new CompositionNodeTree(TestComposition.Compositor);
        tree.SetRoot(root);
        tree.Update();

        var visual = tree.RootVisual!.Children[0].Visual;
        Assert.True(visual.ClipToBounds);
        Assert.Equal(0.25, visual.Opacity, 3);
        Assert.True(visual.Visible);
        Assert.Equal(3, visual.Translation.X, 3);
        Assert.Equal(4, visual.Translation.Y, 3);

        first.IsVisible = false;
        tree.Update();
        Assert.False(visual.Visible);
    }

    private static (ContainerNode Root, ContainerNode First, ContainerNode Second) BuildColumn()
    {
        var first = new ContainerNode(new FixedSize(20, 10));
        var second = new ContainerNode(new FixedSize(30, 15));
        var root = new ContainerNode(new ColumnLayout());
        root.Add(first, second);

        root.Measure(Constraints.Tight(100, 50), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        return (root, first, second);
    }

    /// <summary>只统计本节点自身内容被重录的次数，不产生绘制指令。</summary>
    private sealed class CountingModifier : ModifierNode
    {
        public int DrawCount { get; private set; }

        public override void Draw(DrawScope scope, DrawNext next)
        {
            DrawCount++;
            next(scope);
        }
    }
}
