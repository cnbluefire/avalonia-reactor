using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>合成树对浮层锚节点的同步：锚节点自身照常渲染、向呈现器同步，节点离树时释放呈现；内容根在自己的弹窗树正常建视觉。</summary>
public sealed class PopupPresenterTreeTests
{
    static PopupPresenterTreeTests() => TestPlatform.Initialize();

    private sealed class FakePresenter : IPopupPresenter
    {
        public List<PopupAnchorModifierNode> Synced { get; } = new();
        public List<PopupAnchorModifierNode> Closed { get; } = new();
        public void SyncPopup(PopupAnchorModifierNode anchor) => Synced.Add(anchor);
        public void ClosePopup(PopupAnchorModifierNode anchor) => Closed.Add(anchor);
    }

    [Fact]
    public void Tree_Syncs_Presenter_For_Anchor_And_Releases_On_Removal()
    {
        var presenter = new FakePresenter();
        var anchorMod = new PopupAnchorModifierNode();
        anchorMod.ContentRoot.Add(new ContainerNode(new FixedSize(30, 10)));
        var anchorNode = new ContainerNode(new FixedSize(50, 20));
        anchorNode.Modifiers.Add(anchorMod);
        var root = new ContainerNode(new BoxLayout());
        root.Add(anchorNode);
        root.Measure(Constraints.Tight(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor, null, presenter);
        tree.SetRoot(root);
        tree.Update();

        Assert.Contains(anchorMod, presenter.Synced);
        var anchorVisual = Assert.Single(tree.RootVisual!.Children);
        Assert.Same(anchorNode, anchorVisual.Node);

        // 内容根在弹窗树（以它为根）正常建视觉、不被拦截同步。
        presenter.Synced.Clear();
        var popupTree = new CompositionNodeTree(TestComposition.Compositor, null, presenter);
        popupTree.SetRoot(anchorMod.ContentRoot);
        popupTree.Update();
        Assert.Empty(presenter.Synced);
        Assert.Single(popupTree.RootVisual!.Children);

        root.Children.RemoveAt(0);
        tree.Update();
        Assert.Contains(anchorMod, presenter.Closed);
    }
}
