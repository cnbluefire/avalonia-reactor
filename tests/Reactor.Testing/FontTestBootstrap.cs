using System;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;

namespace Reactor.Testing;

/// <summary>
/// 共享字体平台引导：仅真实文本量测需要 IFontManagerImpl 注册。
/// SetupWithoutStarting 只装服务、不建窗不进消息循环；全进程单次（Lazy 共享），
/// 避免多测试类并行各自初始化时竞态抛错。
/// </summary>
public static class FontTestBootstrap
{
    static readonly Lazy<bool> Boot = new(() =>
    {
        AppBuilder.Configure<Application>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .SetupWithoutStarting();
        return true;
    });

    public static void Ensure() => _ = Boot.Value;
}
