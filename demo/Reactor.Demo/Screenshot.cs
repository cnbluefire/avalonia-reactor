using System;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Reactor.Declarative;
using Reactor.Rendering.Avalonia;

namespace Reactor.Demo;

/// <summary>
/// <c>--screenshot [path]</c>：在 headless 平台 + Skia 上创建真实窗口，走一遍
/// <see cref="CompositionRoot"/> / <see cref="CompositionNodeTree"/> 的完整合成，
/// 再从窗口帧缓冲导出 PNG。它不依赖桌面会话，适合 CI 或远程环境。
/// </summary>
public static class Screenshot
{
    public static int Run(string[] args)
    {
        var path = ResolvePath(args);
        var full = Path.GetFullPath(path);

        HeadlessUnitTestSession.StartNew(typeof(HeadlessAppBuilder))
            .Dispatch(() => Capture(full), CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        return 0;
    }

    private static string ResolvePath(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--screenshot")
                return args[i + 1];
        }

        return Path.Combine(Environment.CurrentDirectory, "demo.png");
    }

    private static void Capture(string path)
    {
        const int width = 900;
        const int height = 640;

        var host = new ReactorHost(new DemoComponent(), new AvaloniaTextShaper());
        host.Mount();

        var surface = new CompositionRoot(new AvaloniaTextShaper());
        surface.SetRoot(host.Root!);

        var window = new Window
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(Color.FromRgb(0, 0, 0)),
            Content = surface,
        };

        window.Show();
        try
        {
            for (var attempt = 0; attempt < 20; attempt++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();

                var frame = window.CaptureRenderedFrame();
                if (frame is null)
                    continue;

                using (frame)
                    frame.Save(path, PngBitmapEncoderOptions.Default);

                Console.WriteLine("wrote " + path);
                return;
            }

            throw new InvalidOperationException("headless 窗口没有产生渲染帧。");
        }
        finally
        {
            window.Close();
            host.Dispose();
        }
    }
}

/// <summary>headless 平台入口；必须暴露静态 <c>BuildAvaloniaApp</c>。</summary>
internal static class HeadlessAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Application>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
