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

        var before = DrawOps(node);
        Assert.DoesNotContain(before, op => op is StrokePathOp);

        UpdateToggle(host, scheduler, ToggleKind.Checkbox, true, false, true, onChange);
        for (var i = 0; i < 600 && draw.AnimValue < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        var after = DrawOps(node);
        // WinUI 对勾是 AnimatedAccept 中心线描边（非字体 ✓、非填充多边形）。
        Assert.Contains(after, op => op is StrokePathOp);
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
        Assert.NotEmpty(DrawOps(node).OfType<StrokePathOp>());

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
    public async Task Radio_Unchecked_Pressed_Shows_Pressed_Dot_Then_Gone()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.RadioButton, false, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, clock, out var node, out var draw);
        Layout(node, 20, 20);
        var processor = new PointerInputEventProcessor();

        // 未选常态：只有外圈填充，没有 10px 中心小圆点。
        Assert.DoesNotContain(
            DrawOps(node).OfType<FillRoundedRectOp>(),
            op => op.Rect.Width == 10);

        // 按下未选单选钮：出现 PressedCheckGlyph 小圆点（4->10，Fast 167ms）。
        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        for (var i = 0; i < 40 && draw.PressedGlyphAnimValue < 10f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(10f, draw.PressedGlyphAnimValue);
        var pressedDot = DrawOps(node).OfType<FillRoundedRectOp>()
            .Single(op => op.Rect == new Rect(5, 5, 10, 10));
        Assert.Equal(
            ThemeAmbient.Peek.TextOnAccentFillColorPrimary,
            Assert.IsType<SolidColor>(pressedDot.Fill).Color);

        // 松手即消失（直径回落到 4）。
        Send(processor, node, PointerEventType.Release, new Point(10, 10));
        Assert.Equal(4f, draw.PressedGlyphAnimValue);
        Assert.DoesNotContain(
            DrawOps(node).OfType<FillRoundedRectOp>(),
            op => op.Rect.Width == 10);
    }

    [Fact]
    public async Task Radio_Checked_Hover_Grows_And_Pressed_Shrinks_Glyph()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.RadioButton, true, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, clock, out var node, out var draw);
        Layout(node, 20, 20);
        var processor = new PointerInputEventProcessor();

        Assert.Equal(12f, draw.GlyphAnimValue);

        // 悬停已选单选钮：中心点 12->14（Normal 250ms）。
        Send(processor, node, PointerEventType.Move, new Point(10, 10));
        for (var i = 0; i < 40 && draw.GlyphAnimValue < 14f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(14f, draw.GlyphAnimValue);

        // 按住已选单选钮：中心点缩小到 10（Normal 250ms）。
        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        for (var i = 0; i < 40 && draw.GlyphAnimValue > 10f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(10f, draw.GlyphAnimValue);

        // 松手仍悬停：回到 14。
        Send(processor, node, PointerEventType.Release, new Point(10, 10));
        for (var i = 0; i < 40 && draw.GlyphAnimValue < 14f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(14f, draw.GlyphAnimValue);
    }

    [Fact]
    public async Task Radio_Glyph_Animation_Not_Restarted_By_Repeated_Refresh()
    {
        var clock = new ManualFrameClock();
        var scheduler = new ManualRecomposerScheduler();
        var host = new ToggleHost(ToggleKind.RadioButton, true, false, true, _ => { });
        using var engine = MountToggle(host, scheduler, clock, out var node, out var draw);
        Layout(node, 20, 20);
        var processor = new PointerInputEventProcessor();

        // 悬停放大期间每帧反复刷新状态（模拟宿主每帧重组走参数写回路径）：
        // 动画不得被反复重启，320ms 内应完成 12->14。
        Send(processor, node, PointerEventType.Move, new Point(10, 10));
        for (var i = 0; i < 20; i++)
        {
            draw.RefreshState();
            clock.Advance(16_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(14f, draw.GlyphAnimValue);

        // 按住期间同样反复刷新：应缩到 10。
        Send(processor, node, PointerEventType.Press, new Point(10, 10));
        for (var i = 0; i < 20; i++)
        {
            draw.RefreshState();
            clock.Advance(16_000_000);
            await Task.Delay(2);
        }

        Assert.Equal(10f, draw.GlyphAnimValue);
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

    private sealed class ToggleHost : Component
    {
        private readonly ToggleComponent _toggle = new();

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

        public override Element Render()
        {
            var (tick, setTick) = UseState(0);
            Refresh = () => setTick(tick + 1);
            return new ComponentElement<ToggleProps>(_toggle,
                new ToggleProps(Kind, Checked, Indeterminate, Enabled, OnChange));
        }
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
