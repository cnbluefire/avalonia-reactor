using System;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Reactor.Rendering.Avalonia;

namespace Reactor.Demo;

/// <summary>
/// 桌面窗口。它只做三件事：用组装宿主承载声明层组件、用计时器驱动一个示例状态、
/// 把宿主的显示控件放进窗口。没有手动接线：调度器、帧时钟、文本整形都在宿主内部。
/// </summary>
public sealed class DemoWindow : Window
{
    private readonly DemoComponent _component = new();
    private readonly ReactorHost _host;
    private readonly DispatcherTimer _timer;

    public DemoWindow()
    {
        Title = "Reactor on Avalonia — 新项目";
        Width = 900;
        Height = 640;
        Background = new SolidColorBrush(Color.Parse("#1E1E1E"));

        _host = new ReactorHost(_component);
        Content = _host.View;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => _component.AdvancePulse();
        _timer.Start();

        Closed += (_, _) =>
        {
            _timer.Stop();
            _host.Dispose();
        };
    }
}
