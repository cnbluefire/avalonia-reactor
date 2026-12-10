using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>合成树对浮层节点的拦截：子树不建视觉、同步呈现器，节点离树时释放呈现。</summary>
public sealed class PopupPresenterTreeTests
{
    static PopupPresenterTreeTests() => TestPlatform.Initialize();

    private sealed class FakePresenter : IPopupPresenter
    {
        public List<PopupNode> Synced { get; } = new();
        public List<PopupNode> Closed { get; } = new();
        public void SyncPopup(PopupNode popup) => Synced.Add(popup);
        public void ClosePopup(PopupNode popup) => Closed.Add(popup);
    }

    [Fact]
    public void Tree_Skips_Popup_Subtree_And_Syncs_Presenter()
    {
        var presenter = new FakePresenter();
        var popup = new PopupNode();
        popup.Add(new ContainerNode(new FixedSize(30, 10)));
        var root = new ContainerNode(new BoxLayout());
        root.Add(popup);
        root.Measure(Constraints.Tight(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor, null, presenter);
        tree.SetRoot(root);
        tree.Update();

        Assert.Same(presenter, popup.Presenter);
        Assert.Contains(popup, presenter.Synced);
        var popupVisual = Assert.Single(tree.RootVisual!.Children);
        Assert.Same(popup, popupVisual.Node);
        Assert.Empty(popupVisual.Children);

        root.Children.RemoveAt(0);
        tree.Update();
        Assert.Contains(popup, presenter.Closed);
    }
}
