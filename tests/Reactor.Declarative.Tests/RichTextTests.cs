using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;
using Reactor.Testing;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// RichText/MarkdownText 声明层：行内模型扁平化（样式层叠/行内容器占位）、选区右键菜单（复制可用态），
/// 与 Markdown 解析器结构。
/// </summary>
public sealed class RichTextTests
{
    private static (ComponentEngine Engine, ManualRecomposerScheduler Scheduler, FakeClipboard Clipboard) MountRich(
        Element host, FakeClipboard clipboard, Func<string, bool>? urlLauncher = null)
    {
        // 富文本走真实 Avalonia 整形（FakeTextShaper 不支持带 span 的 AnnotatedString）。
        FontTestBootstrap.Ensure();
        var scheduler = new ManualRecomposerScheduler();
        var engine = new ComponentEngine(
            host, new AvaloniaTextShaper(), scheduler: scheduler,
            clipboardProvider: () => clipboard,
            urlLauncher: urlLauncher);
        engine.Mount();
        return (engine, scheduler, clipboard);
    }

    private static Point LinkPoint(RichTextNode node, int offset)
    {
        // LastTextResult 坐标为节点本地坐标，须加节点根空间 Position 才是处理器输入坐标。
        var result = node.LastTextResult!;
        return new Point(
            node.Position.X + result.GetHorizontalPosition(offset) + 2,
            node.Position.Y + result.GetLineTop(result.GetLineForOffset(offset)) + 4);
    }

    private static void ClickPoint(
        PointerInputEventProcessor processor, Node root, Point point)
    {
        Send(processor, root, PointerEventType.Press, point, PointerButtons.Primary);
        Send(processor, root, PointerEventType.Release, point, PointerButtons.Primary);
    }

    private static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(500, 500), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    private static void LayoutPopup(Node contentRoot)
    {
        contentRoot.Measure(Constraints.Loose(500, 500), new MeasureContext());
        contentRoot.Place(Point.Zero, new PlacementContext());
    }

    private static T? FindNode<T>(Node node) where T : Node
    {
        if (node is T typed)
            return typed;
        foreach (var child in node.Children)
        {
            var found = FindNode<T>(child);
            if (found is not null)
                return found;
        }

        return null;
    }

    private static TextNode? FindText(Node node, string value)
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

    private static PopupAnchorModifierNode FindPopupAnchor(Node node)
    {
        if (node.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor)
            return anchor;
        foreach (var child in node.Children)
        {
            try { return FindPopupAnchor(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到 PopupAnchorModifierNode。");
    }

    private static void Send(
        PointerInputEventProcessor processor, Node root, PointerEventType type, Point position, PointerButtons buttons) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            },
            buttons));

    private static void RightClick(PointerInputEventProcessor processor, Node root, Point position)
    {
        Send(processor, root, PointerEventType.Press, position, PointerButtons.Secondary);
        Send(processor, root, PointerEventType.Release, position, PointerButtons.Secondary);
    }

    private static Clickable? MenuItemClickable(Node contentRoot, string label)
    {
        var text = FindText(contentRoot, label);
        for (var n = text?.Parent; n is not null; n = n.Parent)
        {
            if (n.Modifiers.Find<Clickable>() is { } clickable)
                return clickable;
        }

        return null;
    }

    [Fact]
    public void RichText_FlattensStylesAndInlineContainer()
    {
        var clipboard = new FakeClipboard();
        var (engine, _, _) = MountRich(new RichHost(), clipboard);
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = Assert.IsType<RichTextNode>(FindNode<RichTextNode>(root));
        var text = node.LastTextResult!.Text;
        Assert.Equal("Hello brave new\nworld \uFFFC end", text.Text);

        // 加粗跨度覆盖 "brave new"，斜体覆盖 " new"（嵌套合并后两字段同在）。
        var bold = Assert.Single(text.SpanStyles, r => text.Text[r.Start..r.End] == "brave new");
        Assert.Equal(FontWeight.SemiBold, bold.Item.Weight);
        var italic = Assert.Single(text.SpanStyles, r => text.Text[r.Start..r.End] == " new");
        Assert.Equal(FontStyle.Italic, italic.Item.Style);

        var inline = Assert.Single(text.InlineContents);
        Assert.Equal(16, inline.Item.Placeholder.Width);
        Assert.Equal(16, inline.Item.Placeholder.Height);
        Assert.Equal(1, node.Children.Count);
    }

