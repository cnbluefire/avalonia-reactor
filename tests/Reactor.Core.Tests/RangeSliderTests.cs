using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>双端滑杆契约：就近选拇指拖动、不交叉、双拇指键盘与语义、档位吸附、禁用。</summary>
public sealed class RangeSliderTests
{
    [Fact]
    public void Press_Selects_Nearest_Thumb_And_Drag_Moves_It()
    {
        var reported = new List<(float Start, float End)>();
        var finished = 0;
        RangeSliderState state = null!;
        var host = new RangeSliderHost(20f, 80f, (s, e) =>
        {
            reported.Add((s, e));
            state.StartValue = s;
            state.EndValue = e;
        }, min: 0f, max: 100f, onValueChangeFinished: () => finished++);
        using var engine = MountRangeSlider(host, null, out var node, out state);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 拇指中心：起 46、止 154。x=180 就近结束拇指，值 170/180*100≈94.4。
        Send(processor, node, PointerEventType.Press, new Point(180, 12));
        Send(processor, node, PointerEventType.Move, new Point(10, 12));
        Send(processor, node, PointerEventType.Release, new Point(10, 12));

        Assert.Equal(2, reported.Count);
        Assert.Equal((20f, reported[0].End), reported[0]);
        Assert.InRange(reported[0].End, 94f, 95f);
        // 拖回左侧不得越过起始拇指。
        Assert.Equal((20f, 20f), reported[1]);
        Assert.Equal(1, finished);
    }

    [Fact]
    public void Start_Thumb_Cannot_Cross_End_Thumb()
    {
        (float Start, float End)? captured = null;
        RangeSliderState state = null!;
        var host = new RangeSliderHost(30f, 60f, (s, e) =>
        {
            captured = (s, e);
            state.StartValue = s;
            state.EndValue = e;
        }, min: 0f, max: 100f);
        using var engine = MountRangeSlider(host, null, out var node, out state);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // x=30 就近起始拇指（中心 64），拖到最右端 200：停在结束拇指 60。
        Send(processor, node, PointerEventType.Press, new Point(30, 12));
        Send(processor, node, PointerEventType.Release, new Point(30, 12));
        Send(processor, node, PointerEventType.Press, new Point(60, 12));
        Send(processor, node, PointerEventType.Move, new Point(200, 12));

        Assert.Equal((60f, 60f), captured);
    }

    [Fact]
    public void Keyboard_Moves_Focused_Thumb_To_Bounds()
    {
        var finished = 0;
        RangeSliderState state = null!;
        var host = new RangeSliderHost(20f, 80f, (s, e) =>
        {
            state.StartValue = s;
            state.EndValue = e;
        }, min: 0f, max: 100f, onValueChangeFinished: () => finished++);
        using var engine = MountRangeSlider(host, null, out var node, out state);
        Layout(engine.Root!, 200, 24);

        var owner = new FocusOwner(engine.Root!);
        var focusables = node.Children.Select(c => c.Modifiers.Find<Focusable>()).Where(f => f is not null).ToList();
        Assert.Equal(2, focusables.Count);
        Assert.True(owner.RequestFocus(focusables[0]!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Home, KeyEventType.KeyDown)));
        Assert.Equal(0f, state.StartValue);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.Equal(80f, state.StartValue);
        Assert.Equal(2, finished);

