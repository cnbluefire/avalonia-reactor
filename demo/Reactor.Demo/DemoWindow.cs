using System;
using Avalonia.Controls;
using Avalonia.Media;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Rendering.Avalonia;

namespace Reactor.Demo;

/// <summary>
/// 桌面窗口。它只做两件事：用组装宿主承载声明层组件、把宿主的显示控件放进窗口。
/// 没有手动接线，也没有任何常驻定时器：调度器、帧时钟、文本整形都在宿主内部，
/// 界面只在状态与动画值变化时刷新。
/// </summary>
public sealed class DemoWindow : Window
{
    private readonly ReactorHost _host;

    public DemoWindow()
    {
        Title = "Reactor on Avalonia — 新项目";
        Width = 900;
        Height = 500;
        Background = new SolidColorBrush(Avalonia.Media.Color.Parse("#1E1E1E"));

        _host = new ReactorHost(new DemoComponent(
            OpenSecondWindow,
            CreateDemoImage(),
            Environment.GetEnvironmentVariable("REACTOR_FRAME_STATS") == "1",
            enabled => _host.FrameStatsOverlayEnabled = enabled));
        Content = _host.View;

        Closed += (_, _) => _host.Dispose();
    }

    /// <summary>打开第二个顶层窗口（多窗口即多个独立 ReactorHost，各自引擎/帧时钟互不影响）。</summary>
    private void OpenSecondWindow()
    {
        var window = new SecondWindow();
        window.Show();
    }

    /// <summary>程序生成的演示位图（四象限色块 + 中心白圆，96×96）：供图片 Stretch 对比演示。</summary>
    private static AvaloniaImage CreateDemoImage()
    {
        var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(
            new Avalonia.PixelSize(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            context.DrawRectangle(
                new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Colors.Red), null,
                new Avalonia.Rect(0, 0, 48, 48));
            context.DrawRectangle(
                new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Colors.LimeGreen), null,
                new Avalonia.Rect(48, 0, 48, 48));
            context.DrawRectangle(
                new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Colors.RoyalBlue), null,
                new Avalonia.Rect(0, 48, 48, 48));
            context.DrawRectangle(
                new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Colors.Gold), null,
                new Avalonia.Rect(48, 48, 48, 48));
            context.DrawEllipse(
                new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Colors.White), null,
                new Avalonia.Point(48, 48), 14, 14);
        }

        return new AvaloniaImage(bitmap);
    }

    /// <summary>演示用第二窗口：独立 ReactorHost 承载简单组件，可自关。</summary>
    private sealed class SecondWindow : Window
    {
        private readonly ReactorHost _host;

        public SecondWindow()
        {
            Title = "第二个窗口";
            Width = 360;
            Height = 220;
            Background = new SolidColorBrush(Avalonia.Media.Color.Parse("#1E1E1E"));

            _host = new ReactorHost(new SecondComponent(() => Close()));
            Content = _host.View;

            Closed += (_, _) => _host.Dispose();
        }
    }

    private sealed class SecondComponent(Action onClose) : Component
    {
        public override Element Render() =>
            new ContainerElement
            {
                Layout = LayoutKind.Column,
                Spacing = 12,
                Modifier = new PaddingElement(Reactor.Core.Thickness.All(16)),
                Children = new Element[]
                {
                    new TextElement { Text = "独立第二窗口（独立引擎/帧时钟）" },
                    new ContainerElement
                    {
                        Layout = LayoutKind.Box,
                        Modifier = new ClickableElement(onClose)
                            .Then(new PaddingElement(new Reactor.Core.Thickness(10, 6, 10, 6))),
                        Children = new Element[]
                        {
                            new TextElement { Text = "关闭此窗口" },
                        },
                    },
                },
            };
    }
}
