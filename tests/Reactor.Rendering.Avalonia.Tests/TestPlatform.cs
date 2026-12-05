using System.Runtime.CompilerServices;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>
/// 后端测试只需要 Skia 的离屏渲染接口。模块初始化时注册一次，所有测试共享。
/// </summary>
internal static class TestPlatform
{
    private static readonly object Gate = new();
    private static bool _initialized;

    [ModuleInitializer]
    internal static void Initialize()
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
