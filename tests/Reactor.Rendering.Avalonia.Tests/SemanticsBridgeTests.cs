using System.Collections.Generic;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Reactor.Core;
using Xunit;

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
