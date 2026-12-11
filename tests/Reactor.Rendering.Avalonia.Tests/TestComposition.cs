using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading;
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
/// 线程模型：Avalonia 分发所有者在首次平台初始化时定格，组合器构造期校验当前线程，
/// xUnit 执行线程在池中轮换，故全部组合器触碰经专用 UI 线程串行执行（见 <see cref="Run"/>）：
/// 专用线程完成平台初始化并成为分发所有者、创建共享组合器，后续用例体经队列 marshaling 到该线程。
/// </summary>
internal static class TestComposition
{
    private static readonly BlockingCollection<Action> UiQueue = new();
    private static readonly ManualResetEventSlim UiReady = new();
    private static readonly object UiGate = new();
    private static Thread? _uiThread;
    private static Compositor? _compositor;
    private static Exception? _initError;

    // 注意：专用线程的启动必须走 EnsureUiThreadReady 的显式懒启动，不能放进本类型静态构造——
    // 静态构造在 UiReady 上等待时，UI 线程回头调用本类型静态方法（如 CreateCompositor）会被
    // 类型初始化锁挡住，形成自死锁。显式启动时字段初始化已先行完成，无此问题。

    /// <summary>等待专用 UI 线程就绪（首次调用在锁内启动线程，锁外等就绪信号；UI 线程自身调用直接返回）。</summary>
    internal static void EnsureUiThreadReady()
    {
        Thread thread;
        lock (UiGate)
        {
            _uiThread ??= new Thread(UiThreadMain) { IsBackground = true, Name = "ReactorTestUiThread" };
            thread = _uiThread;
            if (!_uiThread.IsAlive)
                _uiThread.Start();
        }

        if (Environment.CurrentManagedThreadId == thread.ManagedThreadId)
            return;

        UiReady.Wait();
        if (_initError is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_initError).Throw();
    }

    private static void UiThreadMain()
    {
        try
        {
            TestPlatform.InitializePlatform();
            _compositor = CreateCompositor();
        }
        catch (Exception ex)
        {
            _initError = ex;
        }
        finally
        {
            UiReady.Set();
        }

        foreach (var work in UiQueue.GetConsumingEnumerable())
        {
            try
            {
                work();
            }
            catch
            {
                // Run() 内部已将异常捕获回调用方，此处兜底防专用线程退出。
            }
        }
    }

    /// <summary>共享组合器（在专用 UI 线程上创建，与全部组合器触碰同线程）。</summary>
    public static Compositor Compositor
    {
        get
        {
            EnsureUiThreadReady();
            return _compositor!;
        }
    }

    /// <summary>在专用 UI 线程上执行动作并同步等待完成（异常原样抛出）；已在该线程则直行。</summary>
    public static void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        EnsureUiThreadReady();
        if (_uiThread is not null && Environment.CurrentManagedThreadId == _uiThread.ManagedThreadId)
        {
            action();
            return;
        }

        Exception? error = null;
        using var done = new ManualResetEventSlim();
        UiQueue.Add(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait();
        if (error is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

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
