using System;
using Reactor.Core;
using Reactor.Gallery;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>Gallery 右侧页面滚动区域契约：NavigationView 内容区的页面 Scroll 视口必须铺满内容区
/// （底边与窗口客户区底边齐平），不能缩到页面内容底边——短页同样占满，滚轮/滚动条覆盖整页。</summary>
public sealed class GalleryPageScrollTests
{
    const double WindowWidth = 1100;
    const double WindowHeight = 750;

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(WindowWidth, WindowHeight), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static Point CenterOf(Node node) =>
        new(node.Position.X + node.ArrangedSize.Width / 2, node.Position.Y + node.ArrangedSize.Height / 2);

    static TextNode? FindVisibleText(Node root, string value)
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

        return Walk(root, 0, 0, WindowWidth, WindowHeight);
    }

    static ScrollNode? EnclosingScroll(Node node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is ScrollNode scroll)
                return scroll;
        }

        return null;
    }

    [Fact]
    public void Page_Scroll_Fills_Navigation_Content_Area()
    {
        FontTestBootstrap.Ensure();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new GalleryComponent(_ => { }), new AvaloniaTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var processor = new PointerInputEventProcessor();

        void RealMouseClick(string label)
        {
            var node = Assert.IsType<TextNode>(FindVisibleText(root, label));
            var point = CenterOf(node);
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

        // 短页最容易暴露：Button 页内容不足一屏，页面滚动区不得缩到内容底边。
        RealMouseClick("基础输入");
        RealMouseClick("Button");

        var sample = Assert.IsType<TextNode>(FindVisibleText(root, "点我 +1 (0)"));
        var pageScroll = Assert.IsType<ScrollNode>(EnclosingScroll(sample));

        var bottom = pageScroll.Position.Y + pageScroll.ArrangedSize.Height;
        Assert.True(
            Math.Abs(bottom - WindowHeight) < 0.5,
            $"页面滚动区未铺满：底边={bottom:F1}，窗口高={WindowHeight:F0}，" +
            $"滚动区高={pageScroll.ArrangedSize.Height:F1} 位置 y={pageScroll.Position.Y:F1}");
    }
}
