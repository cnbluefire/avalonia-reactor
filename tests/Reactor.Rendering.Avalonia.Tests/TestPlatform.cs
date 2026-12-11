namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>
/// 后端测试只需要 Skia 的离屏渲染接口。平台初始化必须落在 TestComposition 的专用 UI 线程上
///（Avalonia 分发所有者在首次初始化时定格，xUnit 执行线程在池中轮换，任何池线程上的初始化
/// 都会让组合器构造校验失败）——本类型只做转发与幂等门，真正初始化在专用线程内经
/// <see cref="InitializePlatform"/> 完成（由 TestComposition 静态构造触发）。
/// </summary>
internal static class TestPlatform
{
    private static readonly object Gate = new();
    private static bool _initialized;

    /// <summary>确保平台就绪：转发到专用 UI 线程完成初始化（任意线程可调用，含模块静态构造）。</summary>
    internal static void Initialize() => TestComposition.EnsureUiThreadReady();

    /// <summary>在专用 UI 线程上完成 Skia 平台初始化（幂等）。</summary>
    internal static void InitializePlatform()
    {
        lock (Gate)
        {
            if (_initialized)
                return;

            global::Avalonia.Skia.SkiaPlatform.Initialize();
            _initialized = true;
        }
    }
}
