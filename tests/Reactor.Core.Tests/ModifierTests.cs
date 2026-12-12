using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

public sealed class ModifierTests
{
    [Fact]
    public void Pinned_Modifiers_Survive_Set_At_Chain_Front()
    {
        var node = new ContainerNode(new BoxLayout());
        var pinned = new Clip();
        node.Modifiers.AddPinned(pinned);

        node.Modifiers.Set(new BackgroundElement(Color.Hex(0x112233)));
        node.Modifiers.Set(Modifier.Empty);

        Assert.Same(pinned, node.Modifiers[0]);
        Assert.Single(node.Modifiers);
    }

    /// <summary>
    /// 预置实例元素（ExistingNode 模式）换实例时必须换节点而非复用+Update：
    /// 旧实例携带旧元素的状态（如焦点态），复用会把它串进新元素（曾致同一 Focusable
    /// 实例同时出现在两个虚拟列表项的修饰链中、双焦点停滞）。
    /// </summary>
    [Fact]
    public void Set_Replaces_PreferredInstance_When_ExistingNode_Changes()
    {
        var node = new ContainerNode(new BoxLayout());
        var first = new Focusable();
        var second = new Focusable();

        node.Modifiers.Set(new FocusableElement(existingNode: first));
        Assert.Same(first, node.Modifiers.Find<Focusable>());
        Assert.Same(node, first.Host);

        node.Modifiers.Set(new FocusableElement(existingNode: second));
        Assert.Same(second, node.Modifiers.Find<Focusable>());
        Assert.Same(node, second.Host);
        Assert.Null(first.Host);

        // 同一预置实例不换节点。
        node.Modifiers.Set(new FocusableElement(existingNode: second));
        Assert.Same(second, node.Modifiers.Find<Focusable>());
        Assert.Same(node, second.Host);
    }

    private static readonly Color First = Color.FromRgb(10, 20, 30);
    private static readonly Color Second = Color.FromRgb(40, 50, 60);

    [Fact]
    public void ClickableElement_Reuses_Node_And_Updates_Callback()
    {
        var node = new ContainerNode(new BoxLayout());
        var clicks = 0;
        Action first = () => clicks++;

        node.Modifiers.Set(new ClickableElement(first));
        var clickable = Assert.IsType<Clickable>(node.Modifiers[0]);
        clickable.OnPointerEvent(
            new PointerEvent(
                PointerEventType.Press,
                new[] { new PointerInputChange(1, Point.Zero, Point.Zero, true, false, default) }),
            PointerEventPass.Main,
            new Size(10, 10));
        clickable.OnPointerEvent(
            new PointerEvent(
                PointerEventType.Release,
                new[] { new PointerInputChange(1, Point.Zero, Point.Zero, false, true, default) }),
            PointerEventPass.Main,
            new Size(10, 10));
        Assert.Equal(1, clicks);

        Action second = () => clicks += 10;
        node.Modifiers.Set(new ClickableElement(second));

        Assert.Same(clickable, node.Modifiers[0]);
        Assert.Equal(1, clicks); // 更新回调不触发旧回调。
    }

    [Fact]
    public void Then_Keeps_Outer_To_Inner_Order()
    {
        var node = new ContainerNode(new BoxLayout());
        var modifier = new BackgroundElement(First)
            .Then(new ClipElement(Thickness.All(1)))
            .Then(new BorderElement(Second));

        node.Modifiers.Set(modifier);

        Assert.Collection(
            node.Modifiers,
            m => Assert.IsType<Background>(m),
            m => Assert.IsType<Clip>(m),
            m => Assert.IsType<Border>(m));
    }

    [Fact]
    public void Set_Attaches_Created_Nodes()
    {
        var node = new ContainerNode(new BoxLayout());

        node.Modifiers.Set(new BackgroundElement(First).Then(new ClipElement()));

        Assert.Same(node, node.Modifiers[0].Host);
        Assert.Same(node, node.Modifiers[1].Host);
    }

