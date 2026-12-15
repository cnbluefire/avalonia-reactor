using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>Date/Time 飞层面板展开动画（与 ComboBox 同款纯裁剪式）：元素恒在最终位置、不位移不缩放，
/// 裁剪窗以高亮带中心为轴由带高向整面板高生长揭示；播完无裁剪。选中项恒在带中心
///（放置层另行与头本体对齐，见 Declarative 侧 OffsetY 断言）。</summary>
public sealed class LoopingSelectorTests
{
    [Fact]
    public async Task Flyout_Open_Animation_ClipGrows_ItemsStayAtFinalPositions()
    {
        var clock = new ManualFrameClock();
        var node = new DateTimeFlyoutPanelNode(new FixedTextShaper(), clock);
        node.ApplyConfig(
            isDate: true,
            dateValue: new DateOnly(2026, 12, 15),
            today: new DateOnly(2026, 12, 15),
            timeValue: default,
            minuteStep: 1,
            enabled: true,
            style: default,
            onDateAccepted: null,
            onTimeAccepted: null,
            onDismissed: null,
            openTick: 1);

        node.Measure(Constraints.Loose(296, 398), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        static (List<Point> Origins, List<PushClipOp> Clips) Snapshot(DateTimeFlyoutPanelNode panel)
        {
            var list = new DrawList();
            panel.Draw(list, new DrawContext());
            return (
                list.Ops.OfType<DrawTextOp>().Select(op => op.Origin).ToList(),
                list.Ops.OfType<PushClipOp>().ToList());
        }

        var bandCenterY = (double)DateTimeFlyoutPanelNode.BandCenterFromPanelTop;

        // 首绘：动画刚启动（progress≈0）——面板裁剪窗高 = 带高（40），且以带中心为轴。
        var (early, earlyClips) = Snapshot(node);
        var panelClip = Assert.Single(earlyClips, c => c.Radius.TopLeft > 0);
        Assert.True(panelClip.Rect.Height <= 41, $"展开起始裁剪高应≈带高40，实际 {panelClip.Rect.Height:0}");
        Assert.True(Math.Abs(panelClip.Rect.Y + panelClip.Rect.Height / 2 - bandCenterY) < 2,
            $"裁剪窗应以带中心为轴：clipCenter={panelClip.Rect.Y + panelClip.Rect.Height / 2:0} bandCenter={bandCenterY:0}");

        // 推进时钟播完 250ms 过渡。
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        var (settled, settledClips) = Snapshot(node);
        var settledNearCenter = settled.Count(o => Math.Abs(o.Y + 8 - bandCenterY) < 12);

        // 元素位置全程不变：早期与静止态文字原点序列相同（纯裁剪揭示，无位移/缩放）。
        Assert.Equal(settled.Count, early.Count);
        for (var idx = 0; idx < settled.Count; idx++)
        {
            Assert.True(Math.Abs(early[idx].X - settled[idx].X) < 0.01 && Math.Abs(early[idx].Y - settled[idx].Y) < 0.01,
                $"文字位置不应随展开变化：early[{idx}]={early[idx]} settled={settled[idx]}");
        }

        Assert.Equal(3, settledNearCenter);
        // 播完不再有面板级裁剪（仅剩列内裁剪，半径 0）。
        Assert.DoesNotContain(settledClips, c => c.Radius.TopLeft > 0);
    }

    /// <summary>AM/PM 列不回绕：只画 AM、PM 各一次（区间外空白），不重复循环绘制；无上下箭头钮区。</summary>
    [Fact]
    public void TimePicker_PeriodColumn_DrawsAmPmOnce_NoWrap()
    {
        var clock = new ManualFrameClock();
        var node = new DateTimeFlyoutPanelNode(new FixedTextShaper(), clock);
        node.ApplyConfig(
            isDate: false,
            dateValue: null,
            today: new DateOnly(2026, 12, 15),
            timeValue: new TimeOnly(10, 30),
            minuteStep: 1,
            enabled: true,
            style: default,
            onDateAccepted: null,
            onTimeAccepted: null,
            onDismissed: null,
            openTick: 1);

        node.Measure(Constraints.Loose(242, 398), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());
        var origins = list.Ops.OfType<DrawTextOp>().Select(op => op.Origin).ToList();
        // 第三列（AM/PM）文字原点 X 约在 242 的后三分段内：只应有 AM、PM 两条。
        var periodOrigins = origins.Where(o => o.X > 160).ToList();
        Assert.Equal(2, periodOrigins.Count);
    }

    /// <summary>AM/PM 列拖拽越界钳制：拖远后释放应吸附回 [0,40]（PM 落带中心），带内不留空。</summary>
    [Fact]
    public async Task TimePicker_PeriodColumn_DragOvershoot_ClampsToPm()
    {
        var clock = new ManualFrameClock();
        var node = new DateTimeFlyoutPanelNode(new FixedTextShaper(), clock);
        node.ApplyConfig(
            isDate: false,
            dateValue: null,
            today: new DateOnly(2026, 12, 15),
            timeValue: new TimeOnly(10, 30),
            minuteStep: 1,
            enabled: true,
            style: default,
            onDateAccepted: null,
            onTimeAccepted: null,
            onDismissed: null,
            openTick: 1);

        node.Measure(Constraints.Loose(242, 398), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var processor = new PointerInputEventProcessor();
        void Send(PointerEventType type, Point pos, long ts) =>
            processor.Process(node, new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1, pos, pos,
                        pressed: type == PointerEventType.Press,
                        previousPressed: type == PointerEventType.Move || type == PointerEventType.Release,
                        timestampNanos: ts),
                }));

        // 在 AM/PM 列中心按下并大幅上拖（试图拖出界），松手应吸附到 PM（上限钳制）。
        Send(PointerEventType.Press, new Point(202, 121), 1_000_000_000);
        Send(PointerEventType.Move, new Point(202, 21), 1_050_000_000);
        Send(PointerEventType.Release, new Point(202, 21), 1_100_000_000);

        for (var i = 0; i < 30; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        var list = new DrawList();
        node.Draw(list, new DrawContext());
        var origins = list.Ops.OfType<DrawTextOp>().Select(op => op.Origin).ToList();
        var periodOrigins = origins.Where(o => o.X > 160).ToList();
        Assert.Equal(2, periodOrigins.Count);
        var bandCenterY = (double)DateTimeFlyoutPanelNode.BandCenterFromPanelTop;
        Assert.Contains(periodOrigins, o => Math.Abs(o.Y + 8 - bandCenterY) < 12);
    }
}
