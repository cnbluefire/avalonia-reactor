using System.Collections.Generic;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;
using AvaloniaExpandCollapseState = Avalonia.Automation.ExpandCollapseState;
using AvaloniaToggleState = Avalonia.Automation.Provider.ToggleState;

namespace Reactor.Rendering.Avalonia.Tests;

[Collection("RenderingSerial")]
public sealed class SemanticsBridgeTests
{
    static SemanticsBridgeTests() => TestPlatform.Initialize();
    [Fact]
    public void Root_Peer_Exposes_Top_Level_Semantics_Nodes()
    {
        var text = new TextNode(new FixedTextShaper(), "Hello", TextStyle.Default);
        var root = new ContainerNode(new BoxLayout());
        root.Add(text);

        var control = Arrange(root, 100, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);

        // 根 peer 代表整个语义树，类型是 Pane。
        Assert.Equal(AutomationControlType.Pane, peer.GetAutomationControlType());

        var children = peer.GetChildren();
        var child = Assert.Single(children);
        Assert.IsType<SemanticsNodePeer>(child);

        // 文本节点自动贡献 Text 语义，映射到 Text 控件类型和名称。
        Assert.Equal(AutomationControlType.Text, child.GetAutomationControlType());
        Assert.Equal("Hello", child.GetName());
    }

    [Fact]
    public void Merged_Button_Maps_Role_Name_And_Invoke()
    {
        var label = new TextNode(new FixedTextShaper(), "OK", TextStyle.Default);
        var clicks = 0;
        var button = new ContainerNode(new BoxLayout());
        button.Add(label);
        button.Modifiers.Add(new Clickable(() => clicks++));
        var semantics = new Semantics
        {
            Role = SemanticsRole.Button,
            Name = "Confirm",
            MergeDescendants = true,
        };
        semantics.Configuration.Set(SemanticsProperties.TestTag, "confirm-tag");
        button.Modifiers.Add(semantics);

        var root = new ContainerNode(new BoxLayout());
        root.Add(button);

        var control = Arrange(root, 100, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());

        Assert.Equal(AutomationControlType.Button, child.GetAutomationControlType());
        Assert.Equal("Confirm", child.GetName());
        Assert.Equal("confirm-tag", child.GetAutomationId());
        Assert.True(child.IsEnabled());
        Assert.True(child.IsKeyboardFocusable());

        var invoke = Assert.IsAssignableFrom<IInvokeProvider>(child.GetProvider<IInvokeProvider>());
        invoke.Invoke();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Disabled_Button_Does_Not_Invoke()
    {
        var button = new ContainerNode(new FixedSize(20, 20));
        var clicks = 0;
        button.Modifiers.Add(new Clickable(() => clicks++)
        {
            Enabled = false,
        });
        button.Modifiers.Add(new Semantics
        {
            Role = SemanticsRole.Button,
            Name = "Disabled",
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(button);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());

        Assert.False(child.IsEnabled());

        // 禁用时 Invoke 不触发动作，但 provider 仍然存在，调用方不会空引用。
        var invoke = Assert.IsAssignableFrom<IInvokeProvider>(child.GetProvider<IInvokeProvider>());
        invoke.Invoke();
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void SetFocus_Routes_To_FocusOwner_And_Updates_Semantics()
    {
        var button = new ContainerNode(new FixedSize(20, 20));
        var focusable = new Focusable();
        button.Modifiers.Add(focusable);
        button.Modifiers.Add(new Semantics { Name = "target" });

        var root = new ContainerNode(new BoxLayout());
        root.Add(button);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());

        Assert.False(child.HasKeyboardFocus());

        child.SetFocus();

        Assert.Same(focusable, control.FocusOwner!.Focused);
        Assert.True(child.HasKeyboardFocus());

        // 焦点变化会刷新语义树；缓存 peer 仍然有效，读到的是新的语义节点。
        var node = Assert.Single(control.SemanticsOwner!.Root.Children);
        Assert.Same(button, node.LayoutNode);
        Assert.True(node.Config.Get(SemanticsProperties.Focused));
    }

    [Fact]
    public void Children_Refresh_After_Rearrange()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        first.Modifiers.Add(new Semantics { Name = "first" });
        var second = new ContainerNode(new FixedSize(20, 20));
        var secondSemantics = new Semantics { Name = "second" };
        second.Modifiers.Add(secondSemantics);

        var root = new ContainerNode(new RowLayout());
        root.Add(first, second);

        var control = Arrange(root, 40, 20);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);

        var names = new List<string>();
        foreach (var child in peer.GetChildren())
            names.Add(child.GetName());
        Assert.Equal(new[] { "first", "second" }, names);

        // 修改语义后重新排列，同一 peer 结构读到新的名字。
        secondSemantics.Name = "renamed";
        control.InvalidateMeasure();
        control.Measure(new global::Avalonia.Size(40, 20));
        control.Arrange(new global::Avalonia.Rect(0, 0, 40, 20));

        names.Clear();
        foreach (var child in peer.GetChildren())
            names.Add(child.GetName());
        Assert.Equal(new[] { "first", "renamed" }, names);
    }

