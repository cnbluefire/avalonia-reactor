using System;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>
/// 假呈现器（FakePopupPresenter）时序忠实性：与真实 AvaloniaPopupPresenter 同契约的
/// 延后开窗、显示前量测、两阶段关闭、跟随同步、最上层外点关闭与滑动时序，
/// 在无真实弹窗窗环境下确定性验证（真实路径由 Rendering 层集成用例 + Demo 冒烟覆盖）。
/// </summary>
public sealed class FakePopupPresenterTests
{
    static (ContainerNode Root, PopupAnchorModifierNode AnchorMod, FixedNode Anchor) BuildHost(
        double anchorWidth = 50, double anchorHeight = 20)
    {
        var anchorMod = new PopupAnchorModifierNode();
        var anchor = new FixedNode(new Size(anchorWidth, anchorHeight));
        anchor.Modifiers.Add(anchorMod);
        var root = new ContainerNode(new BoxLayout());
        root.Add(anchor);
        Layout(root);
        return (root, anchorMod, anchor);
    }

    [Fact]
    public void Open_Is_Deferred_Until_Pump_And_Measured_Before_Show()
    {
        var (_, mod, _) = BuildHost();
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var fake = new FakePopupPresenter();

        fake.SyncPopup(mod);

        // 显示前量测已同步发生（内容根非零尺寸），但开窗延后到投递执行（镜像 Dispatcher.Post）。
        Assert.Equal(new Size(80, 40), mod.ContentRoot.Size);
        Assert.False(fake.IsOpenFor(mod));

        fake.Pump();

        Assert.True(fake.IsOpenFor(mod));
        var rect = fake.PlacementRectFor(mod)!.Value;
        // Top 摆放：贴锚点下沿（20）、左对齐（0）。
        Assert.Equal(0, rect.X);
        Assert.Equal(20, rect.Y);
        Assert.True(fake.HasModalPopup == false);
    }

