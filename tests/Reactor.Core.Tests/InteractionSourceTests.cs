using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>交互快照与通用视觉件契约：Clickable 写入三态、视觉节点绘制期读快照、变化自动失效重绘。</summary>
public sealed class InteractionSourceTests
{
    [Fact]
    public void Clickable_Writes_Hover_And_Press_To_Source()
    {
        var source = new InteractionSource();
        var container = MakeContainer(source);
        Layout(container);
        var processor = new PointerInputEventProcessor();

        // 悬停经 Move 合成 Enter（与处理器既有口径一致）。
        Send(processor, container, PointerEventType.Move, new Point(10, 10));
        Assert.True(source.IsHovered);
        Assert.False(source.IsPressed);

        Send(processor, container, PointerEventType.Press, new Point(10, 10));
        Assert.True(source.IsPressed);

        // 按下后移出边界：按下态清除（与 Clickable 自身口径一致；悬停在按下捕获期间保持）。
        Send(processor, container, PointerEventType.Move, new Point(500, 10));
        Assert.False(source.IsPressed);
    }

    [Fact]
    public void StatefulBackground_Resolves_Color_From_Interaction_State()
    {
        var source = new InteractionSource();
        var node = new StatefulBackgroundModifierNode
        {
            Source = source,
            Radius = CornerRadius.All(4),
            ColorResolver = state => state.Pressed ? Color.FromRgb(30, 30, 30)
                : state.Hovered ? Color.FromRgb(20, 20, 20)
                : Color.FromRgb(10, 10, 10),
        };
        var container = MakeContainer(source, node);
        Layout(container);

        Assert.Equal(Color.FromRgb(10, 10, 10), SingleFill(container));

        var processor = new PointerInputEventProcessor();
        Send(processor, container, PointerEventType.Move, new Point(10, 10));
        // 快照变化自动让宿主节点失效（绘制期读即订阅），无需手动 InvalidateDraw。
        Assert.False(container.IsSelfDrawValid);
        Assert.Equal(Color.FromRgb(20, 20, 20), SingleFill(container));

        Send(processor, container, PointerEventType.Press, new Point(10, 10));
        Assert.Equal(Color.FromRgb(30, 30, 30), SingleFill(container));
    }

    [Fact]
    public void FocusRing_Draws_Double_Ring_Only_When_KeyboardFocused()
    {
        var source = new InteractionSource();
        var container = MakeContainer(source, new FocusRingModifierNode { Source = source });
        Layout(container);

        Assert.Empty(DrawOps(container).OfType<StrokeRoundedRectOp>());

        // 逻辑聚焦（点击/编程式）不亮环；只有键盘焦点来源才亮。
        source.SetFocused(true);
        Assert.Empty(DrawOps(container).OfType<StrokeRoundedRectOp>());

        source.SetKeyboardFocused(true);
        var strokes = DrawOps(container).OfType<StrokeRoundedRectOp>().ToList();
        Assert.Equal(2, strokes.Count);
        Assert.Equal(ThemeAmbient.Peek.FocusStrokeColorOuter, SolidOf(strokes[0].Stroke));
        Assert.Equal(ThemeAmbient.Peek.FocusStrokeColorInner, SolidOf(strokes[1].Stroke));
    }

    /// <summary>回归：环的显式来源与节点 Focusable 来源错配（显式来源恒假）时，同链 Focusable 聚焦仍亮环，
    /// 不被 ?? 短路吞掉真值。</summary>
    [Fact]
    public void FocusRing_FallsBack_To_HostFocusable_When_SourceMismatch()
    {
        var container = MakeContainer(new InteractionSource(),
            new FocusRingModifierNode { Source = new InteractionSource() });
        var focusable = new Focusable();
        container.Modifiers.AddPinned(focusable);
        Layout(container);
        var owner = new FocusOwner(container);

        Assert.True(owner.MoveFocus(FocusDirection.Next));
        Assert.Equal(2, DrawOps(container).OfType<StrokeRoundedRectOp>().Count());
    }

