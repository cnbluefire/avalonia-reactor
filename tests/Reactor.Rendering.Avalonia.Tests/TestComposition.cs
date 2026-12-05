using System;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>
/// 测试专用的合成环境。
/// Avalonia 没有公开的“无窗口 Compositor”构造方式：默认合成器只在平台初始化时创建，
/// 而离屏测试没有那套启动流程。这里复用 Avalonia 12.2.1 内部的 RenderLoop，
/// 通过反射创建 Composititor；版本不匹配时会直接抛异常，不会静默跳过。
/// </summary>
internal static class TestComposition
{
    private static readonly Lazy<Compositor> SharedCompositor = new(CreateCompositor);

    public static Compositor Compositor => SharedCompositor.Value;

    /// <summary>
    /// 把 ImmediateDrawingContext 画到离屏位图上。
    /// RenderTargetBitmap 内部的 IDrawingContextImpl 可以包成 Composition 的立即绘制上下文，
    /// 因此不需要真实窗口也能验证 CompositionCustomVisualHandler 的输出。
    /// </summary>
    public static RenderTargetBitmap RenderImmediate(
        int width,
        int height,
        Action<ImmediateDrawingContext> draw)
    {
        if (draw is null)
            throw new ArgumentNullException(nameof(draw));

        var target = new RenderTargetBitmap(new PixelSize(width, height));

        using var drawingContext = target.CreateDrawingContext();
        var implField = drawingContext.GetType().GetField(
            "_impl",
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (implField is null)
            throw new NotSupportedException("无法取得 RenderTargetBitmap 的 IDrawingContextImpl。");

        var impl = (IDrawingContextImpl)implField.GetValue(drawingContext)!;
        var constructor = typeof(ImmediateDrawingContext)
            .GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .First(c => c.GetParameters().Length == 2);

        var immediate = (ImmediateDrawingContext)constructor.Invoke(new object?[] { impl, false });
        draw(immediate);

        return target;
    }

    private static Compositor CreateCompositor()
    {
        var loopType = typeof(Compositor).Assembly.GetType("Avalonia.Rendering.DefaultRenderLoop")
            ?? throw new NotSupportedException("Avalonia 12.2.1 缺少 DefaultRenderLoop。");

        var loopConstructor = loopType
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .First();

        var timerConstructor = typeof(global::Avalonia.Rendering.DefaultRenderTimer)
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .First();

        var timer = timerConstructor.Invoke(new object?[] { 60 });
        var loop = loopConstructor.Invoke(new object?[] { timer });

        var compositorConstructor = typeof(Compositor)
            .GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .First(c => c.GetParameters().Length == 3);

        return (Compositor)compositorConstructor.Invoke(new object?[] { loop, null, true });
    }
}
