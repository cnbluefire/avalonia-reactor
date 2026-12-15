using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;
using Xunit;
using RichInline = Reactor.Declarative.RichInline;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// RichText/MarkdownText 真实窗口渲染：标题行高大于段落行、链接着色像素出现、拖选后高亮像素出现。
/// </summary>
public sealed class RichTextPixelTests
{
    [Fact]
    public void RichTextAndMarkdown_Render_And_SelectionHighlights()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new ProbeHost());
            var window = new global::Avalonia.Controls.Window {
                Width = 600,
                Height = 420,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }

                void RenderFrames(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var f = HeadlessComposition.Render(window);
                        f.Dispose();
                    }
                }

                RenderFrames(3);

                RichTextNode? FindRich(string needle)
                {
                    RichTextNode? found = null;
                    void Search(Node node)
                    {
                        if (found is not null)
                            return;
                        if (node is RichTextNode rich && rich.LastTextResult?.Text.Text.Contains(needle) == true)
                        {
                            found = rich;
                            return;
                        }

                        foreach (var c in node.Children)
                            Search(c);
                    }

                    Search(root);
                    return found;
                }

                static bool IsInk((byte B, byte G, byte R, byte A) p) =>
                    p.A > 200 && p.R > 150 && p.G > 150 && p.B > 150;

                static bool IsBlue((byte B, byte G, byte R, byte A) p) =>
                    p.A > 200 && p.B > p.R + 40 && p.B > 80;

                static (int W, int H) InkExtent(WriteableBitmap frame, int x0, int x1, int y0, int y1)
                {
                    x0 = Math.Max(0, x0);
                    y0 = Math.Max(0, y0);
                    x1 = Math.Min(frame.PixelSize.Width - 1, x1);
                    y1 = Math.Min(frame.PixelSize.Height - 1, y1);
                    var minX = int.MaxValue;
                    var maxX = int.MinValue;
                    var minY = int.MaxValue;
                    var maxY = int.MinValue;
                    for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        if (!IsInk(PixelReader.Read(frame, x, y)))
                            continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }

                    return maxX >= minX ? (maxX - minX + 1, maxY - minY + 1) : (0, 0);
                }

                static int BlueCount(WriteableBitmap frame, int x0, int x1, int y0, int y1)
                {
                    x0 = Math.Max(0, x0);
                    y0 = Math.Max(0, y0);
                    x1 = Math.Min(frame.PixelSize.Width - 1, x1);
                    y1 = Math.Min(frame.PixelSize.Height - 1, y1);
                    var n = 0;
                    for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        if (IsBlue(PixelReader.Read(frame, x, y)))
                            n++;
                    }

                    return n;
                }

                using var frame = HeadlessComposition.Render(window);

                var heading = FindRich("Heading");
                var para = FindRich("Para ");
                Assert.NotNull(heading);
                Assert.NotNull(para);

                var headingInk = InkExtent(frame,
                    (int)heading!.Position.X - 4, (int)(heading.Position.X + heading.ArrangedSize.Width + 4),
                    (int)heading.Position.Y - 4, (int)(heading.Position.Y + heading.ArrangedSize.Height + 8));
                var paraInk = InkExtent(frame,
                    (int)para!.Position.X - 4, (int)(para.Position.X + 200),
                    (int)para.Position.Y - 2, (int)(para.Position.Y + para.ArrangedSize.Height + 4));
                Assert.True(headingInk.H > paraInk.H + 2,
                    $"标题墨迹高应大于段落（22 vs 14 字号）：heading={headingInk.H} para={paraInk.H}");

                // 链接着色：段落行内应有强调蓝像素（链接文字）。
                var linkBlue = BlueCount(frame,
                    (int)para.Position.X, (int)(para.Position.X + 500),
                    (int)para.Position.Y - 2, (int)(para.Position.Y + para.ArrangedSize.Height + 4));
                Assert.True(linkBlue > 20, $"Markdown 链接应着强调色，蓝像素数={linkBlue}");

                frame.Dispose();

                // 拖选首行 RichText 文本：高亮像素出现。
                var first = FindRich("Hello ");
                Assert.NotNull(first);
                var start = new global::Avalonia.Point(first!.Position.X + 2, first.Position.Y + 6);
                var end = new global::Avalonia.Point(first.Position.X + 120, first.Position.Y + 6);
                window.MouseMove(start);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end);
                window.MouseUp(end, MouseButton.Left);
                RenderFrames(2);

                using var afterDrag = HeadlessComposition.Render(window);
                var highlight = BlueCount(afterDrag,
                    (int)first.Position.X - 2, (int)(first.Position.X + 160),
                    (int)first.Position.Y - 2, (int)(first.Position.Y + first.ArrangedSize.Height + 2));
                Assert.True(highlight > 50, $"拖选后应出现选区高亮像素，实际 {highlight}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Hyperlink_ClickInRealWindow_HandledAndNavigation()
    {
        HeadlessComposition.Run(() =>
        {
            var activated = new List<string>();
            string? launched = null;
            var host = new ReactorHost(
                new LinkProbeHost(activated.Add),
                uri =>
                {
                    launched = uri;
                    return true;
                });
            var window = new global::Avalonia.Controls.Window {
                Width = 520,
                Height = 220,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }

                for (var i = 0; i < 3; i++)
                {
                    var f = HeadlessComposition.Render(window);
                    f.Dispose();
                }

                RichTextNode? rich = null;
                void Search(Node node)
                {
                    if (rich is not null)
                        return;
                    if (node is RichTextNode r)
                    {
                        rich = r;
                        return;
                    }

                    foreach (var c in node.Children)
                        Search(c);
                }

                Search(root);
                Assert.NotNull(rich);
                var node = rich!;
                var result = node.LastTextResult!;
                Assert.Equal("go first then second end", result.Text.Text);

                global::Avalonia.Point PointAt(int offset) => new(
                    node.Position.X + result.GetHorizontalPosition(offset) + 2,
                    node.Position.Y + result.GetLineTop(result.GetLineForOffset(offset)) + 5);

                void Click(int offset)
                {
                    var p = PointAt(offset);
                    window.MouseMove(p);
                    window.MouseDown(p, MouseButton.Left);
                    window.MouseUp(p, MouseButton.Left);
                }

                // 第一段链接 Handled：回调触发、宿主 Launcher 不被调用。
                Click(5);
                Assert.Equal(new[] { "first" }, activated);
                Assert.Null(launched);

                // 第二段链接未处理：回调后经宿主 Launcher 导航到其 Uri。
                Click(17);
                Assert.Equal(new[] { "first", "second" }, activated);
                Assert.Equal("https://second.example", launched);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Decorations_DrawnManually_UnderlineBelowBaseline()
    {
        // Avalonia TextDecoration 绑 UI 线程，合成渲染线程绘制会抛 VerifyAccess 并中断整行；
        // 改手动绘制后下划线墨迹应出现在基线下 1px 带内（"link" 无下行字，基线下带仅下划线有墨）。
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new DecorationProbeHost());
            var window = new global::Avalonia.Controls.Window {
                Width = 520,
                Height = 220,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                for (var i = 0; i < 3; i++)
                {
                    var f = HeadlessComposition.Render(window);
                    f.Dispose();
                }

                RichTextNode? found = null;
                void Search(Node n)
                {
                    if (found is not null) return;
                    if (n is RichTextNode r) { found = r; return; }
                    foreach (var c in n.Children) Search(c);
                }
                Search(root);
                Assert.NotNull(found);
                var node = found!;
                var result = node.LastTextResult!;
                Assert.Equal("go link and gone end.", result.Text.Text);

                using var frame = HeadlessComposition.Render(window);
                var baseline = node.Position.Y + result.GetLineBaseline(0);
                var x1 = (int)(node.Position.X + result.GetHorizontalPosition(3));
                var x2 = (int)(node.Position.X + result.GetHorizontalPosition(7));
                var underlineInk = 0;
                for (var y = (int)baseline; y <= (int)baseline + 2; y++)
                for (var x = x1; x < x2; x++)
                {
                    var p = PixelReader.Read(frame, x, y);
                    if (p.A > 200 && p.B > p.R + 40 && p.B > 80)
                        underlineInk++;
                }
                Assert.True(underlineInk > 10, $"链接下划线墨迹应 >10，实际 {underlineInk}（x {x1}..{x2} baseline={baseline:0.0}）");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed record DecorationProbeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new MarkdownText("go [link](https://example.com) and ~~gone~~ end.");
    }

    [Fact]
    public void Hyperlink_HoverPress_RecolorsInRealWindow()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new LinkProbeHost(_ => { }));
            var window = new global::Avalonia.Controls.Window {
                Width = 520,
                Height = 220,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                for (var i = 0; i < 3; i++)
                {
                    var f = HeadlessComposition.Render(window);
                    f.Dispose();
                }

                RichTextNode? rich = null;
                void Search(Node n)
                {
                    if (rich is not null) return;
                    if (n is RichTextNode r) { rich = r; return; }
                    foreach (var c in n.Children) Search(c);
                }
                Search(root);
                Assert.NotNull(rich);
                var node = rich!;
                var theme = ThemeAmbient.Current;

                Color? LinkColor()
                {
                    var text = node.LastTextResult!.Text;
                    return text.SpanStyles
                        .FirstOrDefault(r => text.Text[r.Start..r.End] == "first").Item.Color;
                }

                void RenderFrames(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var f = HeadlessComposition.Render(window);
                        f.Dispose();
                    }
                }

                var result0 = node.LastTextResult!;
                var point = new global::Avalonia.Point(
                    node.Position.X + result0.GetHorizontalPosition(5) + 2,
                    node.Position.Y + result0.GetLineTop(result0.GetLineForOffset(5)) + 5);

                Assert.Equal(theme.AccentTextFillColorPrimary, LinkColor());

                window.MouseMove(point);
                RenderFrames(3);
                Assert.Equal(theme.AccentTextFillColorSecondary, LinkColor());

                window.MouseDown(point, MouseButton.Left);
                RenderFrames(2);
                Assert.Equal(theme.AccentTextFillColorTertiary, LinkColor());

                window.MouseUp(point, MouseButton.Left);
                RenderFrames(3);
                Assert.Equal(theme.AccentTextFillColorSecondary, LinkColor());
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void DoubleClick_SelectsWord_AcrossFrames()
    {
        // 双击间隔内插入渲染帧（真实鼠标节奏）：点击链必须跨帧保留（节点不重建/链不重置）。
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new DecorationProbeHost());
            var window = new global::Avalonia.Controls.Window {
                Width = 520,
                Height = 220,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                void RenderFrames(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var f = HeadlessComposition.Render(window);
                        f.Dispose();
                    }
                }
                RenderFrames(3);

                RichTextNode? found = null;
                void Search(Node n)
                {
                    if (found is not null) return;
                    if (n is RichTextNode r) { found = r; return; }
                    foreach (var c in n.Children) Search(c);
                }
                Search(root);
                Assert.NotNull(found);
                var node = found!;
                var result = node.LastTextResult!;
                // "go link and gone end." 中 gone 起于 offset 12
                var point = new global::Avalonia.Point(
                    node.Position.X + result.GetHorizontalPosition(13) + 1,
                    node.Position.Y + result.GetLineTop(0) + 5);

                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                RenderFrames(3);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                RenderFrames(2);

                Assert.Equal("gone", node.GetSelectionText());
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>双击选词后不松手拖入下一词：选区应按词扩展到下一词词尾（"gone end"），
    /// 不是按 char 只到落点（"gone en"）。真实鼠标时序：第二击按下不抬起直接移动。</summary>
    [Fact]
    public void DoubleClickHold_Drag_ExtendsByWord_InRealWindow()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new DecorationProbeHost());
            var window = new global::Avalonia.Controls.Window {
                Width = 520,
                Height = 220,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                void RenderFrames(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var f = HeadlessComposition.Render(window);
                        f.Dispose();
                    }
                }
                RenderFrames(3);

                RichTextNode? found = null;
                void Search(Node n)
                {
                    if (found is not null) return;
                    if (n is RichTextNode r) { found = r; return; }
                    foreach (var c in n.Children) Search(c);
                }
                Search(root);
                Assert.NotNull(found);
                var node = found!;
                var result = node.LastTextResult!;
                // "go link and gone end."：gone=[12,16)、end=[17,20)，落点取 end 中部 offset 19。
                var point = new global::Avalonia.Point(
                    node.Position.X + result.GetHorizontalPosition(13) + 1,
                    node.Position.Y + result.GetLineTop(0) + 5);
                var endPoint = new global::Avalonia.Point(
                    node.Position.X + result.GetHorizontalPosition(19) + 1,
                    node.Position.Y + result.GetLineTop(0) + 5);

                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                RenderFrames(2);
                // 第二击按下不松手，直接拖到 "end" 中部后松手。
                window.MouseDown(point, MouseButton.Left);
                window.MouseMove(endPoint);
                window.MouseUp(endPoint, MouseButton.Left);
                RenderFrames(2);

                Assert.Equal("gone end", node.GetSelectionText());
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>三击选段后不松手拖入第二段：选区应按段（硬换行分隔）扩展到第二段段尾，
    /// 不是按 char 只到落点（"alpha beta\nga"）。</summary>
    [Fact]
    public void TripleClickHold_Drag_ExtendsByParagraph_InRealWindow()
    {
        HeadlessComposition.Run(() =>
        {
            var host = new ReactorHost(new ParaProbeHost());
            var window = new global::Avalonia.Controls.Window {
                Width = 520,
                Height = 220,
                Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = host.View,
            };
            window.Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
            window.Show();
            try
            {
                var root = host.Root!;
                for (var attempt = 0; attempt < 30 && root.Size.Width <= 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }
                void RenderFrames(int n)
                {
                    for (var i = 0; i < n; i++)
                    {
                        var f = HeadlessComposition.Render(window);
                        f.Dispose();
                    }
                }
                RenderFrames(3);

                RichTextNode? found = null;
                void Search(Node n)
                {
                    if (found is not null) return;
                    if (n is RichTextNode r) { found = r; return; }
                    foreach (var c in n.Children) Search(c);
                }
                Search(root);
                Assert.NotNull(found);
                var node = found!;
                var result = node.LastTextResult!;
                // "alpha beta\ngamma delta"：第一段 [0,11)、第二段 [11,22)，落点取第二段内 offset 13。
                var point = new global::Avalonia.Point(
                    node.Position.X + result.GetHorizontalPosition(2) + 1,
                    node.Position.Y + result.GetLineTop(0) + 5);
                var endPoint = new global::Avalonia.Point(
                    node.Position.X + result.GetHorizontalPosition(13) + 1,
                    node.Position.Y + result.GetLineTop(result.GetLineForOffset(13)) + 5);

                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                RenderFrames(1);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                RenderFrames(1);
                // 第三击按下不松手，直接拖到第二段内后松手。
                window.MouseDown(point, MouseButton.Left);
                window.MouseMove(endPoint);
                window.MouseUp(endPoint, MouseButton.Left);
                RenderFrames(2);

                Assert.Equal("alpha beta\ngamma delta", node.GetSelectionText());
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed record ParaProbeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new RichText(new RichInline[] { new Run("alpha beta\ngamma delta") });
    }

    private sealed record LinkProbeHost(Action<string> OnActivated) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new RichText(new RichInline[]
            {
                new Run("go "),
                new Hyperlink(
                    new RichInline[] { new Run("first") },
                    NavigateUri: "https://first.example",
                    OnClick: () =>
                    {
                        OnActivated("first");
                        return true;
                    }),
                new Run(" then "),
                new Hyperlink(
                    new RichInline[] { new Run("second") },
                    NavigateUri: "https://second.example",
                    OnClick: () =>
                    {
                        OnActivated("second");
                        return false;
                    }),
                new Run(" end"),
            });
        }
    }

    private sealed record ProbeHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            return new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new RichText(new RichInline[]
                    {
                        new Run("Hello "),
                        new Span(new SpanStyle(Weight: FontWeight.SemiBold), new RichInline[] { new Run("brave new world") }),
                        new LineBreak(),
                        new Run("second line here"),
                    }),
                    new MarkdownText("# Heading\n\nPara **bold** text with [link](https://example.com) end."),
                }};
        }
    }
}
