using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>Date/Time 飞层面板展开动画（ComboBox 式）：打开时列项向高亮带中心压缩、裁剪窗由带向外展开，
/// 播完恢复常规间距；选中项恒在带中心（放置层另行与头本体对齐，见 Declarative 侧 OffsetY 断言）。</summary>
public sealed class LoopingSelectorTests
{
    [Fact]
    public async Task Flyout_Open_Animation_StartsCompressed_AndExpandsToFullSpacing()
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

        static List<Point> TextOrigins(DateTimeFlyoutPanelNode panel)
        {
            var list = new DrawList();
            panel.Draw(list, new DrawContext());
            return list.Ops.OfType<DrawTextOp>().Select(op => op.Origin).ToList();
        }

        var bandCenterY = (double)DateTimeFlyoutPanelNode.BandCenterFromPanelTop;

        // 首绘：动画刚启动（progress≈0），各列项被压向带中心——带中心附近的文字远多于三列选中项。
        var early = TextOrigins(node);
        var earlyNearCenter = early.Count(o => Math.Abs(o.Y + 8 - bandCenterY) < 12);

        // 推进时钟播完 250ms 过渡。
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(50_000_000);
            await Task.Delay(2);
        }

        var settled = TextOrigins(node);
        var settledNearCenter = settled.Count(o => Math.Abs(o.Y + 8 - bandCenterY) < 12);

        Assert.True(earlyNearCenter > settledNearCenter,
            $"展开早期带中心附近文字应多于静止态（压缩堆叠）：early={earlyNearCenter} settled={settledNearCenter}");
        Assert.Equal(3, settledNearCenter);
    }
}
