using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>一个可变的引用盒子，跨渲染保留同一个实例�?/summary>
public sealed class Ref<T>
{
    public Ref(T value)
    {
        Value = value;
    }

    public T Value { get; set; }
}

/// <summary>
/// 一个钩子槽位。保�?UseState 的值、UseEffect 的依赖和清理函数、UseMemo 的缓存�?/// </summary>
public sealed class HookSlot
{
    public object? Value;

    public bool HasValue;

    public object?[] Dependencies = Array.Empty<object?>();

    public Action? Cleanup;
}

/// <summary>
/// 每个组件实例一份的钩子上下文。它保证同一位置的钩子跨渲染拿到同一个槽位�?///
/// 状态写入只通知 <see cref="Recomposer"/>“需要重组合”，
/// 具体在本批的哪一次组合里生效由它决定（见 <see cref="Recomposer"/>）�?/// </summary>
public sealed class RenderContext
{
    private readonly List<HookSlot> _slots = new();
    private readonly Action _onStateChanged;
    private int _cursor;

    public RenderContext(Action? onStateChanged = null)
    {
        _onStateChanged = onStateChanged ?? (() => { });
    }

    /// <summary>宿主注入的帧时钟（动画钩子用）；未注入时动画钩子会明确报错。</summary>
    internal MonotonicFrameClock? FrameClock { get; set; }

    internal void BeginRender() => _cursor = 0;

    public (T Value, Action<T> Set) UseState<T>(T initialValue)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = initialValue;
            slot.HasValue = true;
        }

        var set = new Action<T>(value =>
        {
            if (EqualityComparer<T>.Default.Equals((T)slot.Value!, value))
                return;

            slot.Value = value;
            _onStateChanged();
        });

        return ((T)slot.Value!, set);
    }

    /// <summary>
    /// 可观察状态钩子：同一位置跨渲染返回同一�?<see cref="SnapshotState{T}"/>�?    /// 它与 <see cref="UseState{T}"/> 的区别是写入不要求重组合—�?    /// 测量/绘制期间读它的节点会�?Core 的观察关系自动失效�?    /// </summary>
    public SnapshotState<T> UseSnapshotState<T>(T initialValue)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = new SnapshotState<T>(initialValue);
            slot.HasValue = true;
        }

        return (SnapshotState<T>)slot.Value!;
    }

    public T UseMemo<T>(Func<T> factory, params object?[] dependencies)
    {
        var slot = NextSlot();

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Value = factory();
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }

        return (T)slot.Value!;
    }

    public void UseEffect(Action effect, params object?[] dependencies)
    {
        var slot = NextSlot();

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Cleanup?.Invoke();
            effect();
            slot.Cleanup = null;
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }
    }

    public void UseEffect(Func<Action?> effect, params object?[] dependencies)
    {
        var slot = NextSlot();

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Cleanup?.Invoke();
            slot.Cleanup = effect();
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }
    }

    public Ref<T> UseRef<T>(T initialValue)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = new Ref<T>(initialValue);
            slot.HasValue = true;
        }

        return (Ref<T>)slot.Value!;
    }

    /// <summary>组件卸载时调用所有已注册的清理函数�?/summary>
    public void DisposeEffects()
    {
        foreach (var slot in _slots)
        {
            slot.Cleanup?.Invoke();
            slot.Cleanup = null;
        }
    }

    private HookSlot NextSlot()
    {
        if (_cursor == _slots.Count)
            _slots.Add(new HookSlot());

        return _slots[_cursor++];
    }

    private static bool DependenciesEqual(object?[] left, object?[] right)
    {
        if (left.Length != right.Length)
            return false;

        for (var i = 0; i < left.Length; i++)
        {
            if (!Equals(left[i], right[i]))
                return false;
        }

        return true;
    }
}

/// <summary>
/// 有状�?UI 逻辑的基类。Render 返回一�?Element 树；
/// 钩子方法只读�?RenderContext，不直接创建或修�?Node�?/// </summary>
public abstract class Component
{
    internal RenderContext? Context { get; set; }

    public abstract Element Render();

    protected (T Value, Action<T> Set) UseState<T>(T initialValue) =>
        RequireContext().UseState(initialValue);

    /// <summary>�?<see cref="RenderContext.UseSnapshotState{T}"/>�?/summary>
    protected SnapshotState<T> UseSnapshotState<T>(T initialValue) =>
        RequireContext().UseSnapshotState(initialValue);

    protected T UseMemo<T>(Func<T> factory, params object?[] dependencies) =>
        RequireContext().UseMemo(factory, dependencies);

    protected void UseEffect(Action effect, params object?[] dependencies) =>
        RequireContext().UseEffect(effect, dependencies);

    protected void UseEffect(Func<Action?> effect, params object?[] dependencies) =>
        RequireContext().UseEffect(effect, dependencies);

    protected Ref<T> UseRef<T>(T initialValue) =>
        RequireContext().UseRef(initialValue);

    private RenderContext RequireContext() =>
        Context ?? throw new InvalidOperationException(
            "Component.Render must be called through ComponentEngine/Reconciler.");
}

/// <summary>带参数的组件基类。参数变化时由宿主决定是否重�?Render�?/summary>
public abstract class Component<TProps> : Component
{
    public TProps Props { get; internal set; } = default!;
}
