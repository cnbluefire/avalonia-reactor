using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Reactor.Rendering.Avalonia.PixelTests;

/// <summary>
/// Composition 路径的离屏端到端测试环境。
///
/// 这里启动 Avalonia 的 headless 平台和真实 <see cref="Compositor"/>，把
/// <see cref="CompositionRoot"/> 放进窗口，让整棵 <see cref="CompositionNodeTree"/> 真正参与合成，
/// 再从窗口帧缓冲读像素。
///
/// 为什么单独一个测试项目：headless 平台、窗口、渲染计时器和 <c>Dispatcher.UIThread</c>
/// 都是进程级全局状态。渲染测试项目里另有一个用反射构造的离屏 <c>Compositor</c>，
/// 两者在同一进程里会互相抢占渲染循环，导致窗口偶发拿不到帧。分成独立进程后，
/// 这里只保留 headless 一条渲染路径，结果与测试顺序无关。
///
/// Avalonia 的 headless XUnit 集成只支持 xunit v3，而本仓库仍是 xunit v2；因此直接用
/// <see cref="HeadlessUnitTestSession"/> 把测试动作派发到 Avalonia 线程，不替换测试框架。
/// </summary>
internal static class HeadlessComposition
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(CreateSession);

    /// <summary>在 Avalonia UI 线程上同步执行一个测试动作。</summary>
    public static void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Session.Value.Dispatch(action, CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 走完一次布局和渲染，并抓取窗口当前帧。
    /// 返回的位图由调用方释放。
    /// </summary>
    public static WriteableBitmap Render(TopLevel window)
    {
        ArgumentNullException.ThrowIfNull(window);

        for (var attempt = 0; attempt < 20; attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();

            var frame = window.CaptureRenderedFrame();
            if (frame is not null)
                return frame;
        }

        throw new InvalidOperationException("Headless 窗口没有产生渲染帧。");
    }

    /// <summary>创建一个黑色背景窗口，便于像素测试有确定的底色。</summary>
    public static Window Show(Control content, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(content);

        var window = new Window
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(Color.FromRgb(0, 0, 0)),
            Content = content,
        };

        window.Show();
        return window;
    }

    private static HeadlessUnitTestSession CreateSession() =>
        HeadlessUnitTestSession.StartNew(typeof(HeadlessAppBuilder));
}

/// <summary>headless 平台的应用入口；必须暴露静态 <c>BuildAvaloniaApp</c>。</summary>
internal static class HeadlessAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Application>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
}
