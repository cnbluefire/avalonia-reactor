using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class SemanticsTests
{
    private static readonly ITextShaper Shaper = new FixedTextShaper();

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