    [Fact]
    public void Set_Reuses_Node_For_Equal_Descriptor()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new BackgroundElement(First));
        var background = node.Modifiers[0];

        node.Modifiers.Set(new BackgroundElement(First));

        Assert.Same(background, node.Modifiers[0]);
    }

    [Fact]
    public void Set_Updates_Reused_Node_When_Descriptor_Changes()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new BackgroundElement(First));
        var background = Assert.IsType<Background>(node.Modifiers[0]);

        node.Modifiers.Set(new BackgroundElement(Second));

        Assert.Same(background, node.Modifiers[0]);
        Assert.Equal(Second, background.Color);
    }

    [Fact]
    public void Set_Updates_Reused_Node_Without_Reset_When_Descriptor_Changes()
    {
        // §6.2 定案：同位置同类型复用必 Update 刷新字段、不经 Reset（偏写清场在各 Update 内部完成）；
        // Reset 仅剩节点显式调用面，Set 不再触碰。
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new ProbeElement(1));
        var probe = Assert.IsType<Probe>(node.Modifiers[0]);
        Assert.Equal(0, probe.ResetCount);

        node.Modifiers.Set(new ProbeElement(2));

        Assert.Same(probe, node.Modifiers[0]);
        Assert.Equal(2, probe.Value);
        Assert.Equal(0, probe.ResetCount);
    }

    [Fact]
    public void Set_Does_Not_Reset_When_Descriptor_Is_Equal()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new ProbeElement(1));
        var probe = Assert.IsType<Probe>(node.Modifiers[0]);

        node.Modifiers.Set(new ProbeElement(1));

        Assert.Same(probe, node.Modifiers[0]);
        Assert.Equal(0, probe.ResetCount);
    }

    [Fact]
    public void Set_Detaches_Nodes_That_Are_No_Longer_Described()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new BackgroundElement(First).Then(new ClipElement()));
        var clip = Assert.IsType<Clip>(node.Modifiers[1]);

        node.Modifiers.Set(new BackgroundElement(First));

        Assert.Single(node.Modifiers);
        Assert.Null(clip.Host);
    }

    [Fact]
    public void Set_Recreates_When_Node_Type_Changes_At_Same_Position()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new BackgroundElement(First));
        var background = node.Modifiers[0];

        node.Modifiers.Set(new ClipElement());

        Assert.IsType<Clip>(Assert.Single(node.Modifiers));
        Assert.Null(background.Host);
    }

    [Fact]
    public void Direct_Add_And_Remove_Track_Host_Lifecycle()
    {
        var node = new ContainerNode(new BoxLayout());
        var background = new Background(First);

        node.Modifiers.Add(background);
        Assert.Same(node, background.Host);

        Assert.True(node.Modifiers.Remove(background));
        Assert.Null(background.Host);
        Assert.Empty(node.Modifiers);
    }

    [Fact]
    public void Empty_Then_Returns_The_Other_Modifier()
    {
        var background = new BackgroundElement(First);

        Assert.Same(background, Modifier.Empty.Then(background));
        Assert.Same(background, background.Then(Modifier.Empty));

        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(Modifier.Empty);
        Assert.Empty(node.Modifiers);
    }

    [Fact]
    public void Set_Draws_Descriptor_Chain_In_Order()
    {
        var node = new ContainerNode(new BoxLayout());
        node.Modifiers.Set(new BackgroundElement(First).Then(new BorderElement(Second)));

        node.Measure(Constraints.Tight(10, 10), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.DrawSelf(list, new DrawContext());

        Assert.Collection(
            list.Ops,
            op => Assert.IsType<FillRoundedRectOp>(op),
            op => Assert.IsType<StrokeRoundedRectOp>(op));
    }

    private sealed class Probe : ModifierNode
    {
        public int Value { get; set; }

        public int ResetCount { get; private set; }

        public override void Reset()
        {
            ResetCount++;
            base.Reset();
        }
    }

    private sealed class ProbeElement : ModifierNodeElement<Probe>
    {
        public ProbeElement(int value)
        {
            Value = value;
        }

        public int Value { get; }

        protected override Probe Create() => new();

        protected override void Update(Probe node) => node.Value = Value;

        public override bool Equals(object? obj) =>
            obj is ProbeElement other && other.Value == Value;

        public override int GetHashCode() => Value;
    }
}
