using System;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Platform;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Composition 的 <see cref="ImmediateDrawingContext"/> 适配成普通 <see cref="DrawingContext"/>。
///
/// 为什么需要它：Composition 的 <see cref="ImmediateDrawingContext"/> 只公开矩形、位图、
/// 字形等少量方法，没有 DrawGeometry / DrawText(FormattedText) / RoundedRect 的完整重载。
/// Avalonia 12.2.1 内部有一个 <c>PlatformDrawingContext</c>，可以用同一个
/// <see cref="IDrawingContextImpl"/> 包出完整的 <see cref="DrawingContext"/>。
/// 这样 Composition 后端就能直接复用 <see cref="DrawReplay"/>，保证输出和旧后端逐条一致。
///
/// 这是一个受控的版本桥：只依赖 NuGet 里的 Avalonia 程序集，不引用 Avalonia 源码。
/// 如果未来版本移除了该内部类型，会在这里抛出带明确信息的异常，而不是静默画错。
/// </summary>
internal static class ImmediateDrawingContextAdapter
{
    private static readonly ConstructorInfo? PlatformDrawingContextConstructor = FindConstructor();

    public static DrawingContext Create(ImmediateDrawingContext context)
    {
        if (context is null)
            throw new ArgumentNullException(nameof(context));

        if (PlatformDrawingContextConstructor is null)
        {
            throw new NotSupportedException(
                "Avalonia 12.2.1 的 Avalonia.Media.PlatformDrawingContext 不可用；" +
                "Composition 后端无法把 ImmediateDrawingContext 适配成 DrawingContext。");
        }

        // ownsImpl: false —— IDrawingContextImpl 的生命周期属于传入的 ImmediateDrawingContext。
        return (DrawingContext)PlatformDrawingContextConstructor.Invoke(
            new object[] { context.PlatformImpl, false });
    }

    private static ConstructorInfo? FindConstructor()
    {
        var type = typeof(DrawingContext).Assembly.GetType("Avalonia.Media.PlatformDrawingContext");
        return type?.GetConstructor(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            types: new[] { typeof(IDrawingContextImpl), typeof(bool) },
            modifiers: null);
    }
}
