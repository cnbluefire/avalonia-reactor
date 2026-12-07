using System.Collections.Generic;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Reactor.Core;
using Xunit;
using AvaloniaExpandCollapseState = Avalonia.Automation.ExpandCollapseState;
using AvaloniaToggleState = Avalonia.Automation.Provider.ToggleState;

namespace Reactor.Rendering.Avalonia.Tests;

public sealed class SemanticsBridgeTests
{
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
    private sealed class FixedTextShaper : ITextShaper
    {
        public ITextLayout Create(string text, TextStyle style, double maxWidth) =>
            new FixedTextLayout(text, maxWidth);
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
