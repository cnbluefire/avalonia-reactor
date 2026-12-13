using System;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Rendering.Avalonia;
using Xunit;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>ContentDialog 真实宿主开窗回归（Gallery 实机冒烟发现疑似不开）：引擎 + CompositionRoot 窗口内点按钮应开模态面板。</summary>
public sealed partial class ContentDialogHostTests
{
    [Fact]
    public void ContentDialog_Opens_In_Window()
    {
        HeadlessComposition.Run(() =>
        {
            var scheduler = new ManualRecomposerScheduler();
            var engine = new ComponentEngine(new DialogHost(), new AvaloniaTextShaper(), scheduler: scheduler);
            engine.Mount();

            var control = new CompositionRoot(new AvaloniaTextShaper());
            var presenter = new AvaloniaPopupPresenter(control, new AvaloniaTextShaper());
            control.PopupPresenterOverride = presenter;
            control.SetRoot(engine.Root!);
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Background = new global::Avalonia.Media.SolidColorBrush(
                    global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = control,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                using (var _ = HeadlessComposition.Render(window)) { }
                using (var _ = HeadlessComposition.Render(window)) { }

                var root = engine.Root!;
                var button = FindText(root, "打开对话框");
                var point = new Point(
                    button.Position.X + button.ArrangedSize.Width / 2,
                    button.Position.Y + button.ArrangedSize.Height / 2);
                var processor = new PointerInputEventProcessor();
                processor.Process(root, new PointerEvent(
                    PointerEventType.Press,
                    new[] { new PointerInputChange(1, point, point, pressed: true, previousPressed: false) }));
                processor.Process(root, new PointerEvent(
                    PointerEventType.Release,
                    new[] { new PointerInputChange(1, point, point, pressed: false, previousPressed: true) }));
                scheduler.RunFrame();

                var anchor = FindAnchor(root);
                for (var attempt = 0; attempt < 20 && !presenter.IsOpenFor(anchor); attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using (var _ = HeadlessComposition.Render(window)) { }
                }

                Assert.True(presenter.IsOpenFor(anchor), "dialog popup should be open in the real presenter");
                Assert.Single(anchor.ContentRoot.Children);
            }
            finally
            {
                window.Close();
                engine.Dispose();
            }
        });
    }

    /// <summary>未指定 FontFamily 委托平台默认字体（Avalonia $Default → SKTypeface.Default，按系统语言选 UI 字体）。</summary>
    [Fact]
    public void Shaper_Null_Family_Uses_Platform_Default_Font()
    {
        HeadlessComposition.Run(() =>
        {
            var shaper = new AvaloniaTextShaper();
            var style = new TextStyle(null, 14, Color: Color.Hex(0xFFFFFFFF));
            var layout = shaper.Create("继承测试", style, 200);
            Assert.True(layout.Size.Width > 0);
            Assert.True(layout.Size.Height > 0);
        });
    }

    /// <summary>Gallery 结构复现：对话框行在页面 Scroll 内、按钮与 ContentDialog 为兄弟、锚内容为空文本。</summary>
    [Fact]
    public void ContentDialog_Opens_In_Window_Inside_Scroll()
    {
        HeadlessComposition.Run(() =>
        {
            var scheduler = new ManualRecomposerScheduler();
            var engine = new ComponentEngine(new DialogHostInScroll(), new AvaloniaTextShaper(), scheduler: scheduler);
            engine.Mount();

            var control = new CompositionRoot(new AvaloniaTextShaper());
            var presenter = new AvaloniaPopupPresenter(control, new AvaloniaTextShaper());
            control.PopupPresenterOverride = presenter;
            control.SetRoot(engine.Root!);
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Background = new global::Avalonia.Media.SolidColorBrush(
                    global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = control,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                using (var _ = HeadlessComposition.Render(window)) { }
                using (var _ = HeadlessComposition.Render(window)) { }

                var root = engine.Root!;
                var button = FindText(root, "打开对话框");
                var point = new Point(
                    button.Position.X + button.ArrangedSize.Width / 2,
                    button.Position.Y + button.ArrangedSize.Height / 2);
                var processor = new PointerInputEventProcessor();
                processor.Process(root, new PointerEvent(
                    PointerEventType.Press,
                    new[] { new PointerInputChange(1, point, point, pressed: true, previousPressed: false) }));
                processor.Process(root, new PointerEvent(
                    PointerEventType.Release,
                    new[] { new PointerInputChange(1, point, point, pressed: false, previousPressed: true) }));
                scheduler.RunFrame();

                var anchor = FindAnchor(root);
                for (var attempt = 0; attempt < 20 && !presenter.IsOpenFor(anchor); attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using (var _ = HeadlessComposition.Render(window)) { }
                }

                Assert.True(presenter.IsOpenFor(anchor), "dialog popup should be open inside scroll in the real presenter");
                Assert.Single(anchor.ContentRoot.Children);
            }
            finally
            {
                window.Close();
                engine.Dispose();
            }
        });
    }