    [Fact]
    public void ContextMenu_CopyEnabledOnlyWithSelection_ThenCopies()
    {
        var clipboard = new FakeClipboard();
        var (engine, scheduler, _) = MountRich(new RichHost(), clipboard);
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);
        var node = Assert.IsType<RichTextNode>(FindNode<RichTextNode>(root));

        var processor = new PointerInputEventProcessor();
        var point = new Point(10, 8);

        // 未选区：右键菜单有复制/全选，复制不可用。
        RightClick(processor, root, point);
        scheduler.RunFrame();
        Layout(root);
        var anchor = FindPopupAnchor(root);
        Assert.NotEmpty(anchor.ContentRoot!.Children);
        LayoutPopup(anchor.ContentRoot);
        Assert.NotNull(FindText(anchor.ContentRoot, "全选"));
        Assert.False(MenuItemClickable(anchor.ContentRoot, "复制")!.Enabled);

        // 全选（节点 API）：选区快照刷新菜单，复制变可用，点击复制入剪贴板。
        node.SelectAll();
        scheduler.RunFrame();
        Layout(root);
        LayoutPopup(anchor.ContentRoot);
        var copyItem = MenuItemClickable(anchor.ContentRoot, "复制");
        Assert.True(copyItem!.Enabled);

        var copyText = FindText(anchor.ContentRoot, "复制")!;
        var copyCenter = new Point(
            copyText.Position.X + copyText.ArrangedSize.Width / 2,
            copyText.Position.Y + copyText.ArrangedSize.Height / 2);
        Send(processor, anchor.ContentRoot, PointerEventType.Press, copyCenter, PointerButtons.Primary);
        Send(processor, anchor.ContentRoot, PointerEventType.Release, copyCenter, PointerButtons.Primary);
        scheduler.RunFrame();

