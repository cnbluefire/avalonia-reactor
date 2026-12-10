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

        // 滚动手感诊断：REACTOR_SCROLL_DIAG=1 开启，日志写到临时目录 scroll-diag.log。
        if (Environment.GetEnvironmentVariable("REACTOR_SCROLL_DIAG") == "1")
        {
            var path = Path.Combine(
                Path.GetTempPath(), "opencode", "scroll-diag.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Reactor.Core.ScrollDiagnostics.Enable(path);
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
