using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class SemanticsTests
{
    private static readonly AvaloniaTextShaper Shaper = new FixedTextShaper();

    [Fact]
    public void Unmerged_Tree_Skips_Layout_Nodes_Without_Semantics()
    {
        var text = new TextNode(Shaper, "Hello", TextStyle.Default);
        var wrapper = new ContainerNode(new BoxLayout());
        wrapper.Add(text);

        var root = new ContainerNode(new BoxLayout());
        root.Add(wrapper);
        Layout(root);

        var owner = new SemanticsOwner(root);

        // 根节点始终存在；没有语义的 wrapper 被跳过，文本直接挂到根下。
        Assert.Same(root, owner.UnmergedRoot.LayoutNode);
        var child = Assert.Single(owner.UnmergedRoot.Children);
        Assert.Same(text, child.LayoutNode);
        Assert.Same(owner.UnmergedRoot, child.Parent);
    }

    [Fact]
    public void MergeDescendants_Absorbs_Children_Into_One_Leaf()
    {
        var text = new TextNode(Shaper, "OK", TextStyle.Default);
        var button = new ContainerNode(new BoxLayout());
        button.Add(text);
        button.Modifiers.Add(new Semantics
        {
            Role = SemanticsRole.Button,
            Name = "Confirm",
            MergeDescendants = true,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(button);
        Layout(root);

        var owner = new SemanticsOwner(root);

        var merged = Assert.Single(owner.Root.Children);
        Assert.Same(button, merged.LayoutNode);
        Assert.Empty(merged.Children);

        Assert.True(merged.Config.TryGet(SemanticsProperties.Role, out var role));
        Assert.Equal(SemanticsRole.Button, role);
        Assert.Equal("Confirm", merged.Config.Get(SemanticsProperties.ContentDescription));
        Assert.Equal("OK", merged.Config.Get(SemanticsProperties.Text));
    }

    [Fact]
    public void Merging_Concatenates_Text_And_Content_Description()
    {
        var first = new TextNode(Shaper, "A", TextStyle.Default);
        var second = new TextNode(Shaper, "B", TextStyle.Default);
        first.Modifiers.Add(new Semantics { Name = "first" });
        second.Modifiers.Add(new Semantics { Name = "second" });

        var container = new ContainerNode(new ColumnLayout());
        container.Add(first, second);
        container.Modifiers.Add(new Semantics { MergeDescendants = true });

        var root = new ContainerNode(new BoxLayout());
        root.Add(container);
        Layout(root);

        var owner = new SemanticsOwner(root);
        var merged = Assert.Single(owner.Root.Children);

        Assert.Equal("A\nB", merged.Config.Get(SemanticsProperties.Text));
        Assert.Equal("first, second", merged.Config.Get(SemanticsProperties.ContentDescription));
    }

    [Fact]
    public void ClearAndSetSemantics_Hides_All_Descendants()
    {
        var text = new TextNode(Shaper, "hidden", TextStyle.Default);
        var container = new ContainerNode(new BoxLayout());
        container.Add(text);
        container.Modifiers.Add(new Semantics
        {
            Name = "only-this",
            ClearAndSetSemantics = true,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(container);
        Layout(root);

        var owner = new SemanticsOwner(root);
        var merged = Assert.Single(owner.Root.Children);

        Assert.Empty(merged.Children);
        Assert.Equal("only-this", merged.Config.Get(SemanticsProperties.ContentDescription));
        Assert.False(merged.Config.TryGet(SemanticsProperties.Text, out _));
    }

    [Fact]
    public void Child_Merging_Boundary_Stays_A_Leaf_Under_Non_Merging_Parent()
    {
        var text = new TextNode(Shaper, "leaf", TextStyle.Default);
        var card = new ContainerNode(new BoxLayout());
        card.Add(text);
        card.Modifiers.Add(new Semantics
        {
            Name = "card",
            MergeDescendants = true,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(card);
        Layout(root);

        var owner = new SemanticsOwner(root);
        var mergedCard = Assert.Single(owner.Root.Children);

        Assert.Same(card, mergedCard.LayoutNode);
        Assert.Empty(mergedCard.Children);
        Assert.Equal("leaf", mergedCard.Config.Get(SemanticsProperties.Text));
    }

    [Fact]
    public void Focusable_And_Focused_Are_Exposed()
    {
        var button = new ContainerNode(new FixedSize(20, 20));
        var focusable = new Focusable();
        button.Modifiers.Add(focusable);

        var root = new ContainerNode(new BoxLayout());
        root.Add(button);
        Layout(root);

        var focusOwner = new FocusOwner(root);
        var semantics = new SemanticsOwner(root);

        var before = Assert.Single(semantics.Root.Children);
        Assert.True(before.Config.Get(SemanticsProperties.Focusable));
        Assert.False(before.Config.Get(SemanticsProperties.Focused));

        Assert.True(focusOwner.RequestFocus(focusable));
        semantics.Update();

        var after = Assert.Single(semantics.Root.Children);
        Assert.True(after.Config.Get(SemanticsProperties.Focusable));
        Assert.True(after.Config.Get(SemanticsProperties.Focused));
    }

    [Fact]
    public void Clickable_Contributes_Action_And_Disabled_State()
    {
        var button = new ContainerNode(new FixedSize(20, 20));
        var clicks = 0;
        button.Modifiers.Add(new Clickable(() => clicks++)
        {
            Enabled = false,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(button);
        Layout(root);

        var owner = new SemanticsOwner(root);
        var node = Assert.Single(owner.Root.Children);

        Assert.True(node.Config.TryGet(SemanticsProperties.OnClick, out var onClick));
        onClick();
        Assert.Equal(1, clicks);

        Assert.False(node.Config.Get(SemanticsProperties.Enabled));
    }

    [Fact]
    public void Toggle_And_Expanded_Surface_From_Merged_Node()
    {
        var label = new TextNode(Shaper, "Wi-Fi", TextStyle.Default);
        var checkBox = new ContainerNode(new BoxLayout());
        checkBox.Add(label);
        checkBox.Modifiers.Add(new Semantics
        {
            Role = SemanticsRole.Switch,
            Name = "Wi-Fi",
            MergeDescendants = true,
            ToggleableState = Reactor.Core.ToggleableState.On,
            Expanded = false,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(checkBox);
        Layout(root);

        var merged = Assert.Single(new SemanticsOwner(root).Root.Children);

        Assert.Equal(
            Reactor.Core.ToggleableState.On,
            merged.Config.Get(SemanticsProperties.ToggleableState));

        // false 也是有值，必须用 TryGet 区分“未设置”和“设为 false”。
        Assert.True(merged.Config.TryGet(SemanticsProperties.Expanded, out var expanded));
        Assert.False(expanded);
    }

    [Fact]
    public void Duplicate_ToggleableState_In_Merge_Throws()
    {
        var child = new ContainerNode(new FixedSize(10, 10));
        child.Modifiers.Add(new Semantics
        {
            ToggleableState = Reactor.Core.ToggleableState.On,
        });

        var container = new ContainerNode(new BoxLayout());
        container.Add(child);
        container.Modifiers.Add(new Semantics
        {
            MergeDescendants = true,
            ToggleableState = Reactor.Core.ToggleableState.Off,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(container);
        Layout(root);

        // Compose 没有给 ToggleableState 合并策略，重复时应该报错而不是静默取值。
        var error = Assert.Throws<InvalidOperationException>(() => new SemanticsOwner(root));
        Assert.Contains(nameof(SemanticsProperties.ToggleableState), error.Message);
    }

    [Fact]
    public void Duplicate_Property_Without_Merge_Policy_Throws()
    {
        var custom = new SemanticsPropertyKey<int>("Custom");
        var parent = new Semantics { MergeDescendants = true };
        parent.Configuration.Set(custom, 1);

        var child = new ContainerNode(new FixedSize(10, 10));
        var childSemantics = new Semantics();
        childSemantics.Configuration.Set(custom, 2);
        child.Modifiers.Add(childSemantics);

        var container = new ContainerNode(new BoxLayout());
        container.Add(child);
        container.Modifiers.Add(parent);

        var root = new ContainerNode(new BoxLayout());
        root.Add(container);
        Layout(root);

        Assert.Throws<InvalidOperationException>(() => new SemanticsOwner(root));
    }

    [Fact]
    public void Node_Ids_Are_Stable_Across_Updates()
    {
        var text = new TextNode(Shaper, "stable", TextStyle.Default);
        text.Modifiers.Add(new Semantics { Name = "stable" });

        var root = new ContainerNode(new BoxLayout());
        root.Add(text);
        Layout(root);

        var owner = new SemanticsOwner(root);
        var id = owner.Root.Children[0].Id;

        owner.Update();

        Assert.Equal(id, owner.Root.Children[0].Id);
        Assert.Same(owner.Root.Children[0], owner.FindById(id));
    }

    [Fact]
    public void Bounds_In_Root_Follow_Placed_Layout()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        var second = new ContainerNode(new FixedSize(20, 20));
        second.Modifiers.Add(new Semantics { Name = "second" });

        var root = new ContainerNode(new RowLayout());
        root.Add(first, second);
        Layout(root, new Constraints(0, 100, 0, 100));

        var owner = new SemanticsOwner(root);
        var node = Assert.Single(owner.Root.Children);

        Assert.Same(second, node.LayoutNode);
        Assert.Equal(20, node.BoundsInRoot.X, 3);
        Assert.Equal(20, node.BoundsInRoot.Width, 3);
    }

    [Fact]
    public void Bridge_Receives_Immediate_And_Subsequent_Updates()
    {
        var text = new TextNode(Shaper, "bridge", TextStyle.Default);
        text.Modifiers.Add(new Semantics { Name = "bridge" });

        var root = new ContainerNode(new BoxLayout());
        root.Add(text);
        Layout(root);

        var bridge = new RecordingBridge();
        var owner = new SemanticsOwner(root);

        // 构造时已经 Update 过一次，但那时还没有 bridge；AddBridge 要立即补推一次。
        Assert.Equal(0, bridge.Count);
        owner.AddBridge(bridge);
        Assert.Equal(1, bridge.Count);
        Assert.Same(owner.Root, bridge.LastRoot);

        owner.Update();
        Assert.Equal(2, bridge.Count);

        // 同一个 bridge 重复挂接不应重复推送。
        owner.AddBridge(bridge);
        Assert.Equal(2, bridge.Count);
    }

    [Fact]
    public void Removed_Bridge_Stops_Receiving_Updates()
    {
        var text = new TextNode(Shaper, "bridge", TextStyle.Default);
        text.Modifiers.Add(new Semantics { Name = "bridge" });

        var root = new ContainerNode(new BoxLayout());
        root.Add(text);
        Layout(root);

        var bridge = new RecordingBridge();
        var owner = new SemanticsOwner(root);
        owner.AddBridge(bridge);
        Assert.Equal(1, bridge.Count);

        Assert.True(owner.RemoveBridge(bridge));
        owner.Update();
        Assert.Equal(1, bridge.Count);

        // 重复摘掉返回 false，不报错。
        Assert.False(owner.RemoveBridge(bridge));
    }

    [Fact]
    public void Bridge_Sees_Merged_Tree_After_Update()
    {
        var text = new TextNode(Shaper, "OK", TextStyle.Default);
        var button = new ContainerNode(new BoxLayout());
        button.Add(text);
        button.Modifiers.Add(new Semantics
        {
            Role = SemanticsRole.Button,
            Name = "Confirm",
            MergeDescendants = true,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(button);
        Layout(root);

        var bridge = new RecordingBridge();
        var owner = new SemanticsOwner(root);
        owner.AddBridge(bridge);

        var merged = Assert.Single(bridge.LastRoot!.Children);
        Assert.Same(button, merged.LayoutNode);
        Assert.Equal(SemanticsRole.Button, merged.Config.Get(SemanticsProperties.Role));
        Assert.Empty(merged.Children);
    }

    [Fact]
    public void Scroll_Collection_And_Selection_Properties_Are_Exposed()
    {
        var horizontal = new ScrollAxisRange(() => 10, () => 100, reverseScrolling: true);
        var vertical = new ScrollAxisRange(() => 5, () => 50);
        ScrollByAction scrollBy = (_, _) => true;
        ScrollToIndexAction scrollToIndex = _ => true;
        Action add = () => { };
        Action remove = () => { };

        var node = new ContainerNode(new FixedSize(20, 20));
        node.Modifiers.Add(new Semantics
        {
            HorizontalScrollAxisRange = horizontal,
            VerticalScrollAxisRange = vertical,
            ScrollBy = scrollBy,
            ScrollToIndex = scrollToIndex,
            CollectionInfo = new CollectionInfo(10, 2),
            CollectionItemInfo = new CollectionItemInfo(1, 1, 0, 1),
            SelectableGroup = true,
            SelectionMode = Reactor.Core.SelectionMode.Multiple,
            OnAddToSelection = add,
            OnRemoveFromSelection = remove,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(node);
        Layout(root);

        var merged = Assert.Single(new SemanticsOwner(root).Root.Children);

        Assert.Same(horizontal, merged.Config.Get(SemanticsProperties.HorizontalScrollAxisRange));
        Assert.Equal(10f, horizontal.Value);
        Assert.True(horizontal.ReverseScrolling);
        Assert.Same(vertical, merged.Config.Get(SemanticsProperties.VerticalScrollAxisRange));
        Assert.Same(scrollBy, merged.Config.Get(SemanticsProperties.ScrollBy));
        Assert.Same(scrollToIndex, merged.Config.Get(SemanticsProperties.ScrollToIndex));
        Assert.Equal(new CollectionInfo(10, 2), merged.Config.Get(SemanticsProperties.CollectionInfo));
        Assert.Equal(
            new CollectionItemInfo(1, 1, 0, 1),
            merged.Config.Get(SemanticsProperties.CollectionItemInfo));
        Assert.True(merged.Config.Get(SemanticsProperties.SelectableGroup));
        Assert.Equal(
            Reactor.Core.SelectionMode.Multiple,
            merged.Config.Get(SemanticsProperties.SelectionMode));
        Assert.Same(add, merged.Config.Get(SemanticsProperties.OnAddToSelection));
        Assert.Same(remove, merged.Config.Get(SemanticsProperties.OnRemoveFromSelection));
    }

    [Fact]
    public void ScrollBy_Parent_Action_Wins_During_Merge()
    {
        var childCalled = false;
        var parentCalled = false;

        var child = new ContainerNode(new FixedSize(10, 10));
        child.Modifiers.Add(new Semantics
        {
            ScrollBy = (_, _) =>
            {
                childCalled = true;
                return true;
            },
        });

        var parent = new ContainerNode(new BoxLayout());
        parent.Add(child);
        parent.Modifiers.Add(new Semantics
        {
            MergeDescendants = true,
            ScrollBy = (_, _) =>
            {
                parentCalled = true;
                return true;
            },
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(parent);
        Layout(root);

        var merged = Assert.Single(new SemanticsOwner(root).Root.Children);
        var action = merged.Config.Get(SemanticsProperties.ScrollBy);

        Assert.NotNull(action);
        Assert.True(action!(0, 0));
        Assert.True(parentCalled);
        Assert.False(childCalled);
    }

    [Fact]
    public void Duplicate_CollectionInfo_In_Merge_Throws()
    {
        var child = new ContainerNode(new FixedSize(10, 10));
        child.Modifiers.Add(new Semantics
        {
            CollectionInfo = new CollectionInfo(1, 1),
        });

        var parent = new ContainerNode(new BoxLayout());
        parent.Add(child);
        parent.Modifiers.Add(new Semantics
        {
            MergeDescendants = true,
            CollectionInfo = new CollectionInfo(2, 1),
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(parent);
        Layout(root);

        // CollectionInfo 没有显式合并策略，父子重复时应该报错而不是静默取一个值。
        var error = Assert.Throws<InvalidOperationException>(() => new SemanticsOwner(root));
        Assert.Contains(nameof(SemanticsProperties.CollectionInfo), error.Message);
    }

    [Fact]
    public void SelectableGroup_Or_Merges_And_SelectionMode_Parent_Wins()
    {
        var child = new ContainerNode(new FixedSize(10, 10));
        child.Modifiers.Add(new Semantics
        {
            SelectableGroup = false,
            SelectionMode = Reactor.Core.SelectionMode.Single,
        });

        var parent = new ContainerNode(new BoxLayout());
        parent.Add(child);
        parent.Modifiers.Add(new Semantics
        {
            MergeDescendants = true,
            SelectableGroup = true,
            SelectionMode = Reactor.Core.SelectionMode.Multiple,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(parent);
        Layout(root);

        var merged = Assert.Single(new SemanticsOwner(root).Root.Children);

        Assert.True(merged.Config.Get(SemanticsProperties.SelectableGroup));
        Assert.Equal(
            Reactor.Core.SelectionMode.Multiple,
            merged.Config.Get(SemanticsProperties.SelectionMode));
    }

    [Fact]
    public void BoundsOnly_Update_Refreshes_Bounds_Without_Notifying()
    {
        var text = new TextNode(Shaper, "Hello", TextStyle.Default);
        var root = new ContainerNode(new BoxLayout());
        root.Add(text);
        Layout(root);

        var owner = new SemanticsOwner(root);
        var bridge = new RecordingBridge();
        owner.AddBridge(bridge);
        var baselineCount = bridge.Count;
        var changedCount = 0;
        owner.SemanticsChanged += () => changedCount++;
        var rootBefore = owner.Root;
        var childBefore = Assert.Single(owner.Root.Children);
        var boundsBefore = childBefore.BoundsInRoot;

        // 纯摆放变化（滚动）：重新摆放后 Update 只刷新边界：不重建树、不触发整树变化事件，
        // 但桥接仍同步一次（peer 据此抛滚动百分比等动态量差异事件）。
        root.Place(new Point(15, 25), new PlacementContext());
        owner.Update();

        Assert.Equal(baselineCount + 1, bridge.Count);
        Assert.Equal(0, changedCount);
        Assert.Same(rootBefore, owner.Root);
        Assert.Same(childBefore, Assert.Single(owner.Root.Children));
        Assert.Equal(boundsBefore.X + 15, childBefore.BoundsInRoot.X);
        Assert.Equal(boundsBefore.Y + 25, childBefore.BoundsInRoot.Y);
    }

    [Fact]
    public void ConfigChange_Triggers_Rebuild_And_Notify()
    {
        var text = new TextNode(Shaper, "Hello", TextStyle.Default);
        var root = new ContainerNode(new BoxLayout());
        root.Add(text);
        Layout(root);

        var owner = new SemanticsOwner(root);
        var bridge = new RecordingBridge();
        owner.AddBridge(bridge);
        var baselineCount = bridge.Count;

        text.Text = "World";
        Layout(root);
        owner.Update();

        Assert.Equal(baselineCount + 1, bridge.Count);
        var child = Assert.Single(owner.Root.Children);
        Assert.Equal("World", child.Config.Get(SemanticsProperties.Text));
    }

    private sealed class RecordingBridge : ISemanticsBridge
    {
        public int Count { get; private set; }

        public SemanticsNode? LastRoot { get; private set; }

        public void OnSemanticsChanged(SemanticsOwner owner)
        {
            Count++;
            LastRoot = owner.Root;
        }
    }

    private static void Layout(
        Node root,
        Constraints? constraints = null)
    {
        var value = constraints ?? Constraints.Loose(200, 200);
        root.Measure(value, new MeasureContext { TextShaper = Shaper });
        root.Place(Point.Zero, new PlacementContext());
    }
}
