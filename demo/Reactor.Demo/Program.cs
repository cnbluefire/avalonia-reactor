using System;
using System.IO;
using System.Linq;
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
        if (args.Contains("--health"))
            return ReactorHealth.Run("Reactor.Demo");

        // 分层诊断：REACTOR_DIAG=1|all|layout,popup… + REACTOR_DIAG_LEVEL 开启（兼容 REACTOR_SCROLL_DIAG=1），
        // 日志写到临时目录 scroll-diag.log。
        Reactor.Core.Diag.EnableFromEnvironment(
            Path.Combine(Path.GetTempPath(), "opencode", "scroll-diag.log"));

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
