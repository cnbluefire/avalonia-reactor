using Avalonia.Controls;
using Avalonia.Media;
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
        Height = 1120;
        Background = new SolidColorBrush(Color.Parse("#1E1E1E"));

        _host = new ReactorHost(new DemoComponent());
        Content = _host.View;

        Closed += (_, _) => _host.Dispose();
    }
}
