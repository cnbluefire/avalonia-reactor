using System;
using System.IO;
using System.Linq;
using Avalonia;

namespace Reactor.Gallery;

/// <summary>Gallery 入口：桌面窗口承载控件展示页（见 <see cref="GalleryComponent"/>）。</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--health"))
            return ReactorHealth.Run("Reactor.Gallery");

        // 分层诊断：REACTOR_DIAG=1|all|layout,popup… + REACTOR_DIAG_LEVEL 开启（兼容 REACTOR_SCROLL_DIAG=1）。
        Reactor.Core.Diag.EnableFromEnvironment(
            Path.Combine(Path.GetTempPath(), "opencode", "scroll-diag.log"));

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
