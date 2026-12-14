using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>标签契约：激活触发、选中语义与指示条、禁用、行选择组。</summary>
public sealed class TabTests
{
    [Fact]
    public void Pointer_Click_Activates_And_Release_Outside_Does_Not()
    {
        var clicks = 0;
        var (engine, node) = MakeTab(selected: false, onClick: () => clicks++);
        using var _ = engine;
        Layout(node, 72, 34);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(36, 17));
        Send(processor, node, PointerEventType.Release, new Point(36, 17));
        Assert.Equal(1, clicks);

        Send(processor, node, PointerEventType.Press, new Point(36, 17));
        Send(processor, node, PointerEventType.Release, new Point(300, 17));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Keyboard_Space_Activates_When_Focused()
    {
        var clicks = 0;
        var (engine, node) = MakeTab(selected: false, onClick: () => clicks++);
        using var _ = engine;
        Layout(engine.Root!, 72, 34);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_And_Keyboard()
    {
        var clicks = 0;
        var (engine, node) = MakeTab(selected: false, onClick: () => clicks++, enabled: false);
        using var _ = engine;
        Layout(engine.Root!, 72, 34);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(36, 17));
        Send(processor, node, PointerEventType.Release, new Point(36, 17));
        Assert.Equal(0, clicks);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void Selected_Syncs_Semantics_And_Draws_Bottom_Indicator()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new TabHost(selected: true, onClick: null);
        using var engine = MountTab(host, scheduler, out var node);
        Layout(node, 72, 34);

        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.Equal(SemanticsRole.Tab, semantics.Role);
        Assert.True(semantics.Configuration.Get(SemanticsProperties.Selected));

        var fills = DrawOps(node).OfType<FillRoundedRectOp>().ToList();
        var indicator = Assert.Single(fills);
        Assert.Equal(3, indicator.Rect.Height);
        Assert.Equal(31, indicator.Rect.Y);

        host.Selected = false;
        host.Refresh!();
        scheduler.RunFrame();
        Assert.False(semantics.Configuration.Get(SemanticsProperties.Selected));
        Assert.DoesNotContain(DrawOps(node).OfType<FillRoundedRectOp>(), f => f.Rect.Height == 3);
    }

    [Fact]
    public void TabRow_Measures_Row_And_Marks_Selectable_Group()
    {
        var engine = new ComponentEngine(
            new TabRowHost(), new FixedTextShaper(), scheduler: new ManualRecomposerScheduler());
        using var _ = engine;
        engine.Mount();
        var row = FindSelectableGroup(engine.Root!);

        row.Measure(Constraints.Loose(500, 100), new MeasureContext());

        // TabRow 样式间距 0：总宽 = 两标签量测宽之和（内边距 16×2 + 文本宽）。
        var expected = row.Children.Sum(c => c.MeasuredSize.Width);
        Assert.Equal(expected, row.Size.Width);
        Assert.True(row.Modifiers.Find<Semantics>()!.SelectableGroup);
    }

    static ContainerNode FindSelectableGroup(Node node)
    {
        if (node.Modifiers.Find<Semantics>()?.SelectableGroup == true)
            return Assert.IsType<ContainerNode>(node);

        foreach (var child in node.Children)
        {
            try { return FindSelectableGroup(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到 SelectableGroup 行容器。");
    }

    static (ComponentEngine Engine, ContainerNode Node) MakeTab(bool selected, Action? onClick, bool enabled = true)
    {
        var host = new TabHost(selected, onClick, enabled);
        var engine = MountTab(host, new ManualRecomposerScheduler(), out var node);
        return (engine, node);
    }

    static ComponentEngine MountTab(
        TabHost host, ManualRecomposerScheduler scheduler, out ContainerNode node)
    {
        var engine = new ComponentEngine(host, new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        node = FindTab(engine.Root!);
        return engine;
    }

    static ContainerNode FindTab(Node root)
    {
        if (root.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.ControlRenders.TabState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindTab(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("标签组装根未找到。");
    }

    private sealed record TabHost : Element, IComposableElement, IHasDelegatesElement
    {
        public TabHost(bool selected, Action? onClick, bool enabled = true)
        {
            Selected = selected;
            OnClick = onClick;
            Enabled = enabled;
        }

        public bool Selected;
        public Action? OnClick;
        public bool Enabled;
        public Action? Refresh;


        public override Element? Render(RenderContext ctx)
        {
            var (tick, setTick) = ctx.UseState(0);
            Refresh = () => setTick(tick + 1);
            return new Controls.Tab(Selected, OnClick, Enabled, new Element[] { new Box { Modifier = new SizeElement(40, 10) } });
        }
    }

    private sealed record TabRowHost : Element, IComposableElement, IHasDelegatesElement
    {

        public override Element? Render(RenderContext ctx) =>
            new Controls.SelectorBar(new[] { "甲", "乙" }, 0, _ => { }, Style: SelectorBarStyle.TabRow);
    }

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return new List<DrawOp>(list.Ops);
    }

    static void Layout(Node node, double width, double height)
    {
        node.Measure(Constraints.Tight(width, height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
    }

    static void Send(PointerInputEventProcessor processor, Node root, PointerEventType type, Point position) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            }));
}