    [Fact]
    public void KeyActivate_Fires_On_Space_And_Enter_When_Enabled()
    {
        var activations = 0;
        var container = new ContainerNode(new BoxLayout(), NodeKind.Container);
        container.Modifiers.AddPinned(new Focusable());
        container.Modifiers.AddPinned(new KeyActivateModifierNode { Callback = () => activations++ });
        Layout(container);

        var owner = new FocusOwner(container);
        Assert.True(owner.RequestFocus(container.Modifiers.Find<Focusable>()!));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown)));
        Assert.Equal(2, activations);

        container.Modifiers.Find<KeyActivateModifierNode>()!.Enabled = false;
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Space, KeyEventType.KeyDown)));
        Assert.Equal(2, activations);
    }

    [Fact]
    public void RefreshHover_Moves_Hover_With_Content_Under_Stationary_Cursor()
    {
        var sourceA = new InteractionSource();
        var sourceB = new InteractionSource();
        var itemA = new FixedNode(new Size(100, 36));
        itemA.Modifiers.AddPinned(new Clickable { InteractionSource = sourceA });
        var itemB = new FixedNode(new Size(100, 36));
        itemB.Modifiers.AddPinned(new Clickable { InteractionSource = sourceB });
        var column = new ContainerNode(new ColumnLayout());
        column.Add(itemA, itemB);
        var state = new ScrollState();
        var scroll = new ScrollNode(state);
        scroll.Add(column);

        scroll.Measure(Constraints.Tight(100, 36), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        var processor = new PointerInputEventProcessor();

        Send(processor, scroll, PointerEventType.Move, new Point(10, 10));
        Assert.True(sourceA.IsHovered);
        Assert.False(sourceB.IsHovered);

        // 内容在静止光标下滚动（无 Move 事件）：布局后 RefreshHover 须把悬停纠正到现在位于光标下的项。
        state.ScrollTo(36f);
        scroll.Measure(Constraints.Tight(100, 36), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        processor.RefreshHover(scroll);

        Assert.False(sourceA.IsHovered);
        Assert.True(sourceB.IsHovered);
    }

    [Fact]
    public void Hover_Reaches_Partially_Visible_Edge_Items()
    {
        var sources = new InteractionSource[8];
        var column = new ContainerNode(new ColumnLayout());
        for (var i = 0; i < 8; i++)
        {
            sources[i] = new InteractionSource();
            var item = new FixedNode(new Size(100, 36));
            item.Modifiers.AddPinned(new Clickable { InteractionSource = sources[i] });
            column.Add(item);
        }

        var state = new ScrollState();
        var scroll = new ScrollNode(state);
        scroll.Add(column);
        scroll.Measure(Constraints.Tight(100, 144), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        state.ScrollTo(130f); // 视口露出下半：顶部项 3 只剩 14px、底部项 7 只剩 22px（演示同款偏移）
        scroll.Place(Point.Zero, new PlacementContext());

        var processor = new PointerInputEventProcessor();

        // 光标停在顶部残片上（视口 y=7 → 内容 y=137，属第 3 项 108..144 的可见段）。
        Send(processor, scroll, PointerEventType.Move, new Point(50, 7));
        Assert.True(sources[3].IsHovered, "顶部残片项应悬停");
        Assert.False(sources[4].IsHovered);

        // 光标移到视口底部残片（y=140 → 内容 y=270，属第 7 项 252..288）。
        Send(processor, scroll, PointerEventType.Move, new Point(50, 140));
        Assert.True(sources[7].IsHovered, "底部残片项应悬停");
        Assert.False(sources[3].IsHovered);

        // 滚回顶部（偏移 0）后光标不动：RefreshHover 应纠正到现在位于光标下的第 3 项（y=140 → 第 3 项 108..144 全显）。
        state.ScrollTo(0f);
        scroll.Place(Point.Zero, new PlacementContext());
        processor.RefreshHover(scroll);
        Assert.True(sources[3].IsHovered, "滚动后静止光标应命中新位置的项");
        Assert.False(sources[7].IsHovered);
    }

    [Fact]
    public void Hover_Dispatch_Reentrant_Refresh_Does_Not_Crash()
    {
        // 处理者在 Enter 时同步触发嵌套 RefreshHover（模拟 UpdateTree→RefreshHover 的真实重入链）：
        // 嵌套合成必须被门卫挡下，既不崩溃也不重复分发。
        var source = new InteractionSource();
        var container = MakeContainer(source);
        Layout(container);
        var processor = new PointerInputEventProcessor();
        var reentrant = new PointerHandlerModifierNode
        {
            Handler = (pointerEvent, pass, size) =>
            {
                if (pointerEvent.Type == PointerEventType.Enter && pass == PointerEventPass.Main)
                    processor.RefreshHover(container);
            },
        };
        container.Modifiers.AddPinned(reentrant);

        Send(processor, container, PointerEventType.Move, new Point(10, 10));

        Assert.True(source.IsHovered);
    }

    [Fact]
    public async Task Hover_Draw_Invalidates_After_Wheel_Scroll_Settles()
    {
        // 复现（下拉面板形态）：滚轮滚动停稳后，移动鼠标换项，高亮必须跟随——
        // 合成派发（IsHovered）与绘制失效（节点重绘出悬停底色）两步都要成立。
        var clock = new ManualFrameClock();
        var sources = new InteractionSource[8];
        var items = new ContainerNode[8];
        var column = new ContainerNode(new ColumnLayout());
        for (var i = 0; i < 8; i++)
        {
            sources[i] = new InteractionSource();
            var bg = new StatefulBackgroundModifierNode
            {
                Source = sources[i],
                Radius = CornerRadius.All(4),
                ColorResolver = state => state.Hovered ? Color.FromRgb(20, 20, 20) : Color.FromRgb(10, 10, 10),
            };
            items[i] = MakeContainer(sources[i], bg);
            // MakeContainer 固定高 40，菜单项口径改 36（与面板一致）。
            items[i].Modifiers.Find<SizeModifierNode>()!.Height = 36;
            column.Add(items[i]);
        }

        var state = new ScrollState();
        var scroll = new ScrollNode(state, ScrollOrientation.Vertical, clock);
        scroll.Add(column);
        scroll.Measure(Constraints.Tight(100, 144), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        var processor = new PointerInputEventProcessor();

        // 基线：悬停第 3 项（y=120 落在 108..144），绘制失效且底色切换。
        Send(processor, scroll, PointerEventType.Move, new Point(10, 120));
        Assert.True(sources[3].IsHovered);
        Assert.False(items[3].IsSelfDrawValid);
        Assert.Equal(Color.FromRgb(20, 20, 20), SingleFill(items[3]));
        Assert.True(items[3].IsSelfDrawValid);

        // 滚轮整数格向下滚（偏移 0→64，续行尾步走帧钟）：停稳后宿主 arrange→RefreshHover 纠正悬停。
        processor.Process(scroll, new PointerEvent(
            PointerEventType.Scroll,
            new[]
            {
                new PointerInputChange(
                    1, new Point(10, 120), new Point(10, 120),
                    pressed: false, previousPressed: false,
                    scrollDelta: new Point(0, -1)),
            }));
        for (var i = 0; i < 40 && state.IsScrollInProgress; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }

        Assert.True(Math.Abs(state.Offset - 64) < 1, $"滚轮一格落点应约 64，实际 {state.Offset}");
        scroll.Place(Point.Zero, new PlacementContext());
        processor.RefreshHover(scroll);

        // 内容 y=120+64=184 → 第 5 项（180..216）：滚后纠正到该项，绘制失效且底色切换。
        Assert.True(sources[5].IsHovered, "滚后 RefreshHover 应纠正到光标下项");
        Assert.False(sources[3].IsHovered);
        Assert.False(items[5].IsSelfDrawValid, "滚后纠正的悬停变化必须让目标项绘制失效");
        Assert.Equal(Color.FromRgb(20, 20, 20), SingleFill(items[5]));

        // 停稳后纯鼠标移动换项（y=10 → 内容 74 → 第 2 项）：状态与绘制两边都要跟随。
        Send(processor, scroll, PointerEventType.Move, new Point(10, 10));
        Assert.True(sources[2].IsHovered, "停滚后移动鼠标应把悬停换到新项");
        Assert.False(sources[5].IsHovered);
        Assert.False(items[2].IsSelfDrawValid, "移动换项必须让新项绘制失效");
        Assert.Equal(Color.FromRgb(20, 20, 20), SingleFill(items[2]));
        Assert.Equal(Color.FromRgb(10, 10, 10), SingleFill(items[5]));
    }

    [Fact]
    public void DropShadow_Draws_ShadowOperation_Before_Content()
    {
        var container = new ContainerNode(new BoxLayout(), NodeKind.Container);
        container.Modifiers.AddPinned(new SizeModifierNode(100, 100));
        container.Modifiers.AddPinned(new DropShadow(12, radius: CornerRadius.All(8))
        {
            SourcePolicy = DropShadowSourcePolicy.Rect,
        });
        container.Modifiers.AddPinned(new Background(Color.FromRgb(200, 200, 200)));
        Layout(container);

        // 真阴影单操作（回放层翻译为 BoxShadows 高斯模糊），在背景填充之前发出。
        var ops = DrawOps(container).ToList();
        var shadowOp = Assert.IsType<ShadowRoundedRectOp>(ops[0]);
        var spec = Assert.Single(shadowOp.Shadows);
        Assert.Equal(12, spec.Blur);
        Assert.Equal(0, spec.Color.R);
        Assert.IsType<FillRoundedRectOp>(ops[1]);
    }

    /// <summary>来源策略发射契约：Auto/InheritFromVisualContent 不发矩形 op（渲染层按子树裁决合成），Rect 发。</summary>
    [Fact]
    public void DropShadow_MaskPolicies_EmitNoRectOperation()
    {
        foreach (var policy in new[] { DropShadowSourcePolicy.Auto, DropShadowSourcePolicy.InheritFromVisualContent })
        {
            var container = new ContainerNode(new BoxLayout(), NodeKind.Container);
            container.Modifiers.AddPinned(new SizeModifierNode(100, 100));
            container.Modifiers.AddPinned(new DropShadow(12, radius: CornerRadius.All(8)) { SourcePolicy = policy });
            container.Modifiers.AddPinned(new Background(Color.FromRgb(200, 200, 200)));
            Layout(container);

            Assert.DoesNotContain(DrawOps(container), op => op is ShadowRoundedRectOp);
        }
    }

    [Fact]
    public void EnterExit_ExitDuration_Excludes_Enter_Delay()
    {
        // 延时淡入规格（200ms 时长 + 250ms 延迟）：离场保活只按离场动画本身 200ms，不含入场延迟。
        var node = new EnterExitTransitionNode(Transition.Fade, new TweenSpec<float>(200, 250));
        Assert.Equal(200_000_000L, node.GetExitDurationNanos());
    }

    /// <summary>悬停准入过滤（菜单类浮层打开期间抑制底层悬停）：拒入时不合成 Enter、翻转拒入时补发 Exit、恢复后重新进入。</summary>
    [Fact]
    public void Hover_Filter_Suppresses_Enter_And_Exits_OnFlip()
    {
        var source = new InteractionSource();
        var container = MakeContainer(source);
        Layout(container);
        var processor = new PointerInputEventProcessor();

        Send(processor, container, PointerEventType.Move, new Point(10, 10));
        Assert.True(source.IsHovered);

        var allow = true;
        processor.HoverAllowed = _ => allow;

        allow = false;
        processor.RefreshHover(container);
        Assert.False(source.IsHovered);

        Send(processor, container, PointerEventType.Move, new Point(20, 10));
        Assert.False(source.IsHovered);

        allow = true;
        processor.RefreshHover(container);
        Assert.True(source.IsHovered);
    }

    /// <summary>按下焦点归属：点可聚焦元素聚焦它，点空白（无可聚焦祖先）失焦。</summary>
    [Fact]
    public void PressFocus_ClickFocuses_And_BlankClickClears()
    {
        var source = new InteractionSource();
        var container = MakeContainer(source);
        var focusable = new Focusable();
        container.Modifiers.AddPinned(focusable);
        Layout(container);
        var owner = new FocusOwner(container);
        var processor = new PointerInputEventProcessor();

        Send(processor, container, PointerEventType.Press, new Point(10, 10));
        Assert.True(focusable.IsFocused);

        Send(processor, container, PointerEventType.Release, new Point(10, 10));
        Send(processor, container, PointerEventType.Press, new Point(150, 10));
        Assert.False(focusable.IsFocused);
        Assert.Null(owner.Focused);
    }

    /// <summary>按下焦点归属：点滚动视口内不可聚焦内容时，焦点落到滚动容器本身（祖先可聚焦者）。</summary>
    [Fact]
    public void PressFocus_ScrollContentFocuses_ScrollContainer()
    {
        var item = new FixedNode(new Size(100, 36));
        var column = new ContainerNode(new ColumnLayout());
        column.Add(item);
        var scroll = new ScrollNode(new ScrollState());
        scroll.Add(column);
        scroll.Measure(Constraints.Tight(100, 36), new MeasureContext());
        scroll.Place(Point.Zero, new PlacementContext());
        var processor = new PointerInputEventProcessor();
        var owner = new FocusOwner(scroll);

        var scrollFocusable = scroll.Modifiers.Find<Focusable>();
        Assert.NotNull(scrollFocusable);

        Send(processor, scroll, PointerEventType.Press, new Point(10, 10));

        Assert.True(scrollFocusable!.IsFocused);

        // 滚动容器不是 Tab 停靠点：键盘遍历跳过它（无其他目标时 MoveFocus 落空且不夺走其点击焦点）。
        Assert.False(scrollFocusable.IsTabStop);
        Assert.False(owner.MoveFocus(FocusDirection.Next));
        Assert.True(scrollFocusable.IsFocused);
    }

    static ContainerNode MakeContainer(InteractionSource source, params ModifierNode[] extra)
    {
        var container = new ContainerNode(new BoxLayout(), NodeKind.Container);
        container.Modifiers.AddPinned(new SizeModifierNode(100, 40));
        foreach (var node in extra)
            container.Modifiers.AddPinned(node);

        container.Modifiers.AddPinned(new Clickable { InteractionSource = source });
        return container;
    }

    static Color SingleFill(Node node)
    {
        var fill = Assert.Single(DrawOps(node).OfType<FillRoundedRectOp>());
        return Assert.IsType<SolidColor>(fill.Fill).Color;
    }

    static Color SolidOf(Brush brush) => Assert.IsType<SolidColor>(brush).Color;

    static List<DrawOp> DrawOps(Node node)
    {
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        return new List<DrawOp>(list.Ops);
    }

    static void Layout(Node node)
    {
        node.Measure(Constraints.Tight(100, 40), new MeasureContext());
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