    /// <summary>键盘路径复现：焦点落到打开按钮后 Enter 激活（Gallery 实机走键盘同样不开的对应面）。</summary>
    [Fact]
    public void ContentDialog_Opens_Via_KeyboardEnter_In_Scroll()
    {
        HeadlessComposition.Run(() =>
        {
            var scheduler = new ManualRecomposerScheduler();
            var engine = new ComponentEngine(new DialogHostInScroll(), new AvaloniaTextShaper(), scheduler: scheduler);
            engine.Mount();

            var control = new CompositionRoot(new AvaloniaTextShaper());
            var presenter = new AvaloniaPopupPresenter(control, new AvaloniaTextShaper());
            control.PopupPresenterOverride = presenter;
            control.SetRoot(engine.Root!);
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Background = new global::Avalonia.Media.SolidColorBrush(
                    global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = control,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                using (var _ = HeadlessComposition.Render(window)) { }
                using (var _ = HeadlessComposition.Render(window)) { }

                var root = engine.Root!;
                var owner = new FocusOwner(root);
                var buttonFocusable = FindFocusableUp(FindText(root, "打开对话框"));
                Assert.NotNull(buttonFocusable);
                for (var attempt = 0; attempt < 10 && !buttonFocusable!.IsFocused; attempt++)
                    Assert.True(owner.MoveFocus(FocusDirection.Next));
                Assert.True(buttonFocusable.IsFocused);

                Assert.True(owner.DispatchKeyEvent(new KeyEvent(Key.Enter, KeyEventType.KeyDown, KeyboardModifiers.None)));
                scheduler.RunFrame();

                var anchor = FindAnchor(root);
                for (var attempt = 0; attempt < 20 && !presenter.IsOpenFor(anchor); attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using (var _ = HeadlessComposition.Render(window)) { }
                }

                Assert.True(presenter.IsOpenFor(anchor), "dialog popup should be open via keyboard Enter");
                Assert.Single(anchor.ContentRoot.Children);
            }
            finally
            {
                window.Close();
                engine.Dispose();
            }
        });
    }

    /// <summary>Gallery 结构全复现：生成型页面经切换进入（同身份槽先占别的生成型页面）、
    /// Section 中间生成层、兄弟按钮、滚动容器——打开后内容须同步进内容根且真实呈现器开窗。</summary>
    [Fact]
    public void ContentDialog_Opens_In_Generated_Switched_Page()
    {
        HeadlessComposition.Run(() =>
        {
            var scheduler = new ManualRecomposerScheduler();
            var engine = new ComponentEngine(new GeneratedHosts.SwitchRoot(), new AvaloniaTextShaper(), scheduler: scheduler);
            engine.Mount();

            var control = new CompositionRoot(new AvaloniaTextShaper());
            var presenter = new AvaloniaPopupPresenter(control, new AvaloniaTextShaper());
            control.PopupPresenterOverride = presenter;
            control.SetRoot(engine.Root!);
            var window = new Window
            {
                Width = 400,
                Height = 300,
                Background = new global::Avalonia.Media.SolidColorBrush(
                    global::Avalonia.Media.Color.FromRgb(0, 0, 0)),
                Content = control,
            };
            window.Styles.Add(new FluentTheme());
            window.Show();
            try
            {
                using (var _ = HeadlessComposition.Render(window)) { }

                var root = engine.Root!;
                var processor = new PointerInputEventProcessor();
                void Click(string text)
                {
                    var node = FindText(root, text);
                    var point = new Point(
                        node.Position.X + node.ArrangedSize.Width / 2,
                        node.Position.Y + node.ArrangedSize.Height / 2);
                    processor.Process(root, new PointerEvent(
                        PointerEventType.Press,
                        new[] { new PointerInputChange(1, point, point, pressed: true, previousPressed: false) }));
                    processor.Process(root, new PointerEvent(
                        PointerEventType.Release,
                        new[] { new PointerInputChange(1, point, point, pressed: false, previousPressed: true) }));
                    scheduler.RunFrame();
                    using (var _ = HeadlessComposition.Render(window)) { }
                }

                // 页面切换：DialogPage 顶替 OtherPage 占同一身份槽（Gallery 导航同构）。
                Click("goto");
                var anchor = FindAnchor(root);
                Assert.Empty(anchor.ContentRoot.Children);

                Click("打开对话框");

                // 先分离断言：页面状态已翻转并重渲染（探针文本），再断言弹窗内容同步。
                Assert.NotNull(FindText(root, "STATE_TRUE"));
                Assert.Single(anchor.ContentRoot.Children);

                for (var attempt = 0; attempt < 20 && !presenter.IsOpenFor(anchor); attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using (var _ = HeadlessComposition.Render(window)) { }
                }

                Assert.True(presenter.IsOpenFor(anchor), "dialog popup should be open in generated switched page");
            }
            finally
            {
                window.Close();
                engine.Dispose();
            }
        });
    }

