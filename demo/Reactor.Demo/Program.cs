using System;
using Avalonia;

namespace Reactor.Demo;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (Array.IndexOf(args, "--selftest") >= 0)
            return SelfTest.Run();

        if (Array.IndexOf(args, "--screenshot") >= 0)
            return Screenshot.Run(args);

        if (Array.IndexOf(args, "--layerlab") >= 0)
            return LayerLab.Run();

        if (Array.IndexOf(args, "--textbench") >= 0)
            return TextBench.Run();

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