    [Fact]
    public void Toggle_Provider_Reports_State_And_Invokes_Action()
    {
        var clicks = 0;
        var checkBox = new ContainerNode(new FixedSize(20, 20));
        checkBox.Modifiers.Add(new Clickable(() => clicks++));
        checkBox.Modifiers.Add(new Semantics
        {
            Role = SemanticsRole.CheckBox,
            Name = "Wi-Fi",
            MergeDescendants = true,
            ToggleableState = Reactor.Core.ToggleableState.On,
        });

        var root = new ContainerNode(new BoxLayout());
        root.Add(checkBox);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());

        var toggle = Assert.IsAssignableFrom<IToggleProvider>(child.GetProvider<IToggleProvider>());
        Assert.Equal(AvaloniaToggleState.On, toggle.ToggleState);

        // toggleable 的语义动作来自 OnClick；Toggle 应该走同一个动作。
        toggle.Toggle();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void SelectionItem_Provider_Reports_Selected_State()
    {
        var list = new ContainerNode(new ColumnLayout());
        list.Modifiers.Add(new Semantics { Name = "list" });

        var item = new ContainerNode(new FixedSize(20, 20));
        var itemSemantics = new Semantics { Name = "item" };
        itemSemantics.Configuration.Set(SemanticsProperties.Selected, true);
        item.Modifiers.Add(itemSemantics);
        list.Add(item);

        var root = new ContainerNode(new BoxLayout());
        root.Add(list);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var listPeer = Assert.Single(peer.GetChildren());
        var itemPeer = Assert.Single(listPeer.GetChildren());

        var selection = Assert.IsAssignableFrom<ISelectionItemProvider>(
            itemPeer.GetProvider<ISelectionItemProvider>());

        Assert.True(selection.IsSelected);

        // 当前语义没有 CollectionInfo/ISelectionProvider，容器保持为 null。
        Assert.Null(selection.SelectionContainer);
    }

    [Fact]
    public void Expand_Provider_Uses_State_And_Actions()
    {
        var calls = new List<string>();
        var details = new ContainerNode(new FixedSize(20, 20));
        var semantics = new Semantics { Name = "details" };
        semantics.Configuration.Set(SemanticsProperties.Expanded, false);
        semantics.Configuration.Set(SemanticsProperties.OnExpand, () => calls.Add("expand"));
        semantics.Configuration.Set(SemanticsProperties.OnCollapse, () => calls.Add("collapse"));
        details.Modifiers.Add(semantics);

        var root = new ContainerNode(new BoxLayout());
        root.Add(details);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());

        var expand = Assert.IsAssignableFrom<IExpandCollapseProvider>(
            child.GetProvider<IExpandCollapseProvider>());

        Assert.Equal(AvaloniaExpandCollapseState.Collapsed, expand.ExpandCollapseState);
        Assert.False(expand.ShowsMenu);

