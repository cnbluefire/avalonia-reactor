using System;
using Avalonia;

namespace Reactor.AppDemo;

/// <summary>示例应用入口：登录 → 搜索列表小应用（全部组件/滚动/输入均走本框架）。</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