        Assert.Equal("Hello brave new\nworld  end", clipboard.Text);
    }

    [Fact]
    public void Markdown_Parse_BlocksAndInlines()
    {
        var blocks = MarkdownParser.Parse(
            "# Title\n\nPara with **bold**, *italic*, `code`, [link](https://example.com) and ~~gone~~.\n\n- one\n- two\n  - nested\n\n1. first\n2. second\n\n> quoted **text**\n\n```\nvar x = 1;\n```\n\n---\n\ntrailing  \nbreak");

        Assert.Equal(8, blocks.Count);
        var heading = Assert.IsType<MdHeading>(blocks[0]);
        Assert.Equal(1, heading.Level);

        var para = Assert.IsType<MdParagraph>(blocks[1]);
        Assert.Contains(para.Inlines, i => i is MdStrong);
        Assert.Contains(para.Inlines, i => i is MdEmphasis);
        Assert.Contains(para.Inlines, i => i is MdCode);
        Assert.Contains(para.Inlines, i => i is MdStrikethrough);
        var link = Assert.Single(para.Inlines.OfType<MdLink>());
        Assert.Equal("https://example.com", link.Url);

        var bullets = Assert.IsType<MdListBlock>(blocks[2]);
        Assert.False(bullets.Ordered);
        Assert.Equal(2, bullets.Items.Count);
        Assert.NotEmpty(bullets.Items[1].Children);

        var numbered = Assert.IsType<MdListBlock>(blocks[3]);
        Assert.True(numbered.Ordered);
        Assert.Equal(1, numbered.Start);

        var quote = Assert.IsType<MdQuote>(blocks[4]);
        Assert.IsType<MdParagraph>(quote.Blocks[0]);

        var code = Assert.IsType<MdCodeBlock>(blocks[5]);
        Assert.Equal("var x = 1;", code.Text);

        // 分隔线之后是含硬换行的尾段落（7 块含分隔线块本身，尾段落为第 8？——实际计数以分隔线分隔）
        var tail = Assert.IsType<MdParagraph>(blocks[^1]);
        Assert.Contains(tail.Inlines, i => i is MdLineBreak);
    }

    [Fact]
    public void Markdown_Parse_TableSetextIndentedTaskAndRefs()
    {
        var blocks = MarkdownParser.Parse(
            "Setext One\n===\n\n" +
            "Setext Two\n---\n\n" +
            "| Name | Mid | Right |\n| :--- | :---: | ---: |\n| a | b | c |\n| d | e | f |\n\n" +
            "    indented code\n    line2\n\n" +
            "- [x] done\n- [ ] todo\n\n" +
            "Refs: [full][r1], [r1][], [r1] and <https://example.com> and <a@b.com> &copy; &#169; &unknown; ==hl== x^sup^ y~sub~.\n\n" +
            "[r1]: https://ref.example \"Title\"");

        Assert.Equal(6, blocks.Count);

        var h1 = Assert.IsType<MdHeading>(blocks[0]);
        Assert.Equal(1, h1.Level);
        var h2 = Assert.IsType<MdHeading>(blocks[1]);
        Assert.Equal(2, h2.Level);

        var table = Assert.IsType<MdTable>(blocks[2]);
        Assert.Equal(3, table.Headers.Count);
        Assert.Equal(new[] { MdAlign.Left, MdAlign.Center, MdAlign.Right }, table.Alignments);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(3, table.Rows[0].Count);

        var code = Assert.IsType<MdCodeBlock>(blocks[3]);

        var tasks = Assert.IsType<MdListBlock>(blocks[4]);
        Assert.Equal(true, tasks.Items[0].Checked);
        Assert.Equal(false, tasks.Items[1].Checked);
        Assert.Contains("done", ((MdText)tasks.Items[0].Inlines[0]).Text);
        Assert.Equal("indented code\nline2", code.Text);

        var para = Assert.IsType<MdParagraph>(blocks[5]);
        var links = para.Inlines.OfType<MdLink>().ToList();
        Assert.Equal(5, links.Count);
        Assert.Equal("https://ref.example", links[0].Url);
        Assert.Equal("https://ref.example", links[1].Url);
        Assert.Equal("https://ref.example", links[2].Url);
        Assert.Equal("https://example.com", links[3].Url);
        Assert.Equal("mailto:a@b.com", links[4].Url);
        Assert.Contains(para.Inlines, i => i is MdHighlight);
        Assert.Contains(para.Inlines, i => i is MdSuperscript);
        Assert.Contains(para.Inlines, i => i is MdSubscript);
        var joined = string.Join("", para.Inlines.OfType<MdText>().Select(t => t.Text));
        Assert.Contains("©", joined);
        Assert.Contains("&unknown;", joined);
    }

    [Fact]
    public void MarkdownTable_RendersHeaderSemiBoldCells()
    {
        var clipboard = new FakeClipboard();
        var (engine, _, _) = MountRich(new MarkdownTableHost(), clipboard);
        using var _e = engine;
        var root = engine.Root!;
        Layout(root);

        var nodes = new List<RichTextNode>();
        void Collect(Node n)
        {
            if (n is RichTextNode r) nodes.Add(r);
            foreach (var c in n.Children) Collect(c);
        }
        Collect(root);
        // 表头 3 + 数据行 3 = 6 个单元格 RichText
        Assert.True(nodes.Count >= 6, $"表格单元格应 >=6，实际 {nodes.Count}");
        Assert.Equal(FontWeight.SemiBold, nodes[0].Style.Weight);
        Assert.Equal(TextAlignment.Center, nodes[1].Style.Alignment);
        Assert.Equal(TextAlignment.Right, nodes[2].Style.Alignment);
        // 节点树启发打印：各单元格文本自洽
        var texts = nodes.Select(n => n.LastTextResult!.Text.Text).ToList();
        Assert.Contains("Name", texts);
        Assert.Contains("f", texts);
    }

    [Fact]
    public void MarkdownText_RendersHeadingAndCodeBlockStyles()
    {
        var clipboard = new FakeClipboard();
        var (engine, _, _) = MountRich(new MarkdownHost(), clipboard);
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var richNodes = new List<RichTextNode>();
        void Collect(Node n)
        {
            if (n is RichTextNode rich)
                richNodes.Add(rich);
            foreach (var c in n.Children)
                Collect(c);
        }

        Collect(root);
        Assert.True(richNodes.Count >= 3, $"应有多个 RichText 块，实际 {richNodes.Count}");

        // 首个为标题：字号 22（Toolkit H1 默认）、SemiBold。
        Assert.Equal(22, richNodes[0].Style.FontSize);
        Assert.Equal(FontWeight.SemiBold, richNodes[0].Style.Weight);

        // 代码块为 Consolas。
        Assert.Contains(richNodes, n => n.Style.FontFamily == "Consolas");
    }

    [Fact]
    public void HyperlinkInline_ClickHandled_SkipsNavigation()
    {
        var clipboard = new FakeClipboard();
        string? launched = null;
        var clicked = false;
        var (engine, _, _) = MountRich(
            new HyperlinkHost(() => clicked = true), clipboard,
            uri =>
            {
                launched = uri;
                return true;
            });
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);
        var node = Assert.IsType<RichTextNode>(FindNode<RichTextNode>(root));
        var processor = new PointerInputEventProcessor();

        ClickPoint(processor, root, LinkPoint(node, 8));

        Assert.True(clicked, "Hyperlink OnClick 应被调用");
        Assert.Null(launched);
    }

    [Fact]
    public void MarkdownLink_HandledByCallback_SkipsNavigation_AndUnhandledUsesLauncher()
    {
        var clipboard = new FakeClipboard();

        // Handled：回调返回 true → 宿主 URL 打开面不被调用。
        string? callbackUrl = null;
        string? launched = null;
        var (engine, _, _) = MountRich(
            new MarkdownLinkHost(url =>
            {
                callbackUrl = url;
                return true;
            }), clipboard,
            uri =>
            {
                launched = uri;
                return true;
            });
        using (engine)
        {
            var root = engine.Root!;
            Layout(root);
            var node = Assert.IsType<RichTextNode>(FindNode<RichTextNode>(root));
            ClickPoint(new PointerInputEventProcessor(), root, LinkPoint(node, 0));
            Assert.Equal("https://example.com", callbackUrl);
            Assert.Null(launched);
        }

        // 未处理（无回调）：经宿主 URL 打开面导航到链接地址。
        string? launched2 = null;
        var (engine2, _, _) = MountRich(
            new MarkdownLinkHost(null), clipboard,
            uri =>
            {
                launched2 = uri;
                return true;
            });
        using (engine2)
        {
            var root = engine2.Root!;
            Layout(root);
            var node = Assert.IsType<RichTextNode>(FindNode<RichTextNode>(root));
            ClickPoint(new PointerInputEventProcessor(), root, LinkPoint(node, 0));
            Assert.Equal("https://example.com", launched2);
        }
    }

    [Fact]
    public void Markdown_LongParagraph_WrapsInsteadOfClipping()
    {
        var clipboard = new FakeClipboard();
        var (engine, _, _) = MountRich(new MarkdownLongHost(), clipboard);
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var node = FindNode<RichTextNode>(root);
        Assert.NotNull(node);
        var result = node!.LastTextResult!;
        Assert.True(result.LineCount >= 2,
            $"长段落应换行（默认 Wrap），实际 lines={result.LineCount} size={result.Size} text='{result.Text.Text}'");
        // 删除线词在溢出前曾被裁掉：全文应在布局文本里且第二行存在。
        Assert.Contains("gone", result.Text.Text);
    }

    [Fact]
    public void RichText_CopyWithHyperlink_IncludesLinkText()
    {
        var clipboard = new FakeClipboard();
        var (engine, _, _) = MountRich(new HyperlinkHost(() => { }), clipboard);
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);
        var node = Assert.IsType<RichTextNode>(FindNode<RichTextNode>(root));

        node.SelectAll();
        node.CopySelection();
        Assert.Equal("visit the site today", clipboard.Text);
    }

    [Fact]
    public void Markdown_PressInOneBlockClearsOtherBlockSelection()
    {
        var clipboard = new FakeClipboard();
        var (engine, _, _) = MountRich(new MarkdownTwoParaHost(), clipboard);
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var nodes = new List<RichTextNode>();
        void Collect(Node n)
        {
            if (n is RichTextNode r) nodes.Add(r);
            foreach (var c in n.Children) Collect(c);
        }
        Collect(root);
        Assert.True(nodes.Count >= 2, $"应有两段 RichText，实际 {nodes.Count}");

        nodes[0].SelectAll();
        Assert.True(nodes[0].HasSelection);

        // 在第二块上按下：第一块选区应被清除（同 MarkdownTextBlock 至多一处选区）。
        ClickPoint(new PointerInputEventProcessor(), root, LinkPoint(nodes[1], 1));
        Assert.False(nodes[0].HasSelection, "在第二块按下应清除第一块选区");
    }

    private static void SendTimed(
        PointerInputEventProcessor processor, Node root, PointerEventType type, Point position, long timestampNanos) =>
        processor.Process(root, new PointerEvent(
            type,
            new[]
            {
                new PointerInputChange(
                    1, position, position,
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release,
                    timestampNanos: timestampNanos),
            }));

    [Fact]
    public void Markdown_DoubleClickSelectsWord()
    {
        var clipboard = new FakeClipboard();
        var (engine, scheduler, _) = MountRich(new MarkdownTwoParaHost(), clipboard);
        using var _engine = engine;
        var root = engine.Root!;
        Layout(root);

        var nodes = new List<RichTextNode>();
        void Collect(Node n)
        {
            if (n is RichTextNode r) nodes.Add(r);
            foreach (var c in n.Children) Collect(c);
        }
        Collect(root);
        Assert.True(nodes.Count >= 2);

        var processor = new PointerInputEventProcessor();
        var point = LinkPoint(nodes[0], 7); // "First para text." 的 para 内
        SendTimed(processor, root, PointerEventType.Press, point, 1_000_000_000);
        SendTimed(processor, root, PointerEventType.Release, point, 1_016_000_000);
        scheduler.RunFrame();
        Layout(root);
        SendTimed(processor, root, PointerEventType.Press, point, 1_200_000_000);
        SendTimed(processor, root, PointerEventType.Release, point, 1_216_000_000);

        Assert.Equal("para", nodes[0].GetSelectionText());
    }

    private sealed class FakeClipboard : IClipboard
    {
        public string? Text { get; private set; }

        public Task<string?> GetTextAsync() => Task.FromResult(Text);

        public Task SetTextAsync(string text)
        {
            Text = text;
            return Task.CompletedTask;
        }
    }

    private sealed record RichHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new RichText(new RichInline[]
            {
                new Run("Hello "),
                new Span(new SpanStyle(Weight: FontWeight.SemiBold), new RichInline[]
                {
                    new Run("brave"),
                    new Span(new SpanStyle(Style: FontStyle.Italic), new RichInline[] { new Run(" new") }),
                }),
                new LineBreak(),
                new Run("world "),
                new InlineUIContainer(new Icon(IconImages.NavHome16)),
                new Run(" end"),
            });
        }
    }

    private sealed record MarkdownHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new MarkdownText("# Title\n\nPara **bold** text.\n\n```\nvar x = 1;\n```");
        }
    }

    private sealed record HyperlinkHost(Action OnClicked) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new RichText(new RichInline[]
            {
                new Run("visit "),
                new Hyperlink(
                    new RichInline[] { new Run("the site") },
                    NavigateUri: "https://example.com",
                    OnClick: () =>
                    {
                        OnClicked();
                        return true;
                    }),
                new Run(" today"),
            });
        }
    }

    private sealed record MarkdownTwoParaHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new MarkdownText("First para text.\n\nSecond para text.");
    }

    private sealed record MarkdownTableHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new MarkdownText("| Name | Mid | Right |\n| :--- | :---: | ---: |\n| a | b | c |\n| d | e | f |");
        }
    }

    private sealed record MarkdownLongHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new MarkdownText("Para with **bold**, *italic*, `code`, [link](https://example.com) and ~~gone~~ text that wraps across lines in the sample area.");
        }
    }

    private sealed record MarkdownLinkHost(Func<string, bool>? OnLinkClicked) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new MarkdownText("[x](https://example.com)", OnLinkClicked: OnLinkClicked);
        }
    }
}