    [Fact]
    public void Close_Waits_For_Exit_Then_Closes_And_OnClosed_Fires_Once()
    {
        var (_, mod, _) = BuildHost();
        var closed = 0;
        mod.State.OnClosed = () => closed++;
        var content = new FixedNode(new Size(80, 40));
        mod.ContentRoot.Add(content);
        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));

        // 退场保留期间（子节点在树上 Exiting）：同步不得真关。
        content.Exiting = true;
        mod.ContentRoot.Children.Remove(content);
        // 移除后重新挂回模拟保留节点：HasExitingDescendant 任意深度感知——这里以保留节点仍在树上为准：
        mod.ContentRoot.Add(content);
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));
        Assert.Equal(0, closed);

        // 退场播完摘除：真关且 OnClosed 恰一次；重复同步不再触发。
        content.Exiting = false;
        mod.ContentRoot.Children.Remove(content);
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.False(fake.IsOpenFor(mod));
        Assert.Equal(1, closed);

        fake.SyncPopup(mod);
        fake.Pump();
        Assert.Equal(1, closed);
    }

    [Fact]
    public void OutsideDismiss_Hits_Topmost_LightDismiss_Only()
    {
        var (_, mod1, _) = BuildHost();
        var (_, mod2, _) = BuildHost();
        mod1.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        mod2.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var dismiss1 = 0;
        var dismiss2 = 0;
        mod1.State.OnDismissRequest = () => dismiss1++;
        mod2.State.OnDismissRequest = () => dismiss2++;

        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod1);
        fake.SyncPopup(mod2);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod1));
        Assert.True(fake.IsOpenFor(mod2));

        Assert.True(fake.RequestDismissFromOutside());
        Assert.Equal(0, dismiss1);
        Assert.Equal(1, dismiss2);

        // 关掉最上层后，下一次命中下一层。
        mod2.ContentRoot.Children.RemoveAt(0);
        fake.SyncPopup(mod2);
        fake.Pump();
        Assert.False(fake.IsOpenFor(mod2));

        Assert.True(fake.RequestDismissFromOutside());
        Assert.Equal(1, dismiss1);
    }

    [Fact]
    public void OutsideDismiss_Skips_NonLightDismiss_Top()
    {
        var (_, mod1, _) = BuildHost();
        var (_, mod2, _) = BuildHost();
        mod1.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        mod2.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        mod2.State.IsLightDismissEnabled = false;
        var dismiss1 = 0;
        mod1.State.OnDismissRequest = () => dismiss1++;

        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod1);
        fake.SyncPopup(mod2);
        fake.Pump();

        Assert.True(fake.RequestDismissFromOutside());
        Assert.Equal(1, dismiss1);
    }

    /// <summary>锚点本体点击不算外点：AutoSuggestBox 展开时点回文本框继续输入，浮层保留
    ///（不发关闭请求）；点在锚外仍关闭最上层。</summary>
    [Fact]
    public void OutsideDismiss_Skips_Press_On_Anchor_Bounds()
    {
        var (_, mod, _) = BuildHost();
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var dismiss = 0;
        mod.State.OnDismissRequest = () => dismiss++;

        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));

        var anchorBounds = mod.ResolveAnchorBounds();
        var insideAnchor = new Point(anchorBounds.X + 5, anchorBounds.Y + 5);
        Assert.False(fake.RequestDismissFromOutside(insideAnchor));
        Assert.Equal(0, dismiss);
        Assert.True(fake.IsOpenFor(mod));

        Assert.True(fake.RequestDismissFromOutside(new Point(500, 500)));
        Assert.Equal(1, dismiss);
    }

    [Fact]
    public void FollowSync_Recomputes_Placement_After_ContentInvalidation()
    {
        var (_, mod, _) = BuildHost();
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.Equal(20, fake.PlacementRectFor(mod)!.Value.Y);

        // 内容变高（越过屏幕下界翻面到锚上方并钳到顶）：失效事件触发跟随同步重算。
        // 先模拟弹窗窗布局趟对内容根的重测（真实时序中窗口在同步前已量测新尺寸），再泵跟随投递。
        mod.ContentRoot.Children.RemoveAt(0);
        mod.ContentRoot.Add(new FixedNode(new Size(80, 5000)));
        mod.ContentRoot.Measure(Constraints.Loose(1920, 1080), new MeasureContext());
        mod.ContentRoot.InvalidateMeasure();
        fake.Pump();

        Assert.Equal(0, fake.PlacementRectFor(mod)!.Value.Y);
    }

    [Fact]
    public async Task EntranceSlide_Writes_MountOffset_Then_Zeroes_After_OneFrame()
    {
        var clock = new ManualFrameClock();
        var (_, mod, _) = BuildHost();
        mod.State.EntranceSlide = true;
        var visualProps = new VisualProperties();
        var decorated = new ContainerNode(new FixedSize(80, 40));
        decorated.Modifiers.Add(visualProps);
        mod.ContentRoot.Add(decorated);

        var fake = new FakePopupPresenter(clock);
        fake.SyncPopup(mod);
        fake.Pump();

        Assert.True(fake.IsOpenFor(mod));
        // 下方展开：挂载偏移向上 -50（等待循环未推进帧前保持）。
        Assert.Equal(-50, visualProps.TranslationY);

        await clock.AdvanceAsync(16_000_000, () => visualProps.TranslationY == 0);

        Assert.Equal(0, visualProps.TranslationY);
    }

    [Fact]
    public async Task EntranceSlide_Holds_MountOffset_Until_ReadyFrame()
    {
        var clock = new ManualFrameClock();
        var (_, mod, _) = BuildHost();
        mod.State.EntranceSlide = true;
        var visualProps = new VisualProperties();
        var decorated = new ContainerNode(new FixedSize(80, 40));
        decorated.Modifiers.Add(visualProps);
        mod.ContentRoot.Add(decorated);

        var fake = new FakePopupPresenter(clock) { SlideReadyFrames = 3 };
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.Equal(-50, visualProps.TranslationY);

        // 未就绪帧（真实轮询视觉未命中）：挂载偏移保持，不得提前归零。
        clock.Advance(16_000_000);
        await Task.Delay(20);
        Assert.Equal(-50, visualProps.TranslationY);

        clock.Advance(16_000_000);
        await Task.Delay(20);
        Assert.Equal(-50, visualProps.TranslationY);

        await clock.AdvanceAsync(16_000_000, () => visualProps.TranslationY == 0);
        Assert.Equal(0, visualProps.TranslationY);
    }

    /// <summary>滑动等待期间摆放翻面改写字段（锚点移动）：等待循环以实时字段为靶，终点归零、不卡偏移。</summary>
    [Fact]
    public async Task EntranceSlide_DeltaFlip_During_Wait_Still_Zeroes()
    {
        var clock = new ManualFrameClock();
        var (_, mod, anchor) = BuildHost();
        mod.State.EntranceSlide = true;
        var visualProps = new VisualProperties();
        var decorated = new ContainerNode(new FixedSize(80, 40));
        decorated.Modifiers.Add(visualProps);
        mod.ContentRoot.Add(decorated);

        var fake = new FakePopupPresenter(clock) { SlideReadyFrames = 10 };
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.Equal(-50, visualProps.TranslationY);

        // 锚点移到屏幕下沿：摆放翻面上方，字段改写为 +50（真实呈现器同场景下旧靶等待会卡死）。
        anchor.Place(new Point(0, 1060), new PlacementContext());
        fake.SyncPopup(mod);
        Assert.Equal(50, visualProps.TranslationY);

        for (var i = 0; i < 12; i++)
        {
            clock.Advance(16_000_000);
            await Task.Delay(5);
        }

        Assert.Equal(0, visualProps.TranslationY);
    }

    [Fact]
    public void ClosePopup_Terminates_Session_Until_Redeclared()
    {
        var (_, mod, _) = BuildHost();
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));

        fake.ClosePopup(mod);
        Assert.False(fake.IsOpenFor(mod));
        Assert.Null(fake.PlacementRectFor(mod));

        // 硬终止后仅靠同步不得复活（防旧代锚点被跟随同步重开成叠盖死窗）；
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.False(fake.IsOpenFor(mod));

        // 声明层真实重开同步清零硬终止位后可再开（手动树无协调器，直写内部位即清零点）。
        mod.State.HardClosed = false;
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));
    }

    /// <summary>两级锚点树：父锚内容里挂子锚项，供级联终止用例组装。</summary>
    static (PopupAnchorModifierNode Parent, PopupAnchorModifierNode Child) BuildCascadeHost()
    {
        var (_, parentMod, _) = BuildHost();
        var panel = new FixedNode(new Size(120, 80));
        parentMod.ContentRoot.Add(panel);
        var childMod = new PopupAnchorModifierNode();
        var childItem = new FixedNode(new Size(100, 30));
        childItem.Modifiers.Add(childMod);
        panel.Add(childItem);
        childMod.ContentRoot.Add(new FixedNode(new Size(90, 40)));
        return (parentMod, childMod);
    }

    [Fact]
    public void ExternalClose_Of_Parent_Terminates_Descendant_And_Blocks_Resurrection()
    {
        var (parentMod, childMod) = BuildCascadeHost();
        var fake = new FakePopupPresenter();
        fake.SyncPopup(parentMod);
        fake.SyncPopup(childMod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(parentMod));
        Assert.True(fake.IsOpenFor(childMod));

        fake.SimulateExternalClose(parentMod);

        Assert.False(fake.IsOpenFor(parentMod));
        Assert.False(fake.IsOpenFor(childMod));
        Assert.True(childMod.State.HardClosed);

        // 跟随同步全量触发 + 直接同步都不得复活后代（旧代残留锚点的复活路径）。
        fake.SimulateHostMoved();
        fake.Pump();
        fake.SyncPopup(childMod);
        fake.Pump();
        Assert.False(fake.IsOpenFor(childMod));
    }

    [Fact]
    public void InternalClose_Of_Parent_Terminates_Descendants()
    {
        var (parentMod, childMod) = BuildCascadeHost();
        var fake = new FakePopupPresenter();
        fake.SyncPopup(parentMod);
        fake.SyncPopup(childMod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(childMod));

        // 内部关闭：声明层摘内容（无退场过渡）→ 同步真关且后代一并硬终止。
        parentMod.ContentRoot.Children.RemoveAt(0);
        fake.SyncPopup(parentMod);
        fake.Pump();

        Assert.False(fake.IsOpenFor(parentMod));
        Assert.False(fake.IsOpenFor(childMod));
        Assert.True(childMod.State.HardClosed);
        Assert.False(parentMod.State.HardClosed);
    }

    [Fact]
    public void RequestDismissDeepest_Picks_DeepestQualifyingLevel()
    {
        var (parentMod, childMod) = BuildCascadeHost();
        childMod.State.IsLightDismissEnabled = false;
        var parentDismissed = 0;
        var childDismissed = 0;
        parentMod.State.OnDismissRequest = () => parentDismissed++;
        childMod.State.OnDismissRequest = () => childDismissed++;
        var fake = new FakePopupPresenter();
        fake.SyncPopup(parentMod);
        fake.SyncPopup(childMod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(parentMod));
        Assert.True(fake.IsOpenFor(childMod));

        // 子级自身轻Dismiss 关、父级开：最深合格者是子级（借链上开关），先关子级。
        Assert.True(fake.RequestDismissDeepest());
        Assert.Equal(1, childDismissed);
        Assert.Equal(0, parentDismissed);
        Assert.Equal(0, parentDismissed);

        // 子级声明翻转摘除（同步真关）后再次调用轮到父级。
        while (childMod.ContentRoot.Children.Count > 0)
            childMod.ContentRoot.Children.RemoveAt(0);
        fake.SyncPopup(childMod);
        fake.Pump();
        Assert.False(fake.IsOpenFor(childMod));
        Assert.True(fake.RequestDismissDeepest());
        Assert.Equal(1, parentDismissed);
    }

    [Fact]
    public void Follow_Trigger_Recomputes_Placement_With_New_HostRect()
    {
        var (_, mod, _) = BuildHost();
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var screen = new Rect(0, 0, 1920, 1080);
        var fake = new FakePopupPresenter { HostRectProvider = _ => screen };
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.Equal(0, fake.PlacementRectFor(mod)!.Value.X);

        // 窗口右移：屏幕工作区在宿主坐标中左移，跟随触发合并投递、Pump 后重算。
        screen = new Rect(1000, 0, 1920, 1080);
        fake.SimulateHostMoved();
        Assert.Equal(0, fake.PlacementRectFor(mod)!.Value.X);
        fake.Pump();
        Assert.Equal(1000, fake.PlacementRectFor(mod)!.Value.X);
    }

    [Fact]
    public void HostDeactivation_Dismisses_Topmost_Only()
    {
        var (_, mod1, _) = BuildHost();
        var (_, mod2, _) = BuildHost();
        mod1.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        mod2.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var dismiss1 = 0;
        var dismiss2 = 0;
        mod1.State.OnDismissRequest = () => dismiss1++;
        mod2.State.OnDismissRequest = () => dismiss2++;

        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod1);
        fake.SyncPopup(mod2);
        fake.Pump();

        fake.SimulateHostDeactivation();
        Assert.Equal(0, dismiss1);
        Assert.Equal(1, dismiss2);
    }

    [Fact]
    public void ExternalClose_Flips_Declaration_And_Skips_OnClosed()
    {
        var (_, mod, _) = BuildHost();
        var closed = 0;
        var dismissed = 0;
        mod.State.OnClosed = () => closed++;
        mod.State.OnDismissRequest = () => dismissed++;
        var content = new FixedNode(new Size(80, 40));
        mod.ContentRoot.Add(content);
        var fake = new FakePopupPresenter();
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));

        // 窗口先关（IsOpen 立即为假）、事件再翻声明态；退场播完的 Hide 不再触发 OnClosed——真实 Popup.Closed 路径同此。
        fake.SimulateExternalClose(mod);
        Assert.Equal(1, dismissed);
        Assert.False(fake.IsOpenFor(mod));

        mod.ContentRoot.Children.Remove(content);
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.Equal(0, closed);
    }

    [Fact]
    public void NativeOpenFailure_Falls_Back_To_Host_Bounds_And_Retries_Each_Open()
    {
        var (_, mod, _) = BuildHost();
        mod.State.OffsetY = 50;
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var fake = new FakePopupPresenter
        {
            NativeOpenFails = true,
            HostWindowRectProvider = _ => new Rect(0, 0, 200, 100),
        };

        fake.SyncPopup(mod);
        // 首同步回退前按屏幕界：锚下沿 20 + OffsetY 50 = 70。
        Assert.Equal(70, fake.PlacementRectFor(mod)!.Value.Y);

        fake.Pump();
        // 开窗尝试原生失败 → 叠层回退按宿主界（高 100）重算：70+40 放不下，翻面到锚上方
        //（引擎口径 锚顶 0 − 高 40 + OffsetY 50 = 10，与真实呈现器共用同一摆放计算）。
        Assert.True(fake.IsOpenFor(mod));
        Assert.Equal(10, fake.PlacementRectFor(mod)!.Value.Y);

        mod.ContentRoot.Children.RemoveAt(0);
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.False(fake.IsOpenFor(mod));

        // 每轮打开重置回退标志：原生恢复后回到屏幕界口径。
        fake.NativeOpenFails = false;
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        fake.SyncPopup(mod);
        fake.Pump();
        Assert.Equal(70, fake.PlacementRectFor(mod)!.Value.Y);
    }

    [Fact]
    public void ExternalFocusProvider_Bridges_Into_ContentRoot_State()
    {
        var (_, mod, _) = BuildHost();
        var sentinel = new Focusable();
        var fake = new FakePopupPresenter { ExternalFocusProvider = () => sentinel };
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));

        fake.SyncPopup(mod);

        Assert.Same(sentinel, mod.ContentRoot.State.CaptureExternalFocus?.Invoke());
    }

    /// <summary>锚点修饰器被摘下（描述符条件移除、宿主仍在树上）：无人再 SyncPopup 时窗口不得成孤儿——
    /// OnDetach 经登记钩子硬终止会话（此处宿主为手动建树，无协调器登记 ForceTeardownContent，
    /// 只断言会话收口：IsOpenFor 变假、HardClosed 置位）。</summary>
    [Fact]
    public void AnchorModifier_RemovedFromLiveHost_ClosesSession()
    {
        var (root, mod, anchor) = BuildHost();
        mod.ContentRoot.Add(new FixedNode(new Size(80, 40)));
        var fake = new FakePopupPresenter();

        fake.SyncPopup(mod);
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));

        // 锚点修饰器从存活的宿主上摘除（声明层条件移除走的就是 ModifierChain.Remove/Clear 的 Detach 路径）。
        Assert.True(anchor.Modifiers.Remove(mod));

        Assert.False(fake.IsOpenFor(mod));
        Assert.True(mod.State.HardClosed);
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }
}
