using System;
using Avalonia;

namespace Reactor.Demo;

/// <summary>
/// Demo 入口：直接启动桌面窗口。界面全部由声明层组件渲染（见 <see cref="DemoComponent"/>）。
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
