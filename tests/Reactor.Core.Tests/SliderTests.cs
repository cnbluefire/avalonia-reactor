using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Declarative;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>滑杆契约：指针拖动/完成回调、档位吸附、键盘步进、禁用、语义进度。</summary>
public sealed class SliderTests
{
    [Fact]
    public void Pointer_Press_Jumps_And_Drag_Reports_Values_Then_Finishes()
    {
        var reported = new List<float>();
        var finished = 0;
        SliderState state = null!;
        var host = new SliderHost(0f, v =>
        {
            reported.Add(v);
            state.Value = v;
        }, onValueChangeFinished: () => finished++);
        using var engine = MountSlider(host, null, out var node, out state);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 轨道 10..190：x=100 为中点 0.5，x=190 为端点 1。
        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Send(processor, node, PointerEventType.Move, new Point(190, 12));
        Send(processor, node, PointerEventType.Release, new Point(190, 12));

        Assert.Equal(new[] { 0.5f, 1f }, reported);
        Assert.Equal(1f, state.Value);
        Assert.Equal(1, finished);
    }

    [Fact]
    public void Steps_Snaps_Pointer_Value_To_Grid()
    {
        float? captured = null;
        SliderState state = null!;
        var host = new SliderHost(0f, v =>
        {
            captured = v;
            state.Value = v;
        }, steps: 3);
        using var engine = MountSlider(host, null, out var node, out state);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 原始分数 0.3 吸附到四分位档 0.25。
        Send(processor, node, PointerEventType.Press, new Point(64, 12));

        Assert.Equal(0.25f, captured);
        Assert.Equal(0.25f, state.Value);
    }

