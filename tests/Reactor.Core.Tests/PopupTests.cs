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
    /// <summary>外距环带判定：装饰边距内侧为内容矩形（WinUI 窗口化内距口径），环带与界外均不算内容点。</summary>
    [Fact]
    public void ContainsContentPoint_ExcludesDecorationInsetsRing()
    {
        var state = new PopupState { DecorationInsets = ThemeShadow.WindowedPopupExtent };
        var bounds = new Rect(0, 0, 220, 190);

        // 内侧矩形左上 (10,2)、右下不含 (220−10, 190−18)。
        Assert.True(state.ContainsContentPoint(bounds, new Point(10, 2)));
        Assert.True(state.ContainsContentPoint(bounds, new Point(209, 171)));
        Assert.False(state.ContainsContentPoint(bounds, new Point(9, 50)));
        Assert.False(state.ContainsContentPoint(bounds, new Point(50, 1)));
        Assert.False(state.ContainsContentPoint(bounds, new Point(210, 50)));
        Assert.False(state.ContainsContentPoint(bounds, new Point(50, 172)));
        Assert.False(state.ContainsContentPoint(bounds, new Point(0, 0)));

        // 零外距则整界即内容矩形（左上含、右下界外不含）。
        var bare = new PopupState();
        Assert.True(bare.ContainsContentPoint(bounds, new Point(0, 0)));
        Assert.True(bare.ContainsContentPoint(bounds, new Point(219, 189)));
        Assert.False(bare.ContainsContentPoint(bounds, new Point(220, 190)));
    }

    [Fact]
    public void Placement_BottomEdgeAlignedRight_Positions_Content_At_Host_Corner()
    {
        var dismissed = 0;
        var (root, anchorMod, anchorNode, popupRoot, content, _) = Build(
            placement: FlyoutPlacementMode.BottomEdgeAlignedRight, anchorFullHost: true, onDismiss: () => dismissed++);
        Layout(root);
        LayoutPopup(popupRoot);

        // 锚点是真实宿主节点（占满根），与摆放无关；内容不在宿主树量测。
        Assert.Equal(new Size(200, 200), anchorNode.MeasuredSize);
        // 摆放由锚 modifier 统一计算：右对齐 x = 200−80+OffsetX(10) = 130 → 钳到 120；
        // 内容在上方 y = 0−40+10 = −30 → 钳到 0（锚占满宿主时上下都不放下，靠钳位）。
        var rect = anchorMod.ComputePlacement(
            anchorMod.ResolveAnchorBounds(), new Rect(0, 0, 200, 200), popupRoot.MeasuredSize, null);
        Assert.Equal(120, rect.X);
        Assert.Equal(0, rect.Y);
    }

    [Fact]
    public void Outside_Press_In_PopupTree_Dismisses()
    {
        var dismissed = 0;
        var (_, _, _, popupRoot, _, _) = Build(onDismiss: () => dismissed++);
        LayoutPopup(popupRoot);

        // 内容界 (0,0,80,40)：界外按下经内容根 Initial 处理器判定 → 请求关闭。
        popupRoot.OnPopupPointer(
            new PointerEvent(PointerEventType.Press,
                new[] { new PointerInputChange(1, new Point(100, 100), new Point(100, 100), pressed: true, previousPressed: false) }),
            PointerEventPass.Initial, popupRoot.MeasuredSize);

        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void Inside_Press_Does_Not_Dismiss()
    {
        var dismissed = 0;
        var (_, _, _, popupRoot, _, _) = Build(onDismiss: () => dismissed++);
        LayoutPopup(popupRoot);

        popupRoot.OnPopupPointer(
            new PointerEvent(PointerEventType.Press,
                new[] { new PointerInputChange(1, new Point(40, 20), new Point(40, 20), pressed: true, previousPressed: false) }),
            PointerEventPass.Initial, popupRoot.MeasuredSize);

        Assert.Equal(0, dismissed);
    }

    [Fact]
    public void Outside_Press_Ignored_When_LightDismissDisabled()
    {
        var dismissed = 0;
        var (_, anchorMod, _, popupRoot, _, underLog) = Build(onDismiss: () => dismissed++, dismissOnOutsideClick: false);
        LayoutPopup(popupRoot);

        popupRoot.OnPopupPointer(
            new PointerEvent(PointerEventType.Press,
                new[] { new PointerInputChange(1, new Point(100, 100), new Point(100, 100), pressed: true, previousPressed: false) }),
            PointerEventPass.Initial, popupRoot.MeasuredSize);

        Assert.Equal(0, dismissed);
        Assert.NotNull(anchorMod);
        Assert.Empty(underLog);
    }

    [Fact]
    public void Escape_Dismisses_When_Focus_Inside_Popup()
    {
        var dismissed = 0;
        var (_, _, _, popupRoot, content, _) = Build(onDismiss: () => dismissed++);
        LayoutPopup(popupRoot);

        var focusable = new Focusable();
        content.Modifiers.Add(focusable);
        var owner = new FocusOwner(popupRoot);
        Assert.True(owner.RequestFocus(focusable));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(1, dismissed);
    }

    [Fact]
    public void Escape_Ignored_When_LightDismissDisabled()
    {
        var dismissed = 0;
        var (_, _, _, popupRoot, content, _) = Build(onDismiss: () => dismissed++, dismissOnOutsideClick: false);
        LayoutPopup(popupRoot);

        var focusable = new Focusable();
        content.Modifiers.Add(focusable);
        var owner = new FocusOwner(popupRoot);
        Assert.True(owner.RequestFocus(focusable));

        // 轻触关闭关着时 Escape 不关、也不消费（放行给上层）。
        Assert.False(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(0, dismissed);
    }

    [Fact]
    public void Escape_Closes_NestedPopup_When_OwnerChainLightDismissEnabled()
    {
        // 子菜单自身轻Dismiss 关、父级开：焦点在子级内容内时 Escape 借链上开关先关子级。
        var parentMod = new PopupAnchorModifierNode();
        var childDismissed = 0;
        var childMod = new PopupAnchorModifierNode();
        childMod.State.IsLightDismissEnabled = false;
        childMod.State.OwnerAnchor = parentMod;
        childMod.State.OnDismissRequest = () => childDismissed++;
        var content = new ContainerNode(new FixedSize(80, 40));
        childMod.ContentRoot.Add(content);
        LayoutPopup(childMod.ContentRoot);

        var focusable = new Focusable();
        content.Modifiers.Add(focusable);
        var owner = new FocusOwner(childMod.ContentRoot);
        Assert.True(owner.RequestFocus(focusable));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(1, childDismissed);
    }

    [Fact]
    public void Escape_Closes_DeepestLevel_First_When_Focus_In_Parent()
    {
        // 三级链（手动配对）：L3/L2 轻Dismiss 关、L1 开；焦点在 L1 内容内（悬停开窗不移焦的形态）。
        // Escape 应逐级先关 L3 → L2 → L1，不一次全关。
        var dismissals = new List<int>();
        PopupAnchorModifierNode MakeLevel(PopupAnchorModifierNode? owner, int id, bool lightDismiss)
        {
            var mod = new PopupAnchorModifierNode();
            mod.State.IsLightDismissEnabled = lightDismiss;
            mod.State.OwnerAnchor = owner;
            mod.State.OnDismissRequest = () =>
            {
                dismissals.Add(id);
                // 模拟声明层翻转摘除内容（HasContent 转假，下一级 Escape 才轮到上层）
                while (mod.ContentRoot.Children.Count > 0)
                    mod.ContentRoot.Children.RemoveAt(0);
            };
            mod.ContentRoot.Add(new ContainerNode(new FixedSize(80, 40)));
            return mod;
        }

        var l1 = MakeLevel(null, 1, true);
        var l2 = MakeLevel(l1, 2, false);
        var l3 = MakeLevel(l2, 3, false);

        var item2 = new ContainerNode(new FixedSize(60, 20));
        item2.Modifiers.Add(l2);
        l1.ContentRoot.Children[0].Add(item2);
        var item3 = new ContainerNode(new FixedSize(60, 20));
        item3.Modifiers.Add(l3);
        l2.ContentRoot.Children[0].Add(item3);
        LayoutPopup(l1.ContentRoot);

        var focusable = new Focusable();
        l1.ContentRoot.Children[0].Modifiers.Add(focusable);
        var owner = new FocusOwner(l1.ContentRoot);
        Assert.True(owner.RequestFocus(focusable));

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(new[] { 3 }, dismissals);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(new[] { 3, 2 }, dismissals);

        Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Escape, KeyEventType.KeyDown)));
        Assert.Equal(new[] { 3, 2, 1 }, dismissals);
    }

    [Fact]
    public void Close_Restores_PreviousFocus()
    {
        // 非陷阱浮层：打开沿记此前焦点（经跨树桥），内容撤下（关）后焦点恢复到它。
        var hostRoot = new ContainerNode(new BoxLayout());
        var hostFocusable = new Focusable();
        var hostNode = new ContainerNode(new FixedSize(50, 20));
        hostNode.Modifiers.AddPinned(hostFocusable);
        hostRoot.Add(hostNode);

        var popupMod = new PopupAnchorModifierNode();
        var anchorNode = new ContainerNode(new FixedSize(50, 20));
        anchorNode.Modifiers.Add(popupMod);
        hostRoot.Add(anchorNode);
        var owner = new FocusOwner(hostRoot);
        FocusOwner.Registry.Remove(popupMod.ContentRoot);
        FocusOwner.Registry.Add(popupMod.ContentRoot, owner);
        popupMod.State.CaptureExternalFocus = () => owner.Focused;

        var popupFocusable = new Focusable();
        var content = new ContainerNode(new FixedSize(80, 40));
        content.Modifiers.Add(popupFocusable);
        popupMod.ContentRoot.Add(content);

        Assert.True(owner.RequestFocus(hostFocusable));
        LayoutPopup(popupMod.ContentRoot);
        Assert.True(popupFocusable.RequestFocus());
        Assert.True(popupFocusable.IsFocused);

        popupMod.ContentRoot.Children.Remove(content);
        LayoutPopup(popupMod.ContentRoot);

        Assert.False(popupFocusable.IsFocused);
        Assert.True(hostFocusable.IsFocused);
    }

    [Fact]
    public void Closed_Popup_Does_Not_Block_Underlying()
    {
        var dismissed = 0;
        var (root, anchorMod, anchorNode, popupRoot, _, underLog) = Build(onDismiss: () => dismissed++, withContent: false);
        Layout(root);

        // 默认点锚尺寸为零；关闭态内容根无子节点。
        Assert.Equal(new Size(0, 0), anchorNode.MeasuredSize);
        Assert.Empty(popupRoot.Children);
        Assert.False(anchorMod.HasContent);

        Press(new PointerInputEventProcessor(), root, new Point(100, 100));

        Assert.Equal(0, dismissed);
        Assert.Contains(underLog, e => e.Pass == PointerEventPass.Main && e.Type == PointerEventType.Press);
    }

    /// <summary>
    /// 回归（M68/M69）：浮层打开不得撑开宿主布局——内容在独立弹窗树，锚点节点在 Column 里
    /// 只占自身尺寸，下方兄弟位置开/关全程不变（旧同实例模型下右键菜单曾把下方内容顶下去）。
    /// </summary>
    [Fact]
    public void Open_Popup_Does_Not_Push_Siblings_In_Column()
    {
        var anchorMod = new PopupAnchorModifierNode();
        anchorMod.State.OnDismissRequest = () => { };
        anchorMod.ContentRoot.Add(new FixedNode(new Size(80, 96)));
        var anchorNode = new FixedNode(new Size(0, 0));
        anchorNode.Modifiers.Add(anchorMod);

        var above = new FixedNode(new Size(50, 20));
        var below = new FixedNode(new Size(50, 20));
        var column = new ContainerNode(new ColumnLayout());
        column.Add(above, anchorNode, below);
        Layout(column);

        Assert.Equal(new Size(0, 0), anchorNode.MeasuredSize);
        Assert.Equal(20, below.Position.Y);

        // 内容根在独立树量测/摆放后，宿主布局仍不变。
        LayoutPopup(anchorMod.ContentRoot);
        Layout(column);
        Assert.Equal(new Size(0, 0), anchorNode.MeasuredSize);
        Assert.Equal(20, below.Position.Y);
    }

    static (ContainerNode Root, PopupAnchorModifierNode AnchorMod, FixedNode AnchorNode, PopupNode PopupRoot, FixedNode Content, List<(PointerEventPass Pass, PointerEventType Type)> UnderLog)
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
        var anchorMod = new PopupAnchorModifierNode();
        anchorMod.State.PlacementMode = placement;
        anchorMod.State.OffsetX = 10;
        anchorMod.State.OffsetY = 10;
        anchorMod.State.IsLightDismissEnabled = dismissOnOutsideClick;
        anchorMod.State.OnDismissRequest = onDismiss;
        if (withContent)
            anchorMod.ContentRoot.Add(content);

        // 锚点节点：默认零尺寸（左上角点锚），全宿主锚时占满根；modifier 挂在它身上。
        var anchor = new FixedNode(anchorFullHost ? new Size(200, 200) : new Size(0, 0));
        anchor.Modifiers.Add(anchorMod);

        var root = new ContainerNode(new BoxLayout());
        root.Add(under, anchor);
        return (root, anchorMod, anchor, anchorMod.ContentRoot, content, underLog);
    }

    static void LayoutPopup(Node popupRoot)
    {
        popupRoot.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popupRoot.Place(Point.Zero, new PlacementContext());
    }

    [Fact]
    public void HostTree_AnchorMeasuresOwnSize_And_Content_NotMeasured()
    {
        var (root, anchorMod, anchorNode, popupRoot, content, _) = Build(onDismiss: () => { });
        Layout(root);

        Assert.Equal(new Size(0, 0), anchorNode.MeasuredSize);
        Assert.True(anchorMod.HasContent);
        Assert.Single(popupRoot.Children);
        Assert.Equal(new Size(0, 0), content.Size);
    }

    [Fact]
    public void PopupRoot_Measures_Content_At_Origin_And_Fires_FirstMeasure()
    {
        var anchorMod = new PopupAnchorModifierNode();
        var popup = anchorMod.ContentRoot;
        var content = new FixedNode(new Size(80, 40));
        popup.Add(content);
        var fired = 0;
        anchorMod.State.OnFirstPopupMeasure = () => fired++;

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popup.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(80, 40), popup.MeasuredSize);
        Assert.Equal(new Point(0, 0), content.Position);
        Assert.Equal(1, fired);

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        Assert.Equal(1, fired);
    }

    [Fact]
    public void PopupRoot_Measures_ContentIncludingItsOwnDecorationPadding()
    {
        // 装饰归内容：内容自带 Padding 时量测尺寸即含装饰空间，根不额外膨胀。
        var anchorMod = new PopupAnchorModifierNode();
        var popup = anchorMod.ContentRoot;
        var content = new FixedNode(new Size(80, 40));
        var padded = new ContainerNode(new BoxLayout());
        padded.Modifiers.Set(new PaddingElement(new Thickness(12, 12, 12, 12)));
        padded.Add(content);
        popup.Add(padded);

        popup.Measure(Constraints.Loose(200, 200), new MeasureContext());
        popup.Place(Point.Zero, new PlacementContext());

        Assert.Equal(new Size(104, 64), popup.MeasuredSize);
        Assert.Equal(new Point(12, 12), content.Position);
        Assert.Equal(new Rect(0, 0, 104, 64), popup.ContentBounds);
    }

    [Fact]
    public void ResolveAnchorBounds_Uses_AnchorNode_Or_PointAnchor()
    {
        var anchor = new FixedNode(new Size(50, 20));
        var anchorMod = new PopupAnchorModifierNode();
        anchor.Modifiers.Add(anchorMod);
        anchorMod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var root = new ContainerNode(new BoxLayout());
        root.Add(anchor);
        Layout(root);
        Assert.Equal(new Rect(0, 0, 50, 20), anchorMod.ResolveAnchorBounds());

        var (_, standaloneMod, _, _, _, _) = Build(onDismiss: () => { });
        // 零尺寸点锚节点：锚矩形即其自身（原点零尺寸）。
        Assert.Equal(new Rect(0, 0, 0, 0), standaloneMod.ResolveAnchorBounds());

        // 点锚：父级结果坐标 + 点击点（零尺寸）。
        var pointMod = new PopupAnchorModifierNode();
        pointMod.State.AnchorPointLocal = new Point(30, 40);
        var hostNode = new FixedNode(new Size(50, 20));
        hostNode.Modifiers.Add(pointMod);
        var outer = new ContainerNode(new BoxLayout());
        outer.Add(hostNode);
        Layout(outer);
        Assert.Equal(new Rect(30, 40, 0, 0), pointMod.ResolveAnchorBounds());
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
    /// 回归：翻面到锚上方时内容边须贴合锚边；贴近底边的锚点翻面后不得被末尾钳位拉回
    ///（内容尺寸已含装饰空间，定位按量测尺寸，下方/上方天然一致）。
    /// </summary>
    [Fact]
    public void ComputePlacement_FlippedAbove_ContentFlushToAnchor()
    {
        var popup = new PopupNode { PlacementMode = FlyoutPlacementMode.Top };
        // 锚点 (28,476)、内容 157x96：下方放不下（476+96 > 500）→ 翻面，内容底 = 476 贴合。
        var rect = popup.ComputePlacement(
            new Rect(28, 476, 0, 0), new Rect(0, 0, 900, 500), new Size(157, 96), null);

        Assert.Equal(380, rect.Y);
        Assert.Equal(476, rect.Y + 96);

        // 锚点贴近底边（483）：翻面后仍贴合，钳位不触发（483<=500）。
        var nearBottom = popup.ComputePlacement(
            new Rect(164, 483, 0, 0), new Rect(0, 0, 900, 500), new Size(157, 96), null);
        Assert.Equal(387, nearBottom.Y);
        Assert.Equal(483, nearBottom.Y + 96);

        // Bottom 模式（常态在锚上方）同样贴合；Right 模式横向同理。
        var bottom = new PopupNode { PlacementMode = FlyoutPlacementMode.Bottom };
        var rectB = bottom.ComputePlacement(
            new Rect(28, 200, 40, 20), new Rect(0, 0, 900, 500), new Size(157, 96), null);
        Assert.Equal(200, rectB.Y + 96);

        var right = new PopupNode { PlacementMode = FlyoutPlacementMode.Right };
        var rectR = right.ComputePlacement(
            new Rect(200, 100, 50, 20), new Rect(0, 0, 900, 500), new Size(157, 96), null);
        Assert.Equal(200, rectR.X + 157);
    }

    [Fact]
    public void ComputePlacement_CustomStrategy_OverridesWithoutClamping()
    {
        var popup = new PopupNode
        {
            PlacementMode = FlyoutPlacementMode.Top,
            PlacementStrategy = ctx => new Point(ctx.AnchorRect.X + 5, ctx.AnchorRect.Bottom + 7),
        };
        // 锚点近底边：策略结果越界也原样采用（不钳制），但尺寸仍按量测口径（MaxPopupHeight 钳制后）。
        var rect = popup.ComputePlacement(
            new Rect(10, 180, 50, 20), new Rect(0, 0, 200, 200), new Size(80, 40), null);

        Assert.Equal(15, rect.X);
        Assert.Equal(207, rect.Y);
        Assert.Equal(80, rect.Width);
        Assert.Equal(40, rect.Height);
    }

    /// <summary>
    /// 装饰边距排除：定位尺寸 = 量测尺寸 − 四边边距；策略 DesiredSize 同为排除口径；
    /// 翻面时面板（排除口径）边贴合锚边（装饰在定位之外，不参与计算）。
    /// </summary>
    [Fact]
    public void ComputePlacement_ExcludesDecorationInsets_FromSizeAndStrategy()
    {
        var insets = new Thickness(12, 12, 12, 12);
        Size? seenByStrategy = null;
        var popup = new PopupNode
        {
            PlacementMode = FlyoutPlacementMode.Top,
            DecorationInsets = insets,
            PlacementStrategy = ctx =>
            {
                seenByStrategy = ctx.DesiredSize;
                return new Point(ctx.AnchorRect.X, ctx.AnchorRect.Bottom);
            },
        };
        // 量测尺寸 104x64 含四边 12 装饰 → 策略看到排除口径 80x40；返回矩形同为排除尺寸。
        var rect = popup.ComputePlacement(
            new Rect(28, 100, 40, 20), new Rect(0, 0, 900, 500), new Size(104, 64), null);
        Assert.Equal(new Size(80, 40), seenByStrategy);
        Assert.Equal(28, rect.X);
        Assert.Equal(120, rect.Y);
        Assert.Equal(80, rect.Width);
        Assert.Equal(40, rect.Height);

        // 内置模式翻面：量测 157x96（含装饰）→ 面板 133x72，翻面后面板底贴锚边 476。
        var plain = new PopupNode { PlacementMode = FlyoutPlacementMode.Top, DecorationInsets = insets };
        var flipped = plain.ComputePlacement(
            new Rect(28, 476, 0, 0), new Rect(0, 0, 900, 500), new Size(157, 96), null);
        Assert.Equal(404, flipped.Y);
        Assert.Equal(72, flipped.Height);
        Assert.Equal(476, flipped.Y + flipped.Height);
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
