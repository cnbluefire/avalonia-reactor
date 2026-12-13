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

/// <summary>Gallery 结构复现：Row[导航, Box[Scroll[Column[页按钮]]]] 内按钮点击应激活。</summary>
public sealed class GalleryScrollClickTests
{
    static int Clicks;

    [Fact]
    public void Button_Inside_Nested_Scroll_Activates()
    {
        HeadlessComposition.Run(() =>
        {
            Clicks = 0;
            var scheduler = new ManualRecomposerScheduler();
            var engine = new ComponentEngine(new ShellHost(), new AvaloniaTextShaper(), scheduler: scheduler);
            engine.Mount();

            var control = new CompositionRoot(new AvaloniaTextShaper());
            control.SetRoot(engine.Root!);
            var window = new Window
            {
                Width = 800,
                Height = 500,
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
                var text = FindText(root, "点我");
                var point = new Point(
                    text.Position.X + text.ArrangedSize.Width / 2,
                    text.Position.Y + text.ArrangedSize.Height / 2);
                var processor = new PointerInputEventProcessor();
                processor.Process(root, new PointerEvent(
                    PointerEventType.Press,
                    new[] { new PointerInputChange(1, point, point, pressed: true, previousPressed: false) }));
                processor.Process(root, new PointerEvent(
                    PointerEventType.Release,
                    new[] { new PointerInputChange(1, point, point, pressed: false, previousPressed: true) }));
                scheduler.RunFrame();
                using (var _ = HeadlessComposition.Render(window)) { }

                Assert.Equal(1, Clicks);
            }
            finally
            {
                window.Close();
                engine.Dispose();
            }
        });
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

    private sealed record ShellHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var scrollState = ctx.UseMemo(() => new ScrollState());
            return new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        Modifier = Modifier.Empty.Then(new SizeElement(210, null)),
                    },
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        VerticalAlignment = VerticalAlignment.Stretch,
                        Children = new Element[]
                        {
                            new Scroll
                            {
                                State = scrollState,
                                Children = new Element[]
                                {
                                    new Container
                                    {
                                        Layout = LayoutKind.Column,
                                        HorizontalAlignment = HorizontalAlignment.Stretch,
                                        Padding = new Thickness(24, 24, 24, 32),
                                        Children = new Element[] { new PageHost() },
                                    },
                                },
                            },
                        },
                    },
                },
            };
        }
    }

    private sealed record PageHost : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var (clicks, setClicks) = ctx.UseState(0);
            return ctx.Button(ButtonVariant.Filled, () =>
            {
                Clicks++;
                setClicks(clicks + 1);
            }, true, false, new Text { Value = "点我" });
        }
    }
}
