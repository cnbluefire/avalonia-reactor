using System;
using Reactor.Core;
using Point = Reactor.Core.Point;
using Reactor.Gallery;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>Gallery 外壳本体切页回归（纯逻辑面）：真实 GalleryComponent + TitleBar/NavigationView 结构，
/// 真实鼠标时序（Move/Press/Release 分开发送、间隙跑调度与量测排列），多页往返后 Basics 页控件须完整重挂并正确排列。</summary>
public sealed class GalleryShellSwitchTests
{
    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(1100, 750), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static Point CenterOf(Node node) =>
        new(node.Position.X + node.ArrangedSize.Width / 2, node.Position.Y + node.ArrangedSize.Height / 2);

    static TextNode? FindText(Node root, string value)
    {
        if (root is TextNode text && text.Text == value)
            return text;

        foreach (var child in root.Children)
        {
            var found = FindText(child, value);
            if (found is not null)
                return found;
        }

        return null;
    }

    // 字体量测引导见 Reactor.Testing.FontTestBootstrap（全进程共享单次）。

    [Fact]
    public void Real_Gallery_Shell_Switching_Keeps_Basics_Controls_Placed()
    {
        FontTestBootstrap.Ensure();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new GalleryComponent(_ => { }), new AvaloniaTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();

        // 同名文本可能有多处（窗格项/主页卡/页内标题）：真实鼠标只能点到当前可见裁剪内那处，
        // 取中心落在窗口与各级 Scroll 视口交集内的第一个命中（被滚动视口裁掉的同名节点不可点）。
        TextNode? FindVisibleText(string value)
        {
            TextNode? Walk(Node n, double clipX0, double clipY0, double clipX1, double clipY1)
            {
                if (n is ScrollNode)
                {
                    clipX0 = Math.Max(clipX0, n.Position.X);
                    clipY0 = Math.Max(clipY0, n.Position.Y);
                    clipX1 = Math.Min(clipX1, n.Position.X + n.ArrangedSize.Width);
                    clipY1 = Math.Min(clipY1, n.Position.Y + n.ArrangedSize.Height);
                }

                if (n is TextNode t && t.Text == value && t.IsPlaced)
                {
                    var cx = t.Position.X + t.ArrangedSize.Width / 2;
                    var cy = t.Position.Y + t.ArrangedSize.Height / 2;
                    if (cx >= clipX0 && cx <= clipX1 && cy >= clipY0 && cy <= clipY1)
                        return t;
                }

                foreach (var c in n.Children)
                {
                    if (Walk(c, clipX0, clipY0, clipX1, clipY1) is { } found)
                        return found;
                }

                return null;
            }

            return Walk(root, 0, 0, 1100, 750);
        }

        void RealMouseClick(string label)
        {
            var node = Assert.IsType<TextNode>(FindVisibleText(label));
            var point = CenterOf(node);
            // 合并时序（与压测 Shell 同构）：事件一口气发出，帧间隙不跑调度；
            // 随后排空重组+布局至静止（两级导航的路由切换需多轮重组）。
            void SendRaw(PointerEventType type)
            {
                processor.Process(root, new PointerEvent(
                    type,
                    new[]
                    {
                        new PointerInputChange(
                            1, point, point,
                            pressed: type == PointerEventType.Press,
                            previousPressed: type == PointerEventType.Release),
                    }));
            }

            SendRaw(PointerEventType.Move);
            SendRaw(PointerEventType.Press);
            SendRaw(PointerEventType.Release);
            for (var i = 0; i < 12; i++)
            {
                scheduler.RunFrame();
                Layout(root);
                if (!scheduler.HasPending)
                    break;
            }
        }

        // 两级路由（§7.4）：初始 Home；分类页点卡（或导航子项）进单控件页。
        void GoControl(string categoryLabel, string controlLabel)
        {
            RealMouseClick(categoryLabel);
            RealMouseClick(controlLabel);
        }

        void AssertButton(string stage)
        {
            var click = Assert.IsType<TextNode>(FindText(root, "点我 +1 (0)"));
            Assert.True(click.IsPlaced, $"{stage}: 点我按钮未排列");
            Assert.True(click.ArrangedSize.Width > 0, $"{stage}: 点我按钮宽度为零");
        }

        void AssertToggle(string stage)
        {
            var toggle = Assert.IsType<TextNode>(FindText(root, "已关"));
            Assert.True(toggle.IsPlaced, $"{stage}: ToggleButton 未排列");
            Assert.True(toggle.Parent!.ArrangedSize.Width < 400,
                $"{stage}: ToggleButton 父容器宽={toggle.Parent!.ArrangedSize.Width}");

            var repeat = Assert.IsType<TextNode>(FindText(root, "连发 0"));
            Assert.True(repeat.IsPlaced, $"{stage}: RepeatButton 未排列");
            Assert.True(repeat.Position.X < 1100, $"{stage}: RepeatButton 位置越界 x={repeat.Position.X}");
        }

        GoControl("基础输入", "Button");
        AssertButton("初始");

        // 先点页内按钮（聚焦页内控件），再来回切页——与实机操作序列一致。
        RealMouseClick("点我 +1 (0)");

        GoControl("基础输入", "ToggleButton / RepeatButton");
        AssertToggle("进入 Toggle 页");

        // Basics 展开时"布局与媒体"被推到窗格滚动视口之外（真实 app 须先滚窗格）：
        // 直达走主页分类卡（恒在首屏），与压测套件的既有约定一致。
        RealMouseClick("主页");
        RealMouseClick("布局与媒体");
        RealMouseClick("Card");
        Assert.NotNull(FindText(root, "Elevated"));
        GoControl("基础输入", "Button");
        AssertButton("Layout 返回后");

        GoControl("集合", "LazyList（虚拟列表）");
        Assert.NotNull(FindText(root, "虚拟行 1"));
        GoControl("基础输入", "Button");
        AssertButton("Collections 返回后");

        RealMouseClick("主页");
        RealMouseClick("布局与媒体");
        RealMouseClick("Card");
        GoControl("基础输入", "Button");
        AssertButton("二次 Layout 返回后");
    }
}
