using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 开关控件契约（组件声明式组装：容器 + 通用绘制/点击/焦点/语义/键盘描述符）：
/// 指针/键盘触发、受控回调、动画终点、禁用、语义状态、悬停滑块动画。
/// 受控回写经宿主组件改 props 模拟父级写值。
/// </summary>
public sealed class ToggleTests
{
    [Fact]
    public async Task Switch_Pointer_Toggles_Via_Callback_And_Animates_To_End()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        bool? captured = null;
        ToggleHost host = null!;
        Action<bool> onChange = null!;
        onChange = v =>
        {
            captured = v;
            UpdateToggle(host, scheduler, ToggleKind.Switch, v, false, true, onChange);
        };
        host = new ToggleHost(ToggleKind.Switch, false, false, true, onChange);
        using var engine = MountToggle(host, scheduler, clock, out var node, out var draw);
        Layout(node, 40, 20);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(20, 10));
        Send(processor, node, PointerEventType.Release, new Point(20, 10));

        Assert.True(captured);
        Assert.True(draw.Checked);

        for (var i = 0; i < 600 && draw.AnimValue < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(1f, draw.AnimValue);
    }

    [Fact]
    public void Release_Outside_Does_Not_Toggle()
    {
        bool? captured = null;
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.Switch, false, false, true, v => captured = v);
        using var engine = MountToggle(host, scheduler, null, out var node, out _);
        Layout(node, 40, 20);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(20, 10));
        Send(processor, node, PointerEventType.Release, new Point(200, 10));

        Assert.Null(captured);
    }

    [Fact]
    public void Keyboard_Space_Toggles_When_Focused()
    {
        bool? captured = null;
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.Checkbox, false, false, true, v => captured = v);
        using var engine = MountToggle(host, scheduler, null, out var node, out _);
        Layout(engine.Root!, 20, 20);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.True(captured);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_And_Keyboard()
    {
        bool? captured = null;
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.Switch, false, false, false, v => captured = v);
        using var engine = MountToggle(host, scheduler, null, out var node, out _);
        Layout(engine.Root!, 40, 20);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(20, 10));
        Send(processor, node, PointerEventType.Release, new Point(20, 10));
        Assert.Null(captured);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Null(captured);
    }

    [Fact]
    public async Task Checkbox_Checkmark_Appears_After_Check_Animates()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        ToggleHost host = null!;
        Action<bool> onChange = null!;
        onChange = v => UpdateToggle(host, scheduler, ToggleKind.Checkbox, v, false, true, onChange);
        host = new ToggleHost(ToggleKind.Checkbox, false, false, true, onChange);
        using var engine = MountToggle(host, scheduler, clock, out var node, out var draw);
        Layout(node, 20, 20);

        // 对勾已拆独立字形元素：几何常驻绘制，未选时仅靠目标透明度 0 不可见。
        var glyph = GlyphNodes(node)[0];
        Assert.Equal(0, glyph.VisualProperties!.Opacity, 3);

        UpdateToggle(host, scheduler, ToggleKind.Checkbox, true, false, true, onChange);
        for (var i = 0; i < 600 && draw.AnimValue < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(1, glyph.VisualProperties!.Opacity, 3);
        // WinUI 对勾是 AnimatedAccept 中心线描边（非字体 ✓、非填充多边形）。
        Assert.Contains(DrawOps(glyph), op => op is StrokePathOp);
    }

    [Fact]
    public async Task Switch_Hover_Grows_Knob_And_Pressed_Widens()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.Switch, false, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, clock, out var node, out var draw);
        Layout(node, 40, 20);
        var processor = new PointerInputEventProcessor();

        static Rect Knob(List<DrawOp> ops) => ops.OfType<FillRoundedRectOp>().Last().Rect;

        Assert.Equal(new Rect(4, 4, 12, 12), Knob(DrawOps(node)));

        // 悬停：滑块 12→14（167ms 补间）。处理器对 Move 合成 Enter（直接发 Enter 不走命中路径）。
        Send(processor, node, PointerEventType.Move, new Point(6, 10));
        for (var i = 0; i < 40 && draw.HoverAnimValue < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(1f, draw.HoverAnimValue);
        Assert.Equal(new Rect(3, 3, 14, 14), Knob(DrawOps(node)));

        // 按下：滑块拉宽到 17×14。
        Send(processor, node, PointerEventType.Press, new Point(6, 10));
        for (var i = 0; i < 40 && draw.HoverAnimValue < 2f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(2f, draw.HoverAnimValue);
        Assert.Equal(new Rect(1.5, 3, 17, 14), Knob(DrawOps(node)));
    }

    [Fact]
    public void Semantics_ToggleState_Follows_Checked()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.RadioButton, false, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, null, out var node, out _);
        var semantics = node.Modifiers.Find<Semantics>();
        Assert.NotNull(semantics);
        Assert.Equal(ToggleableState.Off, semantics!.ToggleableState);
        Assert.Equal(SemanticsRole.RadioButton, semantics.Role);

        UpdateToggle(host, scheduler, ToggleKind.RadioButton, true, false, true, _ => { });
        Assert.Equal(ToggleableState.On, semantics.ToggleableState);
        Assert.Equal(1f, ((ToggleState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!).AnimValue); // 无时钟时直接落终值
    }

    [Fact]
    public void Checkbox_Indeterminate_Semantics_Animation_Dash_And_Activation()
    {
        bool? captured = null;
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.Checkbox, false, false, true, v => captured = v);
        using var engine = MountToggle(host, scheduler, null, out var node, out var draw);
        Layout(node, 20, 20);
        var semantics = node.Modifiers.Find<Semantics>()!;

        UpdateToggle(host, scheduler, ToggleKind.Checkbox, false, true, true, v => captured = v);
        Assert.Equal(ToggleableState.Indeterminate, semantics.ToggleableState);
        Assert.Equal(0.5f, draw.AnimValue);
        // 横杠在独立字形元素（子节点序：对勾、横杠），目标透明度 1。
        var dash = GlyphNodes(node)[1];
        Assert.Equal(1, dash.VisualProperties!.Opacity, 3);
        Assert.NotEmpty(DrawOps(dash).OfType<StrokePathOp>());

        var processor = new PointerInputEventProcessor();
        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        Send(processor, node, PointerEventType.Release, new Point(10, 10));
        Assert.True(captured);

        UpdateToggle(host, scheduler, ToggleKind.Checkbox, true, true, true, v => captured = v);
        Assert.Equal(ToggleableState.Indeterminate, semantics.ToggleableState);

        UpdateToggle(host, scheduler, ToggleKind.Checkbox, true, false, true, v => captured = v);
        Assert.Equal(ToggleableState.On, semantics.ToggleableState);
        Assert.Equal(1f, draw.AnimValue);
    }

    [Fact]
    public void Radio_Unchecked_Pressed_Shows_Pressed_Dot_Then_Gone()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.RadioButton, false, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, null, out var node, out var draw);
        Layout(node, 20, 20);
        var processor = new PointerInputEventProcessor();

        // 未选常态：中心点目标透明度 0，按下小圆点无绘制（独立元素本地 10×10）。
        var glyphs = GlyphNodes(node);
        Assert.Equal(2, glyphs.Count);
        var pressedGlyph = glyphs[1];
        Assert.Equal(0, draw.DotOpacityTarget, 3);
        Assert.DoesNotContain(
            DrawOps(pressedGlyph).OfType<FillRoundedRectOp>(),
            op => op.Rect.Width == 10);

        // 按下未选单选钮：小圆点缩放目标 1（直径 10，Fast 167ms），绘制出现；平移须与缩放同规格保枢轴。
        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        Assert.Equal(1, draw.PressedDotScaleTarget, 3);
        var pressedProps = pressedGlyph.VisualProperties!;
        Assert.Same(pressedProps.ScaleXTransition, pressedProps.TranslationXTransition);
        var pressedDot = DrawOps(pressedGlyph).OfType<FillRoundedRectOp>()
            .Single(op => op.Rect == new Rect(5, 5, 10, 10));
        Assert.Equal(
            ThemeAmbient.Peek.TextOnAccentFillColorPrimary,
            Assert.IsType<SolidColor>(pressedDot.Fill).Color);

        // 松手即消失（缩放目标回 0.4、绘制门控关闭）。
        Send(processor, node, PointerEventType.Release, new Point(10, 10));
        Assert.Equal(0.4, draw.PressedDotScaleTarget, 3);
        Assert.DoesNotContain(
            DrawOps(pressedGlyph).OfType<FillRoundedRectOp>(),
            op => op.Rect.Width == 10);
    }

    [Fact]
    public void Radio_Checked_Hover_Grows_And_Pressed_Shrinks_Glyph()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.RadioButton, true, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, null, out var node, out var draw);
        Layout(node, 20, 20);
        var processor = new PointerInputEventProcessor();

        // 中心点改视觉属性缩放：状态只给目标（常态 1、Fast 时长）。
        Assert.Equal(1, draw.GlyphScaleTarget, 3);
        Assert.True(draw.GlyphFast);
        Assert.Equal(1, draw.DotOpacityTarget, 3);

        // 平移通道须与缩放同规格实例：分解后平移含枢轴补偿，异速会中途漂移、播完才居中。
        var dotProps = GlyphNodes(node)[0].VisualProperties!;
        Assert.Same(dotProps.ScaleXTransition, dotProps.TranslationXTransition);
        Assert.Same(dotProps.ScaleXTransition, dotProps.TranslationYTransition);

        // 悬停已选单选钮：目标 14/12（Normal 250ms）。
        Send(processor, node, PointerEventType.Move, new Point(10, 10));
        Assert.Equal(14.0 / 12, draw.GlyphScaleTarget, 3);
        Assert.False(draw.GlyphFast);

        // 按住已选单选钮：目标缩到 10/12（Normal 250ms）。
        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        Assert.Equal(10.0 / 12, draw.GlyphScaleTarget, 3);
        Assert.False(draw.GlyphFast);

        // 松手仍悬停：回到 14/12。
        Send(processor, node, PointerEventType.Release, new Point(10, 10));
        Assert.Equal(14.0 / 12, draw.GlyphScaleTarget, 3);
        Assert.False(draw.GlyphFast);
    }

    [Fact]
    public void Radio_Glyph_Targets_Stable_Under_Repeated_Refresh()
    {
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.RadioButton, true, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, null, out var node, out var draw);
        Layout(node, 20, 20);
        var processor = new PointerInputEventProcessor();

        // 字形目标为交互快照的纯函数：反复刷新（宿主每帧重组写回路径）下目标恒定，由绑定器按规格单次补间。
        Send(processor, node, PointerEventType.Move, new Point(10, 10));
        for (var i = 0; i < 20; i++)
            draw.RefreshState();
        Assert.Equal(14.0 / 12, draw.GlyphScaleTarget, 3);
        Assert.False(draw.GlyphFast);

        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        for (var i = 0; i < 20; i++)
            draw.RefreshState();
        Assert.Equal(10.0 / 12, draw.GlyphScaleTarget, 3);
    }

    static ComponentEngine MountToggle(
        ToggleHost host, ManualRecomposerScheduler scheduler, ManualFrameClock? clock,
        out ContainerNode node, out ToggleState draw)
    {
        var engine = new ComponentEngine(host, new FixedTextShaper(), scheduler: scheduler, frameClock: clock);
        engine.Mount();
        node = FindToggle(engine.Root!);
        draw = ((ToggleState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);
        return engine;
    }

    static ContainerNode FindToggle(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ToggleState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindToggle(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("开关组装根未找到。");
    }

    static void UpdateToggle(
        ToggleHost host, ManualRecomposerScheduler scheduler,
        ToggleKind kind, bool @checked, bool indeterminate, bool enabled, Action<bool>? onChange)
    {
        host.Kind = kind;
        host.Checked = @checked;
        host.Indeterminate = indeterminate;
        host.Enabled = enabled;
        host.OnChange = onChange;
        host.Refresh!();
        scheduler.RunFrame();
    }

    private sealed record ToggleHost : Element
    {
        public ToggleHost(ToggleKind kind, bool @checked, bool indeterminate, bool enabled, Action<bool>? onChange)
        {
            Kind = kind;
            Checked = @checked;
            Indeterminate = indeterminate;
            Enabled = enabled;
            OnChange = onChange;
        }

        public ToggleKind Kind;
        public bool Checked;
        public bool Indeterminate;
        public bool Enabled;
        public Action<bool>? OnChange;
        public Action? Refresh;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx)
        {
            var (tick, setTick) = ctx.UseState(0);
            Refresh = () => setTick(tick + 1);
            return new Controls.Toggle(Kind, Checked, Indeterminate, Enabled, OnChange);
        }
    }

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return new List<DrawOp>(list.Ops);
    }

    /// <summary>收集子树中带 VisualProperties 的字形节点（文档序：Radio 为中心点/按下点，Checkbox 为对勾/横杠）。</summary>
    static List<Node> GlyphNodes(Node root)
    {
        var list = new List<Node>();
        Collect(root, list);
        return list;

        static void Collect(Node current, List<Node> output)
        {
            if (current.Modifiers.Find<VisualProperties>() is not null)
                output.Add(current);

            foreach (var child in current.Children)
                Collect(child, output);
        }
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
