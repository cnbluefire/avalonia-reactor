using System;
using Reactor.Core;
using Reactor.Gallery;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>NavigationView 本体对齐回归（§7.3）：选中胶囊与项内容纵向居中、窗格页脚项贴底（无底部空挡）。
/// 纯逻辑面：真实 GalleryComponent + 真实字体量测。</summary>
public sealed class NavViewAlignmentTests
{
    static void Layout(Node root)
    {
        root.SetTreeViewportSize(new Size(1100, 750));
        root.Measure(Constraints.Loose(1100, 750), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    static TextNode? FindText(Node node, string value)
    {
        if (node is TextNode text && text.Text == value)
            return text;

        foreach (var child in node.Children)
        {
            var found = FindText(child, value);
            if (found is not null)
                return found;
        }

        return null;
    }

    static Node AncestorWithHeight(Node node, double height)
    {
        for (Node? current = node.Parent; current is not null; current = current.Parent)
        {
            if (Math.Abs(current.ArrangedSize.Height - height) < 0.5)
                return current;
        }

        throw new InvalidOperationException($"未找到高 {height} 的祖先（{node}）。");
    }

    static double CenterY(Node node) => node.Position.Y + node.ArrangedSize.Height / 2;

    [Fact]
    public void Selected_Item_Content_Is_Vertically_Centered()
    {
        FontTestBootstrap.Ensure();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new GalleryComponent(_ => { }), new AvaloniaTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);
        scheduler.RunFrame();
        Layout(root);

        // 选中项（两级路由初始页为 Home，主页项选中）：文本行中心与项行（MinHeight 36）中心一致。
        var label = Assert.IsType<TextNode>(FindText(root, "主页"));
        var row = AncestorWithHeight(label, 36);
        Assert.True(Math.Abs(CenterY(label) - CenterY(row)) <= 1.5,
            $"标签中心 Y={CenterY(label):F1}，行中心 Y={CenterY(row):F1}（行 Rect={row.Bounds}）");

        // 选中指示条（3x16）在行内纵向居中（视觉偏移 4 只影响横向）。
        var indicator = FindIndicator(row);
        Assert.NotNull(indicator);
        Assert.True(Math.Abs(CenterY(indicator!) - CenterY(row)) <= 1.5,
            $"指示条中心 Y={CenterY(indicator!):F1}，行中心 Y={CenterY(row):F1}");
    }

    [Fact]
    public void Footer_Item_Sits_At_Pane_Bottom()
    {
        FontTestBootstrap.Ensure();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(
            new GalleryComponent(_ => { }), new AvaloniaTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);
        scheduler.RunFrame();
        Layout(root);

        // 左下角主题项（页脚）：行底应贴窗格底部（仅容忍窗格内边距 4）。默认浅色时文案为「深色主题」，两态任一即可。
        var footer = Assert.IsType<TextNode>(FindText(root, "深色主题") ?? FindText(root, "浅色主题"));
        var row = AncestorWithHeight(footer, 36);
        var bottom = row.Position.Y + row.ArrangedSize.Height;
        Assert.True(bottom >= 750 - 8, $"页脚项底边 {bottom:F0} 距窗底过远（空挡），行 Rect={row.Bounds}");
    }

    /// <summary>#20 回归：Expanded 收起后内容卡须保留窗格切换钮（PaneToggleButtonGrid），否则无路重开。</summary>
    [Fact]
    public void Expanded_Closed_Keeps_Pane_Toggle_In_Content()
    {
        FontTestBootstrap.Ensure();
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new MiniNavHost(), new AvaloniaTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        // 初始展开：窗格在场。
        Assert.IsType<TextNode>(FindText(root, "样例项"));

        // 收起窗格（经回调翻转）：窗格消失但切换钮须留在内容卡头行。
        MiniNavHost.SetPaneOpen!(false);
        scheduler.RunFrame();
        Layout(root);

        Assert.Null(FindText(root, "样例项"));
        var toggle = FindToggleCell(root);
        Assert.NotNull(toggle);
        Assert.True(toggle!.IsPlaced && toggle.ArrangedSize.Width == 40 && toggle.ArrangedSize.Height == 36,
            $"切换钮未正确保留：placed={toggle!.IsPlaced} size={toggle!.ArrangedSize}");
    }

    static Node? FindToggleCell(Node node)
    {
        if (node.IsPlaced && node.ArrangedSize.Width == 40 && node.ArrangedSize.Height == 36 &&
            node.Modifiers.Find<Clickable>() is not null)
            return node;

        foreach (var child in node.Children)
        {
            var found = FindToggleCell(child);
            if (found is not null)
                return found;
        }

        return null;
    }

    private sealed record MiniNavHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<bool>? SetPaneOpen;

        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(true);
            SetPaneOpen = setOpen;
            return ctx.NavigationView(
                new[] { new NavigationItem("样例项") },
                new Text { Value = "内容区" },
                selectedTag: "样例项",
                isPaneOpen: open,
                onPaneOpenChanged: value => setOpen(value),
                isPaneToggleButtonVisible: true,
                isBackButtonVisible: false,
                paneDisplayMode: NavigationViewPaneDisplayMode.Left);
        }
    }

    static Node? FindIndicator(Node row)
    {
        Node? Walk(Node node)
        {
            if (node.ArrangedSize.Width == 3 && node.ArrangedSize.Height == 16)
                return node;

            foreach (var child in node.Children)
            {
                var found = Walk(child);
                if (found is not null)
                    return found;
            }

            return null;
        }

        return Walk(row);
    }
}