    [Fact]
    public void Keyboard_Arrows_Page_Home_End_Step_And_Finish_Each_Change()
    {
        var finished = 0;
        SliderState state = null!;
        var host = new SliderHost(40f, v => state.Value = v, min: 0f, max: 100f,
            onValueChangeFinished: () => finished++);
        using var engine = MountSlider(host, null, out var node, out state);
        Layout(engine.Root!, 200, 24);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));
        Assert.Equal(41f, state.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.PageDown, KeyEventType.KeyDown)));
        Assert.Equal(31f, state.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.End, KeyEventType.KeyDown)));
        Assert.Equal(100f, state.Value);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Home, KeyEventType.KeyDown)));
        Assert.Equal(0f, state.Value);

        Assert.Equal(4, finished);
    }

    [Fact]
    public void Keyboard_At_Bound_Is_Consumed_Without_Callbacks()
    {
        var changes = 0;
        var host = new SliderHost(100f, _ => changes++, min: 0f, max: 100f);
        using var engine = MountSlider(host, null, out var node, out _);
        Layout(engine.Root!, 200, 24);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Disabled_Ignores_Pointer_Keyboard_And_Semantics_SetProgress()
    {
        float? captured = null;
        var host = new SliderHost(0.5f, v => captured = v, enabled: false);
        using var engine = MountSlider(host, null, out var node, out _);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        Send(processor, node, PointerEventType.Press, new Point(100, 12));
        Send(processor, node, PointerEventType.Release, new Point(100, 12));
        Assert.Null(captured);

        var owner = new FocusOwner(engine.Root!);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Right, KeyEventType.KeyDown)));

        var semantics = node.Modifiers.Find<Semantics>();
        Assert.NotNull(semantics);
        Assert.Null(semantics!.SetProgress);
        Assert.Equal(new ProgressBarRangeInfo(0.5f, 0f, 1f), semantics.ProgressBarRangeInfo);
        Assert.Equal(SemanticsRole.Slider, semantics.Role);
    }

    [Fact]
    public void Semantics_SetProgress_Reports_Change_And_Finishes()
    {
        var finished = 0;
        SliderState state = null!;
        var host = new SliderHost(0f, v => state.Value = v, onValueChangeFinished: () => finished++);
        using var engine = MountSlider(host, null, out var node, out state);
        var semantics = node.Modifiers.Find<Semantics>()!;
        var setProgress = semantics.SetProgress!;
        Assert.NotNull(setProgress);

        Assert.True(setProgress(0.7f));
        Assert.Equal(0.7f, state.Value);
        Assert.Equal(1, finished);
        Assert.Equal(0.7f, semantics.ProgressBarRangeInfo!.Value);

        // 同值不再上报（同 Compose：无变化返回 false、不触发完成回调）。
        Assert.False(setProgress(0.7f));
        Assert.Equal(1, finished);
    }

    [Fact]
    public void Value_Setter_Clamps_And_Snaps()
    {
        var host = new SliderHost(0f, _ => { }, min: 0f, max: 10f, steps: 4);
        using var engine = MountSlider(host, null, out var node, out var state);

        state.Value = 99f;
        Assert.Equal(10f, state.Value);

        state.Value = 3.2f;
        Assert.Equal(4f, state.Value);
    }

    [Fact]
    public void Hover_Enlarges_Inner_Only_Over_Thumb_Not_Track()
    {
        // 内点缩放改图层隐式动画：状态只给目标（组件设图层矩阵，绑定器服务端补间），断言同步可见。
        var host = new SliderHost(0.5f, _ => { });
        using var engine = MountSlider(host, null, out var node, out var state);
        Layout(node, 200, 24);
        var processor = new PointerInputEventProcessor();

        // 拇指在值 0.5 处（中心 x=100）；内点常态目标缩放 0.86。
        Assert.Equal(0.86f, state.InnerThumbScale);
        Assert.True(state.InnerThumbFast);

        // 移动到轨道上（远离拇指）：不放大（模板根状态只变色、不缩放）。
        Send(processor, node, PointerEventType.Move, new Point(30, 12));
        Assert.Equal(0.86f, state.InnerThumbScale);

        // 移动到拇指上：目标 1.167 且走正常时长（250ms）。
        Send(processor, node, PointerEventType.Move, new Point(100, 12));
        Assert.Equal(1.167f, state.InnerThumbScale);
        Assert.False(state.InnerThumbFast);

        // 移回轨道：缩回常态（Fast 时长）。
        Send(processor, node, PointerEventType.Move, new Point(30, 12));
        Assert.Equal(0.86f, state.InnerThumbScale);
        Assert.True(state.InnerThumbFast);
    }

    [Fact]
    public void Inner_Dot_Is_Centered_On_Thumb()
    {
        var host = new SliderHost(0.5f, _ => { });
        using var engine = MountSlider(host, null, out var node, out _);
        Layout(engine.Root!, 200, 24);

        // 内点缩放节点本地中心 (6,6) 经坐标变换应落在拇指中心 (100,12)：
        // 偏移量不得被卷入缩放枢轴（偏移与缩放不同节点时才成立）。
        var dot = FindVisualPropertiesNode(engine.Root!);
        Assert.NotNull(dot);
        var center = dot!.Coordinates.LocalToWindow(new Point(6, 6));
        Assert.Equal(100, center.X, 3);
        Assert.Equal(12, center.Y, 3);
    }

    static Node? FindVisualPropertiesNode(Node root)
    {
        if (root.Modifiers.Find<VisualProperties>() is not null)
            return root;

        foreach (var child in root.Children)
        {
            if (FindVisualPropertiesNode(child) is { } found)
                return found;
        }

        return null;
    }

    static ComponentEngine MountSlider(
        SliderHost host, ManualFrameClock? clock,
        out ContainerNode node, out SliderState state)
    {
        var engine = new ComponentEngine(
            host, new FixedTextShaper(), scheduler: new ManualRecomposerScheduler(), frameClock: clock);
        engine.Mount();
        node = FindSlider(engine.Root!);
        state = ((SliderState)node.Modifiers.Find<CustomDrawModifierNode>()!.Holder!);
        return engine;
    }

    static ContainerNode FindSlider(Node root)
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
            float min = 0f, float max = 1f, int steps = 0,
            Action? onValueChangeFinished = null, bool enabled = true)
        {
            Value = value;
            OnValueChange = onValueChange;
            Min = min;
            Max = max;
            Steps = steps;
            OnValueChangeFinished = onValueChangeFinished;
            Enabled = enabled;
        }

        public float Value;
        public Action<float>? OnValueChange;
        public float Min;
        public float Max;
        public int Steps;
        public Action? OnValueChangeFinished;
        public bool Enabled;

        public override ElementTraits Traits =>
            ElementTraits.Composable | ElementTraits.HasDelegates;

        public override Element? Render(RenderContext ctx) =>
            new Controls.Slider(Value, OnValueChange, Min, Max, Steps, OnValueChangeFinished, Enabled);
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