        Assert.True(owner.RequestFocus(focusables[1]!));
        // 结束拇指当前 80、起始拇指已顶到 80：PageDown 被钳在起始拇指处（不交叉），值不变但事件仍被消费。
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(80f, state.EndValue);
        Assert.Equal(2, finished);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));
        Assert.Equal(81f, state.EndValue);
        Assert.Equal(3, finished);
    }

    [Fact]
    public void Steps_Snaps_Both_Thumbs()
    {
        (float Start, float End)? captured = null;
        RangeSliderState state = null!;
        var host = new RangeSliderHost(0f, 100f, (s, e) =>
        {
            captured = (s, e);
            state.StartValue = s;
            state.EndValue = e;
        }, min: 0f, max: 100f, steps: 3);
        using var engine = MountRangeSlider(host, null, out var node, out state);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 结束拇指中心 190；x=180 原始值 94.4 吸附到 100（与当前值相同，不上报）。
        Send(processor, node, PointerEventType.Press, new Point(180, 12));
        Assert.Null(captured);
        Send(processor, node, PointerEventType.Release, new Point(180, 12));

        // 起始拇指中心 10；按下 x=100 原始 50 吸附到 50（档位 0/25/50/75/100）。
        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Assert.Equal((50f, 100f), captured);
    }

    [Fact]
    public void Semantics_Each_Thumb_Has_Its_Own_Range_And_SetProgress()
    {
        RangeSliderState state = null!;
        var host = new RangeSliderHost(20f, 80f, (s, e) =>
        {
            state.StartValue = s;
            state.EndValue = e;
        }, min: 0f, max: 100f);
        using var engine = MountRangeSlider(host, null, out var node, out state);

        // 两拇指为内部子节点，各自一份语义（同节点两份配置会在语义树构建时键冲突）；
        // 后两个子节点为双内点（无语义），与 Slider 同形。
        Assert.Equal(4, node.Children.Count);
        var startSemantics = node.Children[0].Modifiers.Find<Semantics>()!;
        var endSemantics = node.Children[1].Modifiers.Find<Semantics>()!;

        Assert.Equal(new ProgressBarRangeInfo(20f, 0f, 80f), startSemantics.ProgressBarRangeInfo);
        Assert.Equal(new ProgressBarRangeInfo(80f, 20f, 100f), endSemantics.ProgressBarRangeInfo);

        Assert.True(startSemantics.SetProgress!(50f));
        Assert.Equal(50f, state.StartValue);

        // 结束拇指不得被设到起始拇指之下（钳到起始拇指值 50，与当前结束值 80 不同 -> 无变化上报为 false）。
        // 注：此处先把结束拇指设到 50，再重复设 50 应返回 false。
        Assert.True(endSemantics.SetProgress!(50f));
        Assert.Equal(50f, state.EndValue);
        Assert.False(endSemantics.SetProgress!(50f));
    }

    [Fact]
    public void Disabled_Ignores_Pointer_Keys_And_Semantics()
    {
        var changes = 0;
        var host = new RangeSliderHost(20f, 80f, (_, _) => changes++, min: 0f, max: 100f, enabled: false);
        using var engine = MountRangeSlider(host, null, out var node, out _);
        Layout(engine.Root!, 200, 24);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Send(processor, node, PointerEventType.Release, new Point(100, 12));
        Assert.Equal(0, changes);

        var owner = new FocusOwner(engine.Root!);
        var focusable = node.Children[0].Modifiers.Find<Focusable>()!;
        Assert.True(owner.RequestFocus(focusable));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));

        foreach (var semantics in node.Children.Select(c => c.Modifiers.Find<Semantics>()).Where(s => s is not null))
            Assert.Null(semantics!.SetProgress);
    }

    [Fact]
    public void Value_Setters_Clamp_Against_Other_Thumb()
    {
        var host = new RangeSliderHost(30f, 60f, (_, _) => { }, min: 0f, max: 100f);
        using var engine = MountRangeSlider(host, null, out var node, out var state);

        state.StartValue = 90f;
        Assert.Equal(60f, state.StartValue);

        state.EndValue = 10f;
        Assert.Equal(60f, state.EndValue);
    }

    [Fact]
    public void Semantics_Tree_Builds_With_Two_Thumb_Nodes()
    {
        var host = new RangeSliderHost(20f, 80f, (_, _) => { }, min: 0f, max: 100f);
        using var engine = MountRangeSlider(host, null, out var node, out _);
        var root = engine.Root!;
        root.Measure(Constraints.Tight(200, 24), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        // 语义树构建不得因两拇指键冲突抛错，且两个拇指各成一节点（回归 Demo 崩溃）。
        var owner = new SemanticsOwner(root);
        var sliders = owner.AllNodes
            .Where(n => n.Config.TryGet(SemanticsProperties.ProgressBarRangeInfo, out _))
            .ToList();
        Assert.Equal(2, sliders.Count);
    }

    [Fact]
    public void Hover_Enlarges_Only_Thumb_Under_Pointer()
    {
        // 内点缩放改视觉属性通道：状态只给目标（组件设层矩阵，绑定器服务端补间），断言同步可见。
        var host = new RangeSliderHost(20f, 80f, (_, _) => { }, min: 0f, max: 100f);
        using var engine = MountRangeSlider(host, null, out var node, out var state);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 移动到轨道中段（远离两拇指）：都不放大（目标缩放 0.86、Fast 时长）。
        Send(processor, node, PointerEventType.Move, new Point(100, 12));
        Assert.Equal(0.86f, state.InnerScaleFor(0));
        Assert.Equal(0.86f, state.InnerScaleFor(1));
        Assert.True(state.InnerFastFor(0));
        Assert.True(state.InnerFastFor(1));

        // 移动到结束拇指（中心 x≈153）：只放大结束拇指（目标 1.167、正常时长）。
        Send(processor, node, PointerEventType.Move, new Point(153, 12));
        Assert.Equal(1.167f, state.InnerScaleFor(1));
        Assert.False(state.InnerFastFor(1));
        Assert.Equal(0.86f, state.InnerScaleFor(0));
        Assert.True(state.InnerFastFor(0));

        // 双内点本地中心 (6,6) 经坐标变换应落在各自拇指中心 (46.6,12) / (153.4,12)。
        var dots = new List<Node>();
        CollectVisualPropertiesNodes(engine.Root!, dots);
        Assert.Equal(2, dots.Count);
        var startCenter = dots[0].Coordinates.LocalToWindow(new Point(6, 6));
        var endCenter = dots[1].Coordinates.LocalToWindow(new Point(6, 6));
        Assert.Equal(46.6, startCenter.X, 3);
        Assert.Equal(12, startCenter.Y, 3);
        Assert.Equal(153.4, endCenter.X, 3);
        Assert.Equal(12, endCenter.Y, 3);
    }

    [Fact]
    public void Focus_Ring_Spans_Whole_Control()
    {
        var host = new RangeSliderHost(20f, 80f, (_, _) => { }, min: 0f, max: 100f);
        using var engine = MountRangeSlider(host, null, out var node, out _);
        Layout(engine.Root!, 200, 24);

        var owner = new FocusOwner(engine.Root!);
        var startFocusable = node.Children[0].Modifiers.Find<Focusable>()!;
        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.True(startFocusable.IsKeyboardFocused);

        var list = new DrawList();
        node.Draw(list, new DrawContext());
        var ring = list.Ops.OfType<StrokeRoundedRectOp>().Single(op => op.Rect == new Rect(-1, -1, 202, 26));
        Assert.NotNull(ring);
    }

    static void CollectVisualPropertiesNodes(Node root, List<Node> output)
    {
        if (root.Modifiers.Find<VisualProperties>() is not null)
            output.Add(root);

        foreach (var child in root.Children)
            CollectVisualPropertiesNodes(child, output);
    }

    static ComponentEngine MountRangeSlider(
        RangeSliderHost host, ManualFrameClock? clock,
        out ContainerNode node, out RangeSliderState state)
    {
        var engine = new ComponentEngine(
            host, new FixedTextShaper(), scheduler: new ManualRecomposerScheduler(), frameClock: clock);
        engine.Mount();
        node = FindRangeSlider(engine.Root!);
        state = ((RangeSliderState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);
        return engine;
    }

    static ContainerNode FindRangeSlider(Node root)
    {
        if (root.Modifiers.Find<CustomDrawModifierNode>()?.Holder is RangeSliderState)
            return (ContainerNode)root;

        foreach (var child in root.Children)
        {
            try { return FindRangeSlider(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("双端滑杆组装根未找到。");
    }

    private sealed class RangeSliderHost : Component
    {
        private readonly RangeSliderComponent _rangeSlider = new();

        public RangeSliderHost(
            float startValue, float endValue, Action<float, float>? onValueChange,
            float min = 0f, float max = 1f, int steps = 0,
            Action? onValueChangeFinished = null, bool enabled = true)
        {
            StartValue = startValue;
            EndValue = endValue;
            OnValueChange = onValueChange;
            Min = min;
            Max = max;
            Steps = steps;
            OnValueChangeFinished = onValueChangeFinished;
            Enabled = enabled;
        }

        public float StartValue;
        public float EndValue;
        public Action<float, float>? OnValueChange;
        public float Min;
        public float Max;
        public int Steps;
        public Action? OnValueChangeFinished;
        public bool Enabled;

        public override Element Render() =>
            new ComponentElement<RangeSliderProps>(_rangeSlider,
                new RangeSliderProps(StartValue, EndValue, OnValueChange, Min, Max, Steps, OnValueChangeFinished, Enabled));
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
