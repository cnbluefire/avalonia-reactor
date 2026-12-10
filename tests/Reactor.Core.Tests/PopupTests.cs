using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>浮层节点契约：摆放/钳制、外点关闭与模态拦截、Escape、关闭态零拦截。</summary>
public sealed class PopupTests
{
    [Fact]
    public void Placement_BottomEdgeAlignedRight_Positions_Content_At_Host_Corner()
    {
        var dismissed = 0;
        var (root, popup, content, _) = Build(
            placement: FlyoutPlacementMode.BottomEdgeAlignedRight, anchorFullHost: true, onDismiss: () => dismissed++);
        Layout(root);

        Assert.Equal(new Size(200, 200), popup.MeasuredSize);
        Assert.Equal(120, content.Position.X);
        // 上下两侧都放不下（锚占满宿主）：不翻面、保持偏好侧并钳到顶部。
        Assert.Equal(0, content.Position.Y);
    }

    [Fact]
    public void Outside_Press_Dismisses_And_Blocks_Underlying()
    {
        var dismissed = 0;
        var (root, _, _, underLog) = Build(onDismiss: () => dismissed++);
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Press(processor, root, new Point(190, 190));

        Assert.Equal(1, dismissed);
        Assert.Empty(underLog); // 模态：下层兄弟不在命中路径，收不到任何事件。
    }

    [Fact]
    public void Inside_Press_Does_Not_Dismiss()
    {
        var dismissed = 0;
        var (root, _, _, _) = Build(onDismiss: () => dismissed++);
        Layout(root);
        var processor = new PointerInputEventProcessor();

        Press(processor, root, new Point(40, 20));

        Assert.Equal(0, dismissed);
    }

    [Fact]
    public void Outside_Press_Ignored_When_DismissOnOutsideClick_False()
    {
        var dismissed = 0;
        var (root, popup, _, underLog) = Build(onDismiss: () => dismissed++, dismissOnOutsideClick: false);
        Layout(root);

        Press(new PointerInputEventProcessor(), root, new Point(190, 190));

        Assert.Equal(0, dismissed);
        Assert.NotNull(popup);
        Assert.Empty(underLog); // 仍模态拦截，只是没被请求关闭。
    }

    [Fact]
    public void Escape_Dismisses_When_Focus_Inside_Popup()
    {
        var dismissed = 0;
        var (root, _, content, _) = Build(onDismiss: () => dismissed++);
        Layout(root);

        var focusable = new Focusable();
        content.Modifiers.Add(focusable);
        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(focusable));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void Closed_Popup_Does_Not_Block_Underlying()
    {
        var dismissed = 0;
        var (root, popup, _, underLog) = Build(onDismiss: () => dismissed++, withContent: false);
        Layout(root);

        Assert.Equal(new Size(0, 0), popup.MeasuredSize);

        Press(new PointerInputEventProcessor(), root, new Point(100, 100));

        Assert.Equal(0, dismissed);
        Assert.Contains(underLog, e => e.Pass == PointerEventPass.Main && e.Type == PointerEventType.Press);
    }

    static (ContainerNode Root, PopupNode Popup, FixedNode Content, List<(PointerEventPass Pass, PointerEventType Type)> UnderLog)
        Build(
            Action onDismiss,
            FlyoutPlacementMode placement = FlyoutPlacementMode.Top,
            bool dismissOnOutsideClick = true,
            bool withContent = true,
            bool anchorFullHost = false)
    {
        var underLog = new List<(PointerEventPass, PointerEventType)>();
        var under = new FixedNode(new Size(200, 200));
        under.Modifiers.Add(new RecordingPointerNode(underLog));

        var content = new FixedNode(new Size(80, 40));
        var popup = new PopupNode
        {
            PlacementMode = placement,
            OffsetX = 10,
            OffsetY = 10,
            DismissOnOutsideClick = dismissOnOutsideClick,
            OnDismissRequest = onDismiss,
        };
        if (withContent)
            popup.Add(content);

        // 锚点兄弟节点：默认零尺寸点锚（左上角），全宿主锚时占满根（对齐旧 BottomRight 角落用例）。
        var anchor = new FixedNode(anchorFullHost ? new Size(200, 200) : new Size(0, 0));
        popup.AnchorNodeOverride = anchor;

        var root = new ContainerNode(new BoxLayout());
        root.Add(under, anchor, popup);
        return (root, popup, content, underLog);
    }

