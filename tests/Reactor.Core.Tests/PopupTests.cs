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
        var (root, host, popupRoot, content, _) = Build(
            placement: FlyoutPlacementMode.BottomEdgeAlignedRight, anchorFullHost: true, onDismiss: () => dismissed++);
        Layout(root);
        LayoutPopup(popupRoot);

        // 宿主占位恒零：内容不在宿主树量测，与摆放无关。
        Assert.Equal(new Size(0, 0), host.MeasuredSize);
        // 摆放由宿主实例统一计算（尺寸入参为含边距的窗口框 120x80，与呈现器口径一致）：
        // 右对齐 x = 200−120+边距×2+OffsetX(10) = 130、y = 0−80+40+10 = −30，
        // 再被钳位（窗口框须留在宿主内：x≤100、y≥20）钳到 (100, 20)。
        var rect = host.ComputePlacement(
            host.AnchorBounds, new Rect(0, 0, 200, 200), popupRoot.MeasuredSize, null);
        Assert.Equal(100, rect.X);
        Assert.Equal(20, rect.Y);
    }

    [Fact]
    public void Outside_Press_In_PopupTree_Dismisses()
    {
        var dismissed = 0;
        var (_, _, popupRoot, _, _) = Build(onDismiss: () => dismissed++);
        LayoutPopup(popupRoot);
        var processor = new PointerInputEventProcessor();

        // 内容范围 (20, +offsets... 见 Build：边距 20，内容占 (20,20) 起 80x40；
        // 按下点 (5,5) 落在内容外（阴影边距区）且在内容根界内 → 请求关闭并消费。
        Press(processor, popupRoot, new Point(5, 5));

        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void Inside_Press_Does_Not_Dismiss()
    {
        var dismissed = 0;
        var (_, _, popupRoot, _, _) = Build(onDismiss: () => dismissed++);
        LayoutPopup(popupRoot);
        var processor = new PointerInputEventProcessor();

        Press(processor, popupRoot, new Point(40, 40));

        Assert.Equal(0, dismissed);
    }

    [Fact]
    public void Outside_Press_Ignored_When_DismissOnOutsideClick_False()
    {
        var dismissed = 0;
        var (_, host, popupRoot, _, underLog) = Build(onDismiss: () => dismissed++, dismissOnOutsideClick: false);
        LayoutPopup(popupRoot);

        Press(new PointerInputEventProcessor(), popupRoot, new Point(5, 5));

        Assert.Equal(0, dismissed);
        Assert.NotNull(host);
        Assert.Empty(underLog);
    }

    [Fact]
    public void Escape_Dismisses_When_Focus_Inside_Popup()
    {
        var dismissed = 0;
        var (_, _, popupRoot, content, _) = Build(onDismiss: () => dismissed++);
        LayoutPopup(popupRoot);

        var focusable = new Focusable();
        content.Modifiers.Add(focusable);
        var owner = new FocusOwner(popupRoot);
        Assert.True(owner.RequestFocus(focusable));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void Closed_Popup_Does_Not_Block_Underlying()
    {
        var dismissed = 0;
        var (root, host, popupRoot, _, underLog) = Build(onDismiss: () => dismissed++, withContent: false);
        Layout(root);

        Assert.Equal(new Size(0, 0), host.MeasuredSize);
        Assert.Empty(host.Children);
        Assert.Empty(popupRoot.Children);

        Press(new PointerInputEventProcessor(), root, new Point(100, 100));

        Assert.Equal(0, dismissed);
        Assert.Contains(underLog, e => e.Pass == PointerEventPass.Main && e.Type == PointerEventType.Press);
    }

    /// <summary>
    /// 回归（M68）：浮层打开不得撑开宿主布局——占位实例在 Column 里恒零尺寸，
    /// 下方兄弟位置开/关全程不变（旧同实例模型下右键菜单曾把下方内容顶下去）。
    /// </summary>
    [Fact]
    public void Open_Popup_Does_Not_Push_Siblings_In_Column()
    {
        var (host, popupRoot) = PopupNode.CreatePair();
        host.OnDismissRequest = () => { };
        popupRoot.Add(new FixedNode(new Size(80, 96)));

        var above = new FixedNode(new Size(50, 20));
        var below = new FixedNode(new Size(50, 20));
        var column = new ContainerNode(new ColumnLayout());
        column.Add(above, host, below);
        Layout(column);

        Assert.Equal(new Size(0, 0), host.MeasuredSize);
        Assert.Equal(20, below.Position.Y);

        // 内容根在独立树量测/摆放后，宿主布局仍不变。
        LayoutPopup(popupRoot);
        Layout(column);
        Assert.Equal(new Size(0, 0), host.MeasuredSize);
        Assert.Equal(20, below.Position.Y);
    }

    static (ContainerNode Root, PopupNode Host, PopupNode PopupRoot, FixedNode Content, List<(PointerEventPass Pass, PointerEventType Type)> UnderLog)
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
        var (host, popupRoot) = PopupNode.CreatePair();
        host.PlacementMode = placement;
        host.OffsetX = 10;
        host.OffsetY = 10;
        host.DismissOnOutsideClick = dismissOnOutsideClick;
        host.OnDismissRequest = onDismiss;
        // 阴影边距 20：内容根界内有内容外区域，外点判定可测。
        host.ShadowMargin = 20;
        if (withContent)
            popupRoot.Add(content);

        // 锚点兄弟节点：默认零尺寸点锚（左上角），全宿主锚时占满根。
        var anchor = new FixedNode(anchorFullHost ? new Size(200, 200) : new Size(0, 0));
        host.AnchorNodeOverride = anchor;

        var root = new ContainerNode(new BoxLayout());
        root.Add(under, anchor, host);
        return (root, host, popupRoot, content, underLog);
    }

    static void LayoutPopup(Node popupRoot)
    {
        popupRoot.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popupRoot.Place(Point.Zero, new PlacementContext());
    }

    [Fact]
    public void HostTree_ZeroSize_And_Content_NotMeasured()
    {
        var (root, host, popupRoot, content, _) = Build(onDismiss: () => { });
        Layout(root);

        Assert.Equal(PopupRole.Host, host.Role);
        Assert.Equal(PopupRole.ContentRoot, popupRoot.Role);
        Assert.Equal(new Size(0, 0), host.MeasuredSize);
        Assert.Empty(host.Children);
        Assert.Equal(new Size(0, 0), content.Size);
    }

    [Fact]
    public void PopupRoot_Measures_Content_At_Origin_And_Fires_FirstMeasure()
    {
        var (host, popup) = PopupNode.CreatePair();
        var content = new FixedNode(new Size(80, 40));
        popup.Add(content);
        var fired = 0;
        host.OnFirstPopupMeasure = () => fired++;

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popup.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(80, 40), popup.MeasuredSize);
        Assert.Equal(new Point(0, 0), content.Position);
        Assert.Equal(1, fired);

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        Assert.Equal(1, fired);
    }

    [Fact]
    public void PopupRoot_ShadowMargin_Inflates_Root_And_Offsets_Content()
    {
        var (host, popup) = PopupNode.CreatePair();
        host.ShadowMargin = 12;
        var content = new FixedNode(new Size(80, 40));
        popup.Add(content);

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popup.Place(Point.Zero, new PlacementContext());

        // 弹窗树总尺寸 = 内容 + 2×边距，内容落在 (12, 12)（阴影画到面板外不被窗界裁）。
        Assert.Equal(new Size(104, 64), popup.MeasuredSize);
        Assert.Equal(new Point(12, 12), content.Position);
        Assert.Equal(new Rect(12, 12, 80, 40), popup.ContentBounds);
        Assert.Equal(new Rect(12, 12, 80, 40), host.ContentBounds);
    }

    [Fact]
    public void AnchorBounds_Uses_Dropdown_Anchor_Or_Root()
    {
        var anchor = new FixedNode(new Size(50, 20));
        var (popup, popupRoot) = PopupNode.CreatePair();
        popupRoot.Add(new FixedNode(new Size(80, 40)));
        var dropdown = new DropdownMenuNode();
        dropdown.Add(anchor, popup);
        var root = new ContainerNode(new BoxLayout());
        root.Add(dropdown);
        Layout(root);
        Assert.Equal(new Rect(0, 0, 50, 20), popup.AnchorBounds);

        var (root2, standalone, _, _, _) = Build(onDismiss: () => { });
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

    /// <summary>
    /// 回归：含阴影边距的窗口框翻面到锚上方时，面板边须贴合锚边（下方放置天然贴合）——
    /// 过去按窗口框贴锚，面板距点击点空出两倍边距（右键菜单翻面时菜单悬空）。
    /// </summary>
    [Fact]
    public void ComputePlacement_FlippedAbove_PanelFlushToAnchor_Despite_ShadowMargin()
    {
        var popup = new PopupNode { PlacementMode = FlyoutPlacementMode.Top, ShadowMargin = 12 };
        // 锚点 (28,476)、内容框 157x96（含边距，面板 133x72）：下方放不下（476+96 &gt; 500）→ 翻面。
        var rect = popup.ComputePlacement(
            new Rect(28, 476, 0, 0), new Rect(0, 0, 900, 500), new Size(157, 96), null);

        // 窗口框顶 = 476 − 96 + 24 = 404；面板底 = 404 + 72 = 476 = 锚边（贴合，无空隙）。
        Assert.Equal(404, rect.Y);
        Assert.Equal(476, rect.Y + 96 - 24);

        // 锚点贴近宿主底边（483）：翻面矩形仍须贴合，末尾钳位不得按窗口框语义把它拉回（实测 411 被钳到 404 的回归）。
        var nearBottom = popup.ComputePlacement(
            new Rect(164, 483, 0, 0), new Rect(0, 0, 900, 500), new Size(157, 96), null);
        Assert.Equal(411, nearBottom.Y);
        Assert.Equal(483, nearBottom.Y + 96 - 24);

        // Bottom 模式（常态在锚上方）同样贴合；Right 模式横向同理。
        var bottom = new PopupNode { PlacementMode = FlyoutPlacementMode.Bottom, ShadowMargin = 12 };
        var rectB = bottom.ComputePlacement(
            new Rect(28, 200, 40, 20), new Rect(0, 0, 900, 500), new Size(157, 96), null);
        Assert.Equal(200, rectB.Y + 96 - 24);

        var right = new PopupNode { PlacementMode = FlyoutPlacementMode.Right, ShadowMargin = 12 };
        var rectR = right.ComputePlacement(
            new Rect(200, 100, 50, 20), new Rect(0, 0, 900, 500), new Size(157, 96), null);
        Assert.Equal(200, rectR.X + 157 - 24);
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
