using Avalonia.Controls;
using Avalonia.Media;
using Reactor.Rendering.Avalonia;

namespace Reactor.AppDemo;

/// <summary>示例应用窗口：只承载 ReactorHost（与 Demo 同模式，无手动接线）。</summary>
public sealed class AppWindow : Window
{
    private readonly ReactorHost _host;

    public AppWindow()
    {
        Title = "Reactor AppDemo — 登录与列表";
        Width = 480;
        Height = 640;
        Background = new SolidColorBrush(Color.Parse("#1E1E1E"));

        _host = new ReactorHost(new AppComponent());
        Content = _host.View;

        Closed += (_, _) => _host.Dispose();
    }
}
