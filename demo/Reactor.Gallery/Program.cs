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
