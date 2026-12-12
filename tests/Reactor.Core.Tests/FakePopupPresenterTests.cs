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
    public void ClosePopup_Releases_State_And_Allows_Reopen()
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

        fake.SyncPopup(mod);
        Assert.False(fake.IsOpenFor(mod));
        fake.Pump();
        Assert.True(fake.IsOpenFor(mod));
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }
}