        expand.Expand();
        expand.Collapse();
        Assert.Equal(new[] { "expand", "collapse" }, calls);
    }

    [Fact]
    public void Property_Changed_Events_Follow_Semantics_Updates()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        var firstSemantics = new Semantics { Name = "first" };
        first.Modifiers.Add(firstSemantics);

        var root = new ContainerNode(new BoxLayout());
        root.Add(first);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());

        var changes = new List<AutomationPropertyChangedEventArgs>();
        child.PropertyChanged += (_, args) => changes.Add(args);

        var structureChanges = 0;
        child.ChildrenChanged += (_, _) => structureChanges++;

        firstSemantics.Name = "renamed";
        Rearrange(control, 40, 40);

        var change = Assert.Single(changes);
        Assert.Same(AutomationElementIdentifiers.NameProperty, change.Property);
        Assert.Equal("first", change.OldValue);
        Assert.Equal("renamed", change.NewValue);

        // 只改属性、子节点集合没变，不应该重发结构事件。
        Assert.Equal(0, structureChanges);
    }

    [Fact]
    public void Removed_Semantics_Node_Detaches_And_Evicts_Peer()
    {
        var first = new ContainerNode(new FixedSize(20, 20));
        first.Modifiers.Add(new Semantics { Name = "first" });
        var second = new ContainerNode(new FixedSize(20, 20));
        second.Modifiers.Add(new Semantics { Name = "second" });

        var root = new ContainerNode(new RowLayout());
        root.Add(first, second);

        var control = Arrange(root, 40, 20);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var children = peer.GetChildren();

        Assert.Equal(2, children.Count);
        Assert.Equal(2, control.SemanticsBridge.PeerCount);

        var secondPeer = children[1];
        Assert.Same(peer, secondPeer.GetParent());

        root.Children.Remove(second);
        Rearrange(control, 40, 20);

        // 删除后立即断开父链并释放缓存，不等下一次 GetChildren。
        Assert.Null(secondPeer.GetParent());
        Assert.Equal(1, control.SemanticsBridge.PeerCount);
        Assert.Single(peer.GetChildren());
    }

    [Fact]
    public void Scroll_Provider_Reports_Percent_And_Scrolls_By_Viewport()
    {
        var value = 50f;
        var deltas = new List<(float X, float Y)>();

        var node = new ContainerNode(new FixedSize(100, 100));
        var semantics = new Semantics { Name = "scroller" };
        semantics.VerticalScrollAxisRange = new ScrollAxisRange(() => value, () => 200f);
        semantics.ScrollBy = (x, y) =>
        {
            deltas.Add((x, y));
            value += y;
            return true;
        };
        node.Modifiers.Add(semantics);

        var root = new ContainerNode(new BoxLayout());
        root.Add(node);

        var control = Arrange(root, 100, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());
        var scroll = Assert.IsAssignableFrom<IScrollProvider>(child.GetProvider<IScrollProvider>());

        Assert.False(scroll.HorizontallyScrollable);
        Assert.True(scroll.VerticallyScrollable);
        Assert.Equal(ScrollPatternIdentifiers.NoScroll, scroll.HorizontalScrollPercent, 3);
        Assert.Equal(100.0, scroll.HorizontalViewSize, 3);
        Assert.Equal(25.0, scroll.VerticalScrollPercent, 3);
        Assert.Equal(100.0 / 3.0, scroll.VerticalViewSize, 3);

        // Large 滚一个视口；第二次只剩 50，必须被夹在 maxValue。
        scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
        scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
        scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);

        Assert.Equal(2, deltas.Count);
        Assert.Equal(100f, deltas[0].Y, 3);
        Assert.Equal(50f, deltas[1].Y, 3);
        Assert.Equal(200f, value, 3);

        // 已到最大值，SmallIncrement 不再调用动作。
        scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.SmallIncrement);
        Assert.Equal(2, deltas.Count);

        scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, 50);
        Assert.Equal(3, deltas.Count);
        Assert.Equal(-100f, deltas[2].Y, 3);
        Assert.Equal(100f, value, 3);
    }

    [Fact]
    public void Reverse_Scrolling_Inverts_Percent_And_Increment_Direction()
    {
        var value = 25f;
        var deltas = new List<(float X, float Y)>();

        var node = new ContainerNode(new FixedSize(100, 100));
        var semantics = new Semantics { Name = "reversed" };
        semantics.VerticalScrollAxisRange = new ScrollAxisRange(
            () => value,
            () => 100f,
            reverseScrolling: true);
        semantics.ScrollBy = (x, y) =>
        {
            deltas.Add((x, y));
            value += y;
            return true;
        };
        node.Modifiers.Add(semantics);

        var root = new ContainerNode(new BoxLayout());
        root.Add(node);

        var control = Arrange(root, 100, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());
        var scroll = Assert.IsAssignableFrom<IScrollProvider>(child.GetProvider<IScrollProvider>());

        // 反向滚动时 0 代表底部，所以偏移 25/100 对应视觉上的 75%。
        Assert.Equal(75.0, scroll.VerticalScrollPercent, 3);
        Assert.Equal(50.0, scroll.VerticalViewSize, 3);

        scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);

        // LargeIncrement 在反向轴上变成 -100，再夹到当前偏移 25。
        var delta = Assert.Single(deltas);
        Assert.Equal(-25f, delta.Y, 3);
        Assert.Equal(0f, value, 3);
    }

    [Fact]
    public void SelectableGroup_Exposes_Selection_Provider_And_Container()
    {
        var list = new ContainerNode(new ColumnLayout());
        list.Modifiers.Add(new Semantics { Name = "list", SelectableGroup = true });

        var first = new ContainerNode(new FixedSize(20, 20));
        var firstSemantics = new Semantics { Name = "first" };
        firstSemantics.Configuration.Set(SemanticsProperties.Selected, true);
        first.Modifiers.Add(firstSemantics);

        var second = new ContainerNode(new FixedSize(20, 20));
        var secondSemantics = new Semantics { Name = "second" };
        secondSemantics.Configuration.Set(SemanticsProperties.Selected, false);
        second.Modifiers.Add(secondSemantics);

        list.Add(first, second);

        var root = new ContainerNode(new BoxLayout());
        root.Add(list);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var listPeer = Assert.Single(peer.GetChildren());
        var itemPeers = listPeer.GetChildren();

        var selection = Assert.IsAssignableFrom<ISelectionProvider>(
            listPeer.GetProvider<ISelectionProvider>());

        Assert.False(selection.CanSelectMultiple);
        Assert.False(selection.IsSelectionRequired);

        var selected = Assert.Single(selection.GetSelection());
        Assert.Same(itemPeers[0], selected);

        var item = Assert.IsAssignableFrom<ISelectionItemProvider>(
            itemPeers[0].GetProvider<ISelectionItemProvider>());
        Assert.True(item.IsSelected);
        Assert.Same(selection, item.SelectionContainer);
    }

    [Fact]
    public void Multiple_Selection_Uses_Add_And_Remove_Actions()
    {
        var calls = new List<string>();

        var list = new ContainerNode(new ColumnLayout());
        list.Modifiers.Add(new Semantics
        {
            Name = "list",
            SelectionMode = Reactor.Core.SelectionMode.Multiple,
        });

        var item = new ContainerNode(new FixedSize(20, 20));
        var itemSemantics = new Semantics { Name = "item" };
        itemSemantics.Configuration.Set(SemanticsProperties.Selected, false);
        itemSemantics.OnAddToSelection = () => calls.Add("add");
        itemSemantics.OnRemoveFromSelection = () => calls.Add("remove");
        item.Modifiers.Add(itemSemantics);
        list.Add(item);

        var root = new ContainerNode(new BoxLayout());
        root.Add(list);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var listPeer = Assert.Single(peer.GetChildren());
        var itemPeer = Assert.Single(listPeer.GetChildren());

        var selection = Assert.IsAssignableFrom<ISelectionProvider>(
            listPeer.GetProvider<ISelectionProvider>());
        Assert.True(selection.CanSelectMultiple);
        Assert.Empty(selection.GetSelection());

        var itemProvider = Assert.IsAssignableFrom<ISelectionItemProvider>(
            itemPeer.GetProvider<ISelectionItemProvider>());
        Assert.False(itemProvider.IsSelected);

        itemProvider.AddToSelection();
        itemProvider.RemoveFromSelection();

        Assert.Equal(new[] { "add", "remove" }, calls);
    }

    [Fact]
    public void AddToSelection_Without_Action_Throws()
    {
        var list = new ContainerNode(new ColumnLayout());
        list.Modifiers.Add(new Semantics
        {
            Name = "list",
            SelectionMode = Reactor.Core.SelectionMode.Multiple,
        });

        var item = new ContainerNode(new FixedSize(20, 20));
        var itemSemantics = new Semantics { Name = "item" };
        itemSemantics.Configuration.Set(SemanticsProperties.Selected, false);
        item.Modifiers.Add(itemSemantics);
        list.Add(item);

        var root = new ContainerNode(new BoxLayout());
        root.Add(list);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var itemPeer = Assert.Single(Assert.Single(peer.GetChildren()).GetChildren());
        var itemProvider = Assert.IsAssignableFrom<ISelectionItemProvider>(
            itemPeer.GetProvider<ISelectionItemProvider>());

        var error = Assert.Throws<InvalidOperationException>(() => itemProvider.AddToSelection());
        Assert.Contains(nameof(SemanticsProperties.OnAddToSelection), error.Message);
    }

    [Fact]
    public void Collection_Semantics_Map_To_List_And_ListItem_Types()
    {
        var list = new ContainerNode(new ColumnLayout());
        list.Modifiers.Add(new Semantics
        {
            Name = "list",
            CollectionInfo = new CollectionInfo(3, 1),
        });

        var item = new ContainerNode(new FixedSize(20, 20));
        var itemSemantics = new Semantics { Name = "item" };
        itemSemantics.CollectionItemInfo = new CollectionItemInfo(0, 1, 0, 1);
        item.Modifiers.Add(itemSemantics);
        list.Add(item);

        var root = new ContainerNode(new BoxLayout());
        root.Add(list);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var listPeer = Assert.Single(peer.GetChildren());
        var itemPeer = Assert.Single(listPeer.GetChildren());

        Assert.Equal(AutomationControlType.List, listPeer.GetAutomationControlType());
        Assert.Equal(AutomationControlType.ListItem, itemPeer.GetAutomationControlType());
    }

    [Fact]
    public void Collection_Semantics_Map_To_DataGrid_And_DataItem_Types()
    {
        var grid = new ContainerNode(new ColumnLayout());
        grid.Modifiers.Add(new Semantics
        {
            Name = "grid",
            CollectionInfo = new CollectionInfo(3, 2),
        });

        var item = new ContainerNode(new FixedSize(20, 20));
        var itemSemantics = new Semantics { Name = "cell" };
        itemSemantics.CollectionItemInfo = new CollectionItemInfo(1, 1, 1, 1);
        item.Modifiers.Add(itemSemantics);
        grid.Add(item);

        var root = new ContainerNode(new BoxLayout());
        root.Add(grid);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var gridPeer = Assert.Single(peer.GetChildren());
        var itemPeer = Assert.Single(gridPeer.GetChildren());

        Assert.Equal(AutomationControlType.DataGrid, gridPeer.GetAutomationControlType());
        Assert.Equal(AutomationControlType.DataItem, itemPeer.GetAutomationControlType());
    }

    [Fact]
    public void Scroll_Container_Exposes_ScrollProvider_And_BringIntoView_Works()
    {
        var state = new ScrollState();
        var content = new ContainerNode(new ColumnLayout());
        content.Add(new ContainerNode(new FixedSize(100, 250)));
        var marker = new ContainerNode(new FixedSize(100, 20, new BoxLayout()));
        marker.Modifiers.Add(new Semantics { Name = "marker" });
        content.Add(marker);
        content.Add(new ContainerNode(new FixedSize(100, 730)));
        var scroller = new ScrollNode(state);
        scroller.Add(content);

        var root = new ContainerNode(new BoxLayout());
        root.Add(scroller);

        var control = Arrange(root, 100, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var scrollPeer = Assert.Single(peer.GetChildren());

        Assert.IsAssignableFrom<IScrollProvider>(
            scrollPeer.GetProvider<IScrollProvider>());

        var markerPeer = Assert.Single(scrollPeer.GetChildren());
        markerPeer.BringIntoView();

        Assert.Equal(170, state.Offset);
    }

    [Fact]
    public void Value_Provider_On_TextField_Reads_And_Writes()
    {
        TextFieldNode node = null!;
        node = new TextFieldNode(new FixedTextShaper(), "初始", v => node.Value = v);
        var root = new ContainerNode(new BoxLayout());
        root.Add(node);

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var fieldPeer = Assert.Single(peer.GetChildren());
        var provider = fieldPeer.GetProvider<IValueProvider>();

        Assert.NotNull(provider);
        Assert.Equal("初始", provider!.Value);
        Assert.False(provider.IsReadOnly);

        provider.SetValue("新值");
        Assert.Equal("新值", node.Value);

        Rearrange(control, 200, 100);
        Assert.Equal("新值", fieldPeer.GetProvider<IValueProvider>()!.Value);
    }

    [Fact]
    public void Value_Provider_On_Disabled_TextField_Is_ReadOnly()
    {
        var node = new TextFieldNode(new FixedTextShaper(), "hi", enabled: false);
        var root = new ContainerNode(new BoxLayout());
        root.Add(node);

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var fieldPeer = Assert.Single(peer.GetChildren());
        var provider = fieldPeer.GetProvider<IValueProvider>();

        Assert.NotNull(provider);
        Assert.True(provider!.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => provider.SetValue("x"));
        Assert.Equal("hi", node.Value);
    }

    [Fact]
    public void RangeValue_Provider_On_Slider_Reads_And_Writes()
    {
        SliderState state = null!;
        var host = new SliderHost(25f, v => state.Value = v, min: 0f, max: 100f, steps: 3);
        using var engine = new ComponentEngine(
            host, new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        var root = engine.Root!;
        var node = FindSlider(root);
        state = ((SliderState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var sliderPeer = Assert.Single(peer.GetChildren());
        var provider = sliderPeer.GetProvider<IRangeValueProvider>();

        Assert.NotNull(provider);
        Assert.Equal(AutomationControlType.Slider, sliderPeer.GetAutomationControlType());
        Assert.False(provider!.IsReadOnly);
        Assert.Equal(0d, provider.Minimum);
        Assert.Equal(100d, provider.Maximum);
        Assert.Equal(25d, provider.Value);
        Assert.Equal(25d, provider.SmallChange);
        Assert.Equal(10d, provider.LargeChange);

        provider.SetValue(80);
        // steps=3 时档距 25：80 吸附到 75。
        Assert.Equal(75f, ((SliderState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!).Value);

        Rearrange(control, 200, 100);
        Assert.Equal(75d, sliderPeer.GetProvider<IRangeValueProvider>()!.Value);
    }

    [Fact]
    public void RangeValue_Provider_On_Disabled_Slider_Is_ReadOnly()
    {
        var host = new SliderHost(0.4f, _ => { }, enabled: false);
        using var engine = new ComponentEngine(
            host, new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        var root = engine.Root!;
        var node = FindSlider(root);

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var sliderPeer = Assert.Single(peer.GetChildren());
        var provider = sliderPeer.GetProvider<IRangeValueProvider>();

        Assert.NotNull(provider);
        Assert.True(provider!.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => provider.SetValue(0.9));
        Assert.Equal(0.4f, ((SliderState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!).Value);
    }

    [Fact]
    public void RangeValue_Provider_On_Determinate_Progress_Is_ReadOnly()
    {
        using var engine = new ComponentEngine(
            new ProgressHost(ProgressKind.Linear, 0.4f), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        var root = engine.Root!;
        var node = FindProgress(root);

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var progressPeer = Assert.Single(peer.GetChildren());
        var provider = progressPeer.GetProvider<IRangeValueProvider>();

        Assert.NotNull(provider);
        Assert.Equal(AutomationControlType.ProgressBar, progressPeer.GetAutomationControlType());
        Assert.True(provider!.IsReadOnly);
        Assert.Equal(0.4d, provider.Value, precision: 6);
        Assert.Throws<InvalidOperationException>(() => provider.SetValue(0.9));
        Assert.Equal(0.4f, ((ProgressState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!).Progress);
    }

    [Fact]
    public void Indeterminate_Progress_Has_No_RangeValue_Provider()
    {
        using var engine = new ComponentEngine(
            new ProgressHost(ProgressKind.Linear, null), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        var root = engine.Root!;

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);

        // 不确定型语义为空，不进语义树（同 Compose：rangeInfo 只在确定型设置）。
        Assert.DoesNotContain(peer.GetChildren(), child =>
            child.GetProvider<IRangeValueProvider>() is not null);
    }

    [Fact]
    public void Tab_Selection_Provider_Reflects_Selected_And_Select_Activates()
    {
        var clicks = 0;
        using var engine = new ComponentEngine(
            new TabRowHost(() => clicks++), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        var root = engine.Root!;

        var control = Arrange(root, 300, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var rowPeer = Assert.Single(peer.GetChildren());
        var tabPeers = rowPeer.GetChildren();
        Assert.Equal(2, tabPeers.Count);

        Assert.Equal(AutomationControlType.TabItem, tabPeers[0].GetAutomationControlType());

        var selection = rowPeer.GetProvider<ISelectionProvider>();
        Assert.NotNull(selection);
        Assert.False(selection!.CanSelectMultiple);
        var selectedPeers = selection.GetSelection();
        Assert.Single(selectedPeers);

        var second = tabPeers[1].GetProvider<ISelectionItemProvider>()!;
        Assert.NotNull(second);
        Assert.False(second.IsSelected);

        second.Select();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Button_Invoke_Provider_Fires_OnClick()
    {
        var clicks = 0;
        using var engine = new ComponentEngine(
            new ButtonHost(() => clicks++), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        var root = engine.Root!;

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var buttonPeer = Assert.Single(peer.GetChildren());

        Assert.Equal(AutomationControlType.Button, buttonPeer.GetAutomationControlType());
        buttonPeer.GetProvider<IInvokeProvider>()!.Invoke();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Menu_Item_Invoke_Provider_Fires_OnClick()
    {
        var clicks = 0;
        using var engine = new ComponentEngine(
            new MenuItemHost(() => clicks++), new FixedTextShaper(),
            scheduler: new ManualRecomposerScheduler());
        engine.Mount();
        var root = engine.Root!;

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var itemPeer = Assert.Single(peer.GetChildren());

        Assert.Equal(AutomationControlType.Button, itemPeer.GetAutomationControlType());
        itemPeer.GetProvider<IInvokeProvider>()!.Invoke();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void ComboBox_ExpandCollapse_Provider_Follows_State()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new ComboBoxHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;

        var control = Arrange(root, 300, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var comboPeer = Assert.Single(peer.GetChildren());

        Assert.Equal(AutomationControlType.ComboBox, comboPeer.GetAutomationControlType());
        var provider = comboPeer.GetProvider<IExpandCollapseProvider>()!;
        Assert.NotNull(provider);
        Assert.Equal(AvaloniaExpandCollapseState.Collapsed, provider.ExpandCollapseState);

        provider.Expand();
        scheduler.RunFrame();
        Rearrange(control, 300, 100);
        Assert.Equal(
            AvaloniaExpandCollapseState.Expanded,
            comboPeer.GetProvider<IExpandCollapseProvider>()!.ExpandCollapseState);

        comboPeer.GetProvider<IExpandCollapseProvider>()!.Collapse();
        scheduler.RunFrame();
        Rearrange(control, 300, 100);
        Assert.Equal(
            AvaloniaExpandCollapseState.Collapsed,
            comboPeer.GetProvider<IExpandCollapseProvider>()!.ExpandCollapseState);
    }

    [Fact]
    public void EditableComboBox_ExpandCollapse_Provider_Follows_State()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new EditableComboBoxHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;

        var control = Arrange(root, 300, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var comboPeer = Assert.Single(peer.GetChildren());

        Assert.Equal(AutomationControlType.ComboBox, comboPeer.GetAutomationControlType());
        var provider = comboPeer.GetProvider<IExpandCollapseProvider>()!;
        Assert.NotNull(provider);
        Assert.Equal(AvaloniaExpandCollapseState.Collapsed, provider.ExpandCollapseState);

        provider.Expand();
        scheduler.RunFrame();
        Rearrange(control, 300, 100);
        Assert.Equal(
            AvaloniaExpandCollapseState.Expanded,
            comboPeer.GetProvider<IExpandCollapseProvider>()!.ExpandCollapseState);

        comboPeer.GetProvider<IExpandCollapseProvider>()!.Collapse();
        scheduler.RunFrame();
        Rearrange(control, 300, 100);
        Assert.Equal(
            AvaloniaExpandCollapseState.Collapsed,
            comboPeer.GetProvider<IExpandCollapseProvider>()!.ExpandCollapseState);
    }

    [Fact]
    public void Numeric_UpDown_RangeValue_Provider_Reads_And_Writes()
    {
        NumericUpDownNode node = null!;
        node = new NumericUpDownNode(new FixedTextShaper(), 25f, v => node.Value = v,
            min: 0f, max: 100f, step: 5f);
        var root = new ContainerNode(new BoxLayout());
        root.Add(node);

        var control = Arrange(root, 300, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var boxPeer = Assert.Single(peer.GetChildren());
        var provider = boxPeer.GetProvider<IRangeValueProvider>()!;

        Assert.NotNull(provider);
        Assert.False(provider.IsReadOnly);
        Assert.Equal(25d, provider.Value);
        Assert.Equal(5d, provider.SmallChange);
        Assert.Equal(10d, provider.LargeChange);

        provider.SetValue(80);
        Assert.Equal(80f, node.Value);
    }

    [Fact]
    public void Toggle_Provider_On_Indeterminate_Checkbox_Reports_True_On_Toggle()
    {
        bool? captured = null;
        var scheduler = new ManualRecomposerScheduler();
        ToggleHost host = null!;
        Action<bool> onChange = null!;
        onChange = v =>
        {
            captured = v;
            host.Checked = v;
            host.Indeterminate = false;
            host.Refresh!();
            scheduler.RunFrame();
        };
        host = new ToggleHost(onChange);
        using var engine = new ComponentEngine(
            host, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        var node = FindToggle(root);

        var control = Arrange(root, 200, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var checkboxPeer = Assert.Single(peer.GetChildren());
        var provider = checkboxPeer.GetProvider<IToggleProvider>()!;

        Assert.NotNull(provider);
        Assert.Equal(AvaloniaToggleState.Indeterminate, provider.ToggleState);

        provider.Toggle();
        Assert.True(captured);
        Assert.Equal(ToggleableState.On, node.Modifiers.Find<Semantics>()!.ToggleableState);
    }

    [Fact]
    public void Static_Text_Has_No_Value_Provider()
    {
        var label = new ContainerNode(new FixedSize(40, 40));
        var labelSemantics = new Semantics { Name = "label" };
        labelSemantics.Configuration.Set(SemanticsProperties.Text, "hello");
        label.Modifiers.Add(labelSemantics);
        var root = new ContainerNode(new BoxLayout());
        root.Add(label);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var labelPeer = Assert.Single(peer.GetChildren());

        Assert.Null(labelPeer.GetProvider<IValueProvider>());
    }

    [Fact]
    public void TextInputMethodClient_Bridges_Selection_And_Caret()
    {
        TextFieldNode node = null!;
        node = new TextFieldNode(new FixedTextShaper(), "hello", v => node.Value = v);
        node.Measure(new Constraints(200, 200, 40, 40), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var client = new TextFieldTextInputMethodClient(new global::Avalonia.Controls.Border(), node);
        Assert.Equal("hello", client.SurroundingText);
        Assert.True(client.SupportsPreedit);

        client.Selection = new global::Avalonia.Input.TextInput.TextSelection(1, 3);
        Assert.Equal(1, node.SelectionStart);
        Assert.Equal(3, node.SelectionEnd);

        var caret = client.CursorRectangle;
        // 光标在偏移 3：左内边距 10（WinUI TextControlThemePadding 左边）+ 3 字 × 8 = 34；Y = 上内边距 5。
        Assert.Equal(34, caret.X);
        Assert.Equal(5, caret.Y);

        client.SetPreeditText("X", 1);
        Assert.True(node.IsComposing);

        client.ExecuteContextMenuAction(global::Avalonia.Input.TextInput.ContextMenuAction.SelectAll);
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);
    }

    [Fact]
    public void Scroll_Percent_Change_Raises_Property_Event()
    {
        var value = 0f;
        var node = new ContainerNode(new FixedSize(100, 100));
        var semantics = new Semantics { Name = "scroller" };
        semantics.VerticalScrollAxisRange = new ScrollAxisRange(() => value, () => 100f);
        semantics.ScrollBy = (_, _) => true;
        node.Modifiers.Add(semantics);

        var root = new ContainerNode(new BoxLayout());
        root.Add(node);

        var control = Arrange(root, 100, 100);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var child = Assert.Single(peer.GetChildren());

        var changes = new List<AutomationPropertyChangedEventArgs>();
        child.PropertyChanged += (_, args) => changes.Add(args);

        value = 50;
        Rearrange(control, 100, 100);

        var change = Assert.Single(changes);
        Assert.Same(ScrollPatternIdentifiers.VerticalScrollPercentProperty, change.Property);
        Assert.Equal(0.0, change.OldValue);
        Assert.Equal(50.0, change.NewValue);
    }

    [Fact]
    public void Selection_Mode_Change_Raises_CanSelectMultiple_Event()
    {
        var list = new ContainerNode(new FixedSize(40, 40));
        var listSemantics = new Semantics { Name = "list" };
        list.Modifiers.Add(listSemantics);

        var root = new ContainerNode(new BoxLayout());
        root.Add(list);

        var control = Arrange(root, 40, 40);
        var peer = (SemanticsAutomationPeer)ControlAutomationPeer.CreatePeerForElement(control);
        var listPeer = Assert.Single(peer.GetChildren());

        var changes = new List<AutomationPropertyChangedEventArgs>();
        listPeer.PropertyChanged += (_, args) => changes.Add(args);

        listSemantics.SelectionMode = Reactor.Core.SelectionMode.Multiple;
        Rearrange(control, 40, 40);

        var change = Assert.Single(changes);
        Assert.Same(SelectionPatternIdentifiers.CanSelectMultipleProperty, change.Property);
        Assert.Equal(false, change.OldValue);
        Assert.Equal(true, change.NewValue);
    }

    private static ContainerNode FindSlider(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is SliderState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindSlider(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("滑杆组装根未找到。");
    }

    private sealed record SliderHost : Element
    {
        public SliderHost(
            float value, Action<float>? onValueChange,
            float min = 0f, float max = 1f, int steps = 0, bool enabled = true)
        {
            Value = value;
            OnValueChange = onValueChange;
            Min = min;
            Max = max;
            Steps = steps;
            Enabled = enabled;
        }

        public float Value;
        public Action<float>? OnValueChange;
        public float Min;
        public float Max;
        public int Steps;
        public bool Enabled;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            ctx.Slider(Value, OnValueChange, min: Min, max: Max, steps: Steps, enabled: Enabled);
    }

    private static ContainerNode FindProgress(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ProgressState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindProgress(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("进度组装根未找到。");
    }

    private sealed record ProgressHost(ProgressKind kind, float? progress) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new Controls.Progress(kind, progress);
    }

    private static ContainerNode FindToggle(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is Reactor.Core.ToggleState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindToggle(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("开关组装根未找到。");
    }

    private sealed record TabRowHost(Action onClick) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            ctx.TabRow(
                ctx.Tab(true, onClick, content: new ContainerElement { Modifier = new SizeElement(60, 20) }),
                ctx.Tab(false, onClick, content: new ContainerElement { Modifier = new SizeElement(60, 20) }));
    }

    private sealed record ButtonHost(Action onClick) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            ctx.Button(ButtonVariant.Filled, onClick, true, false,
                new ContainerElement { Modifier = new SizeElement(60, 20) });
    }

    private sealed record MenuItemHost(Action onClick) : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            ctx.DropdownMenuItem(onClick, content: new ContainerElement { Modifier = new SizeElement(60, 20) });
    }

    private sealed record ToggleHost(Action<bool> onChange) : Element
    {
        public bool Checked;
        public bool Indeterminate = true;
        public Action? Refresh;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (tick, setTick) = ctx.UseState(0);
            Refresh = () => setTick(tick + 1);
            return ctx.Checkbox(Checked, onChange, indeterminate: Indeterminate);
        }
    }

    private sealed record ComboBoxHost : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            return ctx.ComboBox(new[] { "甲", "乙" }, selected, index => setSelected(index));
        }
    }

    private sealed record EditableComboBoxHost : Element
    {
        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (selected, setSelected) = ctx.UseState(0);
            var (text, setText) = ctx.UseState("甲");
            return ctx.ComboBox(new[] { "甲", "乙" }, selected, index => setSelected(index),
                isEditable: true, text: text, onTextChange: value => setText(value));
        }
    }

    private static CompositionRoot Arrange(Node root, double width, double height)
    {
        var control = new CompositionRoot(new FixedTextShaper())
        {
            Width = width,
            Height = height,
        };

        control.SetRoot(root);
        control.Measure(new global::Avalonia.Size(width, height));
        control.Arrange(new global::Avalonia.Rect(0, 0, width, height));
        return control;
    }

    private static void Rearrange(CompositionRoot control, double width, double height)
    {
        control.InvalidateMeasure();
        control.Measure(new global::Avalonia.Size(width, height));
        control.Arrange(new global::Avalonia.Rect(0, 0, width, height));
    }

    /// <summary>固定尺寸文本，避免测试依赖 Avalonia 字体系统。</summary>
    private sealed class FixedTextShaper : AvaloniaTextShaper
    {
        public override ITextLayout Create(string text, TextStyle style, double maxWidth) =>
            new FixedTextLayout(text, maxWidth);

        public override ITextLayout Create(
            string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);

        public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth) =>
            throw new NotSupportedException("FixedTextShaper 不支持带 span 的文本。");

        public override ITextLayout Create(
            AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            throw new NotSupportedException("FixedTextShaper 不支持带 span 的文本。");
    }

    private sealed class FixedTextLayout : ITextLayout
    {
        public FixedTextLayout(string text, double maxWidth)
        {
            var width = text.Length * 8;
            Size = new Size(
                double.IsInfinity(maxWidth) ? width : Math.Min(width, maxWidth),
                16);
        }

        public Size Size { get; }

        public double Baseline => 12;

        public void Draw(ITextDrawingContext context, Point origin, Color color)
        {
        }
    }
}