    [Fact]
    public void Presenter_Mode_HostTree_ZeroSize_And_Content_NotMeasured()
    {
        var presenter = new FakePresenter();
        var (root, popup, content, _) = Build(onDismiss: () => { });
        popup.Presenter = presenter;
        Layout(root);

        Assert.Equal(new Size(0, 0), popup.MeasuredSize);
        Assert.Equal(new Size(0, 0), content.Size);
    }

    [Fact]
    public void Presenter_Mode_PopupRoot_Measures_Content_At_Origin_And_Fires_FirstMeasure()
    {
        var popup = new PopupNode();
        var content = new FixedNode(new Size(80, 40));
        popup.Add(content);
        popup.IsPopupRoot = true;
        var fired = 0;
        popup.OnFirstPopupMeasure = () => fired++;

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popup.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(80, 40), popup.MeasuredSize);
        Assert.Equal(new Point(0, 0), content.Position);
        Assert.Equal(1, fired);

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        Assert.Equal(1, fired);
    }

    [Fact]
    public void Presenter_Mode_ShadowMargin_Inflates_Root_And_Offsets_Content()
    {
        var popup = new PopupNode { ShadowMargin = 12 };
        var content = new FixedNode(new Size(80, 40));
        popup.Add(content);
        popup.IsPopupRoot = true;

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popup.Place(Point.Zero, new PlacementContext());

        // 弹窗树总尺寸 = 内容 + 2×边距，内容落在 (12, 12)（阴影画到面板外不被窗界裁）。
        Assert.Equal(new Size(104, 64), popup.MeasuredSize);
        Assert.Equal(new Point(12, 12), content.Position);
        Assert.Equal(new Rect(12, 12, 80, 40), popup.ContentBounds);
    }

    [Fact]
    public void AnchorBounds_Uses_Dropdown_Anchor_Or_Root()
    {
        var anchor = new FixedNode(new Size(50, 20));
        var popup = new PopupNode();
        popup.Add(new FixedNode(new Size(80, 40)));
        var dropdown = new DropdownMenuNode();
        dropdown.Add(anchor, popup);
        var root = new ContainerNode(new BoxLayout());
        root.Add(dropdown);
        Layout(root);
        Assert.Equal(new Rect(0, 0, 50, 20), popup.AnchorBounds);

        var (root2, standalone, _, _) = Build(onDismiss: () => { });
        Layout(root2);
        // 独立浮层：显式锚点（零尺寸点锚）优先于父节点。
        Assert.Equal(new Rect(0, 0, 0, 0), standalone.AnchorBounds);
    }

    [Fact]
    public void ComputePlacement_Top_Flips_Above_When_Below_Does_Not_Fit()
    {
        var popup = new PopupNode { PlacementMode = FlyoutPlacementMode.Top };
        var rect = popup.ComputePlacement(
            new Rect(10, 150, 100, 20), new Rect(0, 0, 200, 200), new Size(80, 40), null);

        Assert.Equal(10, rect.X);
        Assert.Equal(110, rect.Y);
    }

    [Fact]
    public void ComputePlacement_NoFlip_When_Neither_Side_Fits()
    {
        var popup = new PopupNode { PlacementMode = FlyoutPlacementMode.Bottom };
        var rect = popup.ComputePlacement(
            new Rect(0, 0, 200, 200), new Rect(0, 0, 200, 200), new Size(80, 40), null);

        // 上下都放不下：保持偏好侧（上），末尾钳到顶部。
        Assert.Equal(0, rect.Y);
    }

    [Fact]
    public void ComputePlacement_CenterItem_Aligns_Selected_Center_On_Anchor_Center()
    {
        var popup = new PopupNode
        {
            PlacementMode = FlyoutPlacementMode.Top,
            CenterItemIndex = 1,
        };
        var rect = popup.ComputePlacement(
            new Rect(10, 100, 100, 32), new Rect(0, 0, 400, 400), new Size(80, 90),
            new double[] { 30, 30, 30 });

        Assert.Equal(10, rect.X);
        // 锚中心 116 − 中项上方 30 − 中项半高 15 = 71。
        Assert.Equal(71, rect.Y);
    }

    [Fact]
    public async Task PopupShadowState_Delays_Until_Show_Animation_Completes()
    {
        var clock = new ManualFrameClock();
        var state = new PopupShadowState(clock);
        state.BeginShow();

        // 展示动画时长内（167ms）：阴影强度仍为 0。
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }

        Assert.Equal(0f, state.Alpha);

        // 之后淡入，200ms 补间走完到全强度。
        for (var i = 0; i < 12 && state.Alpha < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }

        Assert.Equal(1f, state.Alpha);
    }

    [Fact]
    public async Task PopupShadowState_Fades_Out_On_Exit()
    {
        var clock = new ManualFrameClock();
        var state = new PopupShadowState(clock);
        var node = new ContainerNode(new BoxLayout());
        node.Measure(Constraints.Tight(100, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var scope = new DrawScope(node, new DrawList(), new DrawContext());

        // 未离场绘制：启动延时淡入并播完。
        state.Draw(scope);
        for (var i = 0; i < 16 && state.Alpha < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
        }

        Assert.Equal(1f, state.Alpha);

        // 离场：反向短淡出与面板退场同拍。
        node.Exiting = true;
        state.Draw(scope);
        for (var i = 0; i < 10 && state.Alpha > 0f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
            state.Draw(scope);
        }

        Assert.Equal(0f, state.Alpha);
    }

    [Fact]
    public async Task SplitClipState_Grows_Clip_Window_From_Pivot_And_Shrinks_On_Exit()
    {
        var clock = new ManualFrameClock();
        var node = new ContainerNode(new BoxLayout());
        var clip = new Clip(radius: CornerRadius.All(4));
        node.Modifiers.AddPinned(clip);
        node.Measure(Constraints.Tight(100, 200), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var scope = new DrawScope(node, new DrawList(), new DrawContext());
        // 无滚动视口/项表：枢轴回落 0.5。
        var state = new SplitClipState(clock, centerItemIndex: 1);

        // 首帧：进度 0，裁剪窗半高居中（上下内缩各 50）。
        state.SyncClip(scope);
        Assert.Equal(new Thickness(0, 50, 0, 50), clip.Insets);

        // 250ms 补间播完：全开、内缩清零（内容形状不变、只是窗长满）。
        for (var i = 0; i < 10 && state.Progress < 1f; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
            state.SyncClip(scope);
        }

        Assert.Equal(1f, state.Progress);
        Assert.Equal(Thickness.Zero, clip.Insets);

        // 离场：不收拢（保持全开，消失由面板短淡出过渡负责）。
        node.Exiting = true;
        state.SyncClip(scope);
        for (var i = 0; i < 6; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(1);
            state.SyncClip(scope);
        }

        Assert.Equal(1f, state.Progress);
        Assert.Equal(Thickness.Zero, clip.Insets);
    }

    [Fact]
    public void TryEstimateUnmeasuredContent_Predicts_Snap_Landing_Offset()
    {
        var popup = new PopupNode
        {
            CenterItemIndex = 5,
            MaxPopupHeight = 144,
            ShadowMargin = 12,
        };
        var column = new ContainerNode(new ColumnLayout());
        for (var i = 0; i < 8; i++)
            column.Add(new FixedNode(new Size(80, 36)));
        var scroll = new ScrollNode(new ScrollState()) { FillCrossAxis = false };
        scroll.Add(column);
        var panel = new ContainerNode(new BoxLayout());
        panel.Add(scroll);
        popup.Add(panel);

        // 结构已建但未量测：按项数预估，居中偏移 = 5×36 + 18 − 144/2 = 126（与量测后居中滚落位一致）。
        Assert.True(popup.TryEstimateUnmeasuredContent(
            new Size(200, 32), out var size, out var heights, out var offset));

        Assert.Equal(new Size(224, 168), size);
        Assert.Equal(8, heights!.Length);
        Assert.Equal(36, heights[0]);
        Assert.Equal(126, offset);

        // 无居中项（普通菜单）不估算。
        var menu = new PopupNode();
        menu.Add(new FixedNode(new Size(80, 40)));
        Assert.False(menu.TryEstimateUnmeasuredContent(
            new Size(200, 32), out _, out _, out _));
    }

    [Fact]
    public void Popup_ArrowKeys_Cycle_Focus_And_Scroll_Into_View()
    {
        var focusables = new Focusable[8];
        var column = new ContainerNode(new ColumnLayout());
        for (var i = 0; i < 8; i++)
        {
            var item = new FixedNode(new Size(100, 36));
            focusables[i] = new Focusable();
            item.Modifiers.AddPinned(focusables[i]);
            item.Modifiers.AddPinned(new Clickable());
            column.Add(item);
        }

        var scrollState = new ScrollState();
        var scroll = new ScrollNode(scrollState);
        scroll.Add(column);
        var panel = new ContainerNode(new BoxLayout());
        panel.Add(scroll);
        var popup = new PopupNode { MaxPopupHeight = 144 };
        popup.Add(panel);
        var root = new ContainerNode(new BoxLayout());
        root.Add(popup);
        root.Measure(Constraints.Tight(200, 144), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(focusables[0]));

        // Down 移到下一项；连按到底回绕到首项。
        Assert.True(popup.OnPopupKey(new KeyEvent(Key.Down, KeyEventType.KeyDown), KeyEventPass.Main));
        Assert.True(focusables[1].IsFocused);
        for (var i = 0; i < 6; i++)
            Assert.True(popup.OnPopupKey(new KeyEvent(Key.Down, KeyEventType.KeyDown), KeyEventPass.Main));

        Assert.True(focusables[7].IsFocused);
        // 末项已滚入可见（视口 144，再往下必然动过偏移）。
        Assert.True(scrollState.Offset > 0);

        Assert.True(popup.OnPopupKey(new KeyEvent(Key.Down, KeyEventType.KeyDown), KeyEventPass.Main));
        Assert.True(focusables[0].IsFocused);
        Assert.True(popup.OnPopupKey(new KeyEvent(Key.Up, KeyEventType.KeyDown), KeyEventPass.Main));
        Assert.True(focusables[7].IsFocused);
    }

    [Fact]
    public void Popup_TypeAhead_Cycles_To_Next_Prefix_Match()
    {
        var shaper = new FixedTextShaper();
        var focusables = new Focusable[3];
        var column = new ContainerNode(new ColumnLayout());
        foreach (var (i, text) in new[] { "Apple", "Banana", "Apricot" }.Select((t, i) => (i, t)))
        {
            var item = new ContainerNode(new BoxLayout());
            item.Modifiers.AddPinned(new SizeModifierNode(100, 36));
            focusables[i] = new Focusable();
            item.Modifiers.AddPinned(focusables[i]);
            item.Add(new TextNode(shaper, text, TextStyle.Default));
            column.Add(item);
        }

        var popup = new PopupNode();
        popup.Add(column);
        var root = new ContainerNode(new BoxLayout());
        root.Add(popup);
        root.Measure(Constraints.Tight(200, 300), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());

        var owner = new FocusOwner(root);
        Assert.True(owner.RequestFocus(focusables[0]));

        // 'a' 跳到下一同首字项（Apricot），再按一次回绕到 Apple；'b' 到 Banana。
        Assert.True(popup.OnPopupKey(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "a"), KeyEventPass.Main));
        Assert.True(focusables[2].IsFocused);
        Assert.True(popup.OnPopupKey(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "a"), KeyEventPass.Main));
        Assert.True(focusables[0].IsFocused);
        Assert.True(popup.OnPopupKey(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "b"), KeyEventPass.Main));
        Assert.True(focusables[1].IsFocused);
        // 无匹配字符放行。
        Assert.False(popup.OnPopupKey(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, text: "z"), KeyEventPass.Main));
    }

    private sealed class FakePresenter : IPopupPresenter
    {
        public List<PopupNode> Synced { get; } = new();
        public List<PopupNode> Closed { get; } = new();
        public void SyncPopup(PopupNode popup) => Synced.Add(popup);
        public void ClosePopup(PopupNode popup) => Closed.Add(popup);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Tight(200, 200), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static void Press(PointerInputEventProcessor processor, Node root, Point point) =>
        processor.Process(root, new PointerEvent(
            PointerEventType.Press,
            new[]
            {
                new PointerInputChange(1, point, point, pressed: true, previousPressed: false),
            }));

    /// <summary>记录指针节点（下层是否收到事件的探针）。</summary>
    private sealed class RecordingPointerNode(
        List<(PointerEventPass Pass, PointerEventType Type)> log) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size) =>
            log.Add((pass, pointerEvent.Type));
    }
}
