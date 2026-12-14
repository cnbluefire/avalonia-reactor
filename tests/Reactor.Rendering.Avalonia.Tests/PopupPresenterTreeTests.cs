using System.Collections.Generic;
using Reactor.Core;
using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>合成树对浮层锚节点的同步：锚节点自身照常渲染、向呈现器同步，节点离树时释放呈现；内容根在自己的弹窗树正常建视觉。</summary>
public sealed class PopupPresenterTreeTests
{
    static PopupPresenterTreeTests() => TestPlatform.Initialize();

    /// <summary>
    /// 入场滑向锁定：方向始终纵向（WinUI 所有浮层入场都是上下滑入）——面板中心在锚中心下方起始向上偏移、
    /// 上方起始向下偏移，量级 50；横向摆放（子菜单）同样按纵向中心关系判定。
    /// </summary>
    [Fact]
    public void VerticalSlideDelta_AlwaysVertical()
    {
        TestComposition.Run(() => {
        var anchor = new Rect(100, 100, 40, 20);
        // 下方菜单：起始向上 50 向下滑入。
        Assert.Equal(new Point(0, -50), PopupNode.VerticalSlideDeltaFor(new Rect(100, 120, 80, 60), anchor));
        // 上方菜单（翻面）：起始向下 50 向上滑入。
        Assert.Equal(new Point(0, 50), PopupNode.VerticalSlideDeltaFor(new Rect(100, 40, 80, 60), anchor));
        // 右方子菜单（顶边与锚顶对齐）：中心在锚中心下方 → 纵向向下滑入。
        Assert.Equal(new Point(0, -50), PopupNode.VerticalSlideDeltaFor(new Rect(140, 100, 80, 60), anchor));
        // 左方（翻面到左侧、顶边对齐）：同样纵向判定。
        Assert.Equal(new Point(0, -50), PopupNode.VerticalSlideDeltaFor(new Rect(20, 100, 80, 60), anchor));
        });
    }

    private sealed class FakePresenter : IPopupPresenter
    {
        public List<PopupAnchorModifierNode> Synced { get; } = new();
        public List<PopupAnchorModifierNode> Closed { get; } = new();
        public void SyncPopup(PopupAnchorModifierNode anchor) => Synced.Add(anchor);
        public void ClosePopup(PopupAnchorModifierNode anchor) => Closed.Add(anchor);
        public bool RequestDismissFromOutside(Point? hostPosition = null) => false;
        public bool RequestDismissDeepest() => false;
        public bool HasModalPopup => false;
        public bool HasHoverSuppressingPopup => false;
    }

    [Fact]
    public void Tree_Syncs_Presenter_For_Anchor_And_Releases_On_Removal()
    {
        TestComposition.Run(() => {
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
        // 首次排列前不绘制（新契约）：先量测+排列再同步。
        presenter.Synced.Clear();
        anchorMod.ContentRoot.Measure(Constraints.Loose(200, 200), new MeasureContext());
        anchorMod.ContentRoot.Place(Point.Zero, new PlacementContext());
        var popupTree = new CompositionNodeTree(TestComposition.Compositor, null, presenter);
        popupTree.SetRoot(anchorMod.ContentRoot);
        popupTree.Update();
        Assert.Empty(presenter.Synced);
        Assert.Single(popupTree.RootVisual!.Children);

        root.Children.RemoveAt(0);
        tree.Update();
        Assert.Contains(anchorMod, presenter.Closed);
        });
    }

    /// <summary>
    /// 通用同步契约：浮层同步是树更新的确定性阶段，不依赖脏标记传播——
    /// 干净子树（整树剪枝）时锚点仍须每趟同步（开闭/位置的权威同步点，见 CompositionNodeTree.Update）。
    /// </summary>
    [Fact]
    public void Tree_Syncs_Presenter_Even_When_Tree_Clean()
    {
        TestComposition.Run(() => {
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

        // 无任何变化再同步一趟：整树剪枝也不得吞掉浮层同步。
        presenter.Synced.Clear();
        tree.Update();
        Assert.Contains(anchorMod, presenter.Synced);
        });
    }

    /// <summary>锚点挂在树根上同样同步（根排除是遍历副产物，不是契约）。</summary>
    [Fact]
    public void Tree_Syncs_Presenter_For_Root_Anchor()
    {
        TestComposition.Run(() => {
        var presenter = new FakePresenter();
        var anchorMod = new PopupAnchorModifierNode();
        anchorMod.ContentRoot.Add(new ContainerNode(new FixedSize(30, 10)));
        var root = new ContainerNode(new FixedSize(50, 20));
        root.Modifiers.Add(anchorMod);
        root.Measure(Constraints.Tight(100, 100), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var tree = new CompositionNodeTree(TestComposition.Compositor, null, presenter);
        tree.SetRoot(root);
        tree.Update();

        Assert.Contains(anchorMod, presenter.Synced);
        });
    }
}
