using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 环境帧静态钩子入口：函数组件体内不经 ctx 参数、直接以静态形式调 hooks，
/// 帧上下文由协调器在展开该元素时压入（见 <see cref="FrameAmbient"/>）。
/// 无环境帧（渲染期外）调用会明确抛错。
/// </summary>
public static class Hooks
{
    static RenderContext Current =>
        FrameAmbient.Current ??
        throw new InvalidOperationException(
            "Hooks must be called during Render (no ambient frame is present). " +
            "Call them from a [Composable] function body expanded by the reconciler.");

    [ReactorHook]
    public static (T Value, Action<T> Set) UseState<T>(T initialValue) =>
        Current.UseState(initialValue);

    [ReactorHook]
    public static SnapshotState<T> UseSnapshotState<T>(T initialValue) =>
        Current.UseSnapshotState(initialValue);

    [ReactorHook]
    public static T UseMemo<T>(Func<T> factory, params object?[] dependencies) =>
        Current.UseMemo(factory, dependencies);

    [ReactorHook]
    public static void UseEffect(Action effect, params object?[] dependencies) =>
        Current.UseEffect(effect, dependencies);

    [ReactorHook]
    public static void UseEffect(Func<Action?> effect, params object?[] dependencies) =>
        Current.UseEffect(effect, dependencies);

    [ReactorHook]
    public static Ref<T> UseRef<T>(T initialValue) =>
        Current.UseRef(initialValue);

    [ReactorHook]
    public static InteractionState UseInteraction() =>
        Current.UseInteraction();
}
