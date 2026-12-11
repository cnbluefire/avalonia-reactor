using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>合成树对浮层宿主占位的拦截：内容不在宿主树建视觉、向呈现器同步，宿主离树时释放呈现；内容根在自己的弹窗树正常建视觉。</summary>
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
        var (host, popupRoot) = PopupNode.CreatePair();
        popupRoot.Add(new ContainerNode(new FixedSize(30, 10)));
        var root = new ContainerNode(new BoxLayout());
        root.Add(host);
        root.Measure(Constraints.Tight(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor, null, presenter);
        tree.SetRoot(root);
        tree.Update();

        Assert.Contains(host, presenter.Synced);
        var popupVisual = Assert.Single(tree.RootVisual!.Children);
        Assert.Same(host, popupVisual.Node);
        Assert.Empty(popupVisual.Children);

        // 内容根在弹窗树（以它为根）正常建视觉、不被拦截同步。
        presenter.Synced.Clear();
        var popupTree = new CompositionNodeTree(TestComposition.Compositor, null, presenter);
        popupTree.SetRoot(popupRoot);
        popupTree.Update();
        Assert.Empty(presenter.Synced);
        Assert.Single(popupTree.RootVisual!.Children);

        root.Children.RemoveAt(0);
        tree.Update();
        Assert.Contains(host, presenter.Closed);
    }
}