    // 生成型宿主（Gallery 同构）：切换根 → 生成页面 → Section 生成层（Element 透传 prop）。
    private static partial class GeneratedHosts
    {
        [Composable]
        public static Element SwitchRoot_Render(RenderContext ctx)
        {
            var (page, setPage) = ctx.UseState(false);
            return new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    ctx.Button(ButtonVariant.Filled, () => setPage(true), true, false,
                        new Text { Value = "goto" }),
                    page ? new DialogPage() : new OtherPage(),
                },
            };
        }

        [Composable]
        public static Element OtherPage_Render(RenderContext ctx) =>
            new Text { Value = "other" };

        [Composable]
        public static Element DialogPage_Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            return new Scroll
            {
                State = new ScrollState(),
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Children = new Element[]
                        {
                            new Section("dlg",
                                new Container
                                {
                                    Layout = LayoutKind.Row,
                                    Children = new Element[]
                                    {
                                        new Text { Value = open ? "STATE_TRUE" : "STATE_FALSE" },
                                        ctx.Button(ButtonVariant.Filled, () => setOpen(true), true, false,
                                            new Text { Value = "打开对话框" }),
                                        ctx.ContentDialog(
                                            isOpen: open,
                                            title: "确认",
                                            content: new Text { Value = "内容" },
                                            primaryText: "确定",
                                            onCloseRequest: () => setOpen(false),
                                            anchorContent: new Text { Value = "" }),
                                    },
                                }),
                        },
                    },
                },
            };
        }

        [Composable]
        public static Element Section_Render(RenderContext ctx, string title, Element content) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[] { new Text { Value = title }, content },
            };
    }

    static Focusable? FindFocusableUp(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.Modifiers.Find<Focusable>() is { } focusable)
                return focusable;
        }

        return null;
    }

    static TextNode FindText(Node root, string value)
    {
        if (root is TextNode text && text.Text == value)
            return text;

        foreach (var child in root.Children)
        {
            try { return FindText(child, value); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException($"未找到文本 {value}。");
    }

    static PopupAnchorModifierNode FindAnchor(Node root)
    {
        if (root.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor)
            return anchor;

        foreach (var child in root.Children)
        {
            try { return FindAnchor(child); }
            catch (InvalidOperationException) { }
        }

        throw new InvalidOperationException("未找到 PopupAnchorModifierNode。");
    }

    private sealed record DialogHostInScroll : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            return new Scroll
            {
                State = new ScrollState(),
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Children = new Element[]
                        {
                            new Container
                            {
                                Layout = LayoutKind.Row,
                                Children = new Element[]
                                {
                                    ctx.Button(ButtonVariant.Filled, () => setOpen(true), true, false,
                                        new Text { Value = "打开对话框" }),
                                    ctx.ContentDialog(
                                        isOpen: open,
                                        title: "确认",
                                        content: new Text { Value = "内容" },
                                        primaryText: "确定",
                                        onCloseRequest: () => setOpen(false),
                                        anchorContent: new Text { Value = "" }),
                                },
                            },
                        },
                    },
                },
            };
        }
    }

    private sealed record DialogHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (open, setOpen) = ctx.UseState(false);
            return new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    ctx.Button(ButtonVariant.Filled, () => setOpen(true), true, false,
                        new Text { Value = "打开对话框" }),
                    ctx.ContentDialog(
                        isOpen: open,
                        title: "确认",
                        content: new Text { Value = "内容" },
                        primaryText: "确定",
                        onCloseRequest: () => setOpen(false)),
                },
            };
        }
    }
}
