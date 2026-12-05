using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Declarative;

/// <summary>一个可变的引用盒子，跨渲染保留同一个实例。</summary>
public sealed class Ref<T>
{
    public Ref(T value)
    {
        Value = value;
    }

    public T Value { get; set; }
}

/// <summary>
/// 一个钩子槽位。保存 UseState 的值、UseEffect 的依赖和清理函数、UseMemo 的缓存。
/// </summary>
public sealed class HookSlot
{
    public object? Value;

    public bool HasValue;

    public object?[] Dependencies = Array.Empty<object?>();

    public Action? Cleanup;
}

/// <summary>
/// 每个组件实例一份的钩子上下文。它保证同一位置的钩子跨渲染拿到同一个槽位。
/// </summary>
public sealed class RenderContext
{
    private readonly List<HookSlot> _slots = new();
    private readonly Action _onStateChanged;
    private int _cursor;

    public RenderContext(Action? onStateChanged = null)
    {
        _onStateChanged = onStateChanged ?? (() => { });
    }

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

    /// <summary>组件卸载时调用所有已注册的清理函数。</summary>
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
/// 有状态 UI 逻辑的基类。Render 返回一棵 Element 树；
/// 钩子方法只读写 RenderContext，不直接创建或修改 Node。
/// </summary>
public abstract class Component
{
    internal RenderContext? Context { get; set; }

    public abstract Element Render();

    protected (T Value, Action<T> Set) UseState<T>(T initialValue) =>
        RequireContext().UseState(initialValue);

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
            "Component.Render must be called through ReactorHost/Reconciler.");
}

/// <summary>带参数的组件基类。参数变化时由宿主决定是否重新 Render。</summary>
public abstract class Component<TProps> : Component
{
    public TProps Props { get; internal set; } = default!;
}

/// <summary>
/// 把同一帧内的多次状态变化合并成一次渲染请求。
/// </summary>
public sealed class RenderScheduler
{
    private bool _scheduled;

    public event Action? RenderRequested;

    public void Request()
    {
        if (_scheduled)
            return;

        _scheduled = true;
        RenderRequested?.Invoke();
    }

    internal void Reset() => _scheduled = false;
}
