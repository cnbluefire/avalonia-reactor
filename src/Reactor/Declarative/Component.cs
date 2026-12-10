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
    private AnimationSpec<float>? _pendingSpec;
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

            // 状态写下时捕获环境动画规格（微软 spec 042 式）：调度跳板可能丢执行上下文，
            // 把意图快照在这里，下一轮渲染的声明式动画直接消费。
            if (AnimationAmbient.Capture() is { } ambient)
                _pendingSpec = ambient;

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

    /// <summary>
    /// 可动画值钩子：同一位置跨渲染返回同一份 <see cref="Animatable{T,V}"/>。
    /// 读取它的 <see cref="Animatable{T,V}.Value"/> 会被快照跟踪（组合/测量/绘制阶段均可），
    /// 因此 <see cref="Animatable{T,V}.AnimateTo"/> 逐帧写值时观察者自动更新，动画停下后不再请求帧。
    /// 组件销毁时自动停止动画。
    /// </summary>
    public Animatable<T, V> UseAnimatable<T, V>(T initialValue, TwoWayConverter<T, V> converter)
        where V : AnimationVector
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            var animatable = new Animatable<T, V>(initialValue, converter, FrameClock);
            slot.Value = animatable;
            slot.HasValue = true;
            slot.Cleanup = animatable.Stop;
        }

        return (Animatable<T, V>)slot.Value!;
    }

    /// <summary>
    /// 声明式动画值（对应 Compose 的 <c>animateValueAsState</c>）：
    /// 每次渲染比较目标值，变了就自动发起动画（朝上次目标的当前速度重定向）。
    /// 第一次渲染直接以目标值为初值，不产生动画。需要在渲染上下文里配置过帧时钟。
    /// </summary>
    public Animatable<T, V> AnimateValueAsState<T, V>(
        T targetValue,
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter)
        where V : AnimationVector
    {
        ArgumentNullException.ThrowIfNull(animationSpec);

        // 环境事务规格（setter 写下时捕获）优先于声明处规格，本轮渲染由首个声明式动画消费。
        var ambientSpec = _pendingSpec as AnimationSpec<T>;
        _pendingSpec = null;

        var animatable = UseAnimatable(targetValue, converter);

        if (!EqualityComparer<T>.Default.Equals(animatable.TargetValue, targetValue))
        {
            var clock = FrameClock ?? animatable.BoundClock ?? throw new InvalidOperationException(
                "AnimateValueAsState 需要帧时钟：请在创建 ComponentEngine 时注入 frameClock" +
                "（生产经渲染层 ReactorHost 自动接好，测试注入手动时钟）。");
            animatable.BindClock(clock);

            _ = animatable.AnimateTo(targetValue, ambientSpec ?? animationSpec);
        }

        return animatable;
    }

    /// <summary>
    /// 状态转换钩子（对应 Compose 的 <c>updateStateTransition</c>）：
    /// 每次渲染把当前状态同步给转换对象，不同于上次状态时自动重定向其绑定的动画。
    /// </summary>
    public StateTransition<S> UseTransition<S>(S state)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            var clock = FrameClock ?? throw new InvalidOperationException(
                "UseTransition 需要帧时钟：请在创建 ComponentEngine 时注入 frameClock" +
                "（生产经渲染层 ReactorHost 自动接好，测试注入手动时钟）。");

            var transition = new StateTransition<S>(state, clock);
            slot.Value = transition;
            slot.HasValue = true;
            slot.Cleanup = transition.Dispose;
        }

        var result = (StateTransition<S>)slot.Value!;
        if (!EqualityComparer<S>.Default.Equals(result.State, state))
            result.SetTargetState(state);

        return result;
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

    /// <summary>
    /// 合成引用钩子：返回跨渲染稳定的 <see cref="CompositionRef"/>，经 .CompositionRef(ref) 挂到目标元素上后，
    /// 渲染层把该元素节点的 `CompositionVisual` 直接交给 mount 回调、解绑时交给 unmount 回调；
    /// 回调里可用原始 CompositionVisual 启动合成动画（如转圈），全程不经过快照状态、不通知 UI 更新。
    /// 每次渲染传入最新回调即可（令牌同一实例，回调随后更新）。
    /// </summary>
    public CompositionRef UseCompositionRef(
        Action<global::Avalonia.Rendering.Composition.CompositionVisual>? mount = null,
        Action<global::Avalonia.Rendering.Composition.CompositionVisual>? unmount = null)
    {
        var slot = NextSlot();

        if (!slot.HasValue)
        {
            slot.Value = new CompositionRef(mount, unmount);
            slot.HasValue = true;
        }
        else
        {
            var existing = (CompositionRef)slot.Value!;
            existing.MountCallback = mount;
            existing.UnmountCallback = unmount;
        }

        return (CompositionRef)slot.Value!;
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

    /// <summary>见 <see cref="RenderContext.UseAnimatable{T,V}"/>。</summary>
    protected Animatable<T, V> UseAnimatable<T, V>(T initialValue, TwoWayConverter<T, V> converter)
        where V : AnimationVector =>
        RequireContext().UseAnimatable(initialValue, converter);

    /// <summary>见 <see cref="RenderContext.AnimateValueAsState{T,V}"/>。</summary>
    protected Animatable<T, V> AnimateValueAsState<T, V>(
        T targetValue,
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter)
        where V : AnimationVector =>
        RequireContext().AnimateValueAsState(targetValue, animationSpec, converter);

    /// <summary>见 <see cref="RenderContext.UseTransition{S}"/>。</summary>
    protected StateTransition<S> UseTransition<S>(S state) =>
        RequireContext().UseTransition(state);

    protected T UseMemo<T>(Func<T> factory, params object?[] dependencies) =>
        RequireContext().UseMemo(factory, dependencies);

    protected void UseEffect(Action effect, params object?[] dependencies) =>
        RequireContext().UseEffect(effect, dependencies);

    protected void UseEffect(Func<Action?> effect, params object?[] dependencies) =>
        RequireContext().UseEffect(effect, dependencies);

    protected Ref<T> UseRef<T>(T initialValue) =>
        RequireContext().UseRef(initialValue);

    /// <summary>合成引用钩子，见 <see cref="RenderContext.UseCompositionRef"/>。</summary>
    protected CompositionRef UseCompositionRef(
        Action<global::Avalonia.Rendering.Composition.CompositionVisual>? mount = null,
        Action<global::Avalonia.Rendering.Composition.CompositionVisual>? unmount = null) =>
        RequireContext().UseCompositionRef(mount, unmount);

    private RenderContext RequireContext() =>
        Context ?? throw new InvalidOperationException(
            "Component.Render must be called through ComponentEngine/Reconciler.");
}

/// <summary>带参数的组件基类。参数变化时由宿主决定是否重�?Render�?/summary>
public abstract class Component<TProps> : Component
{
    public TProps Props { get; internal set; } = default!;
}

/// <summary>
/// 组件元素的内部访问面：工厂与协调器只认这一面（组件实例 + 参数应用），不关心泛型参数类型。
/// </summary>
internal interface IComponentElementAccess
{
    Component ComponentCore { get; }

    Element ElementCore { get; }

    void ApplyProps();
}

/// <summary>
/// 组件元素：把一个有状态组件作为子树边界放进元素树（对应 Compose 的可组合作用域 / React 的类组件元素）。
/// 组件在协调到该位置时经工厂渲染一次并登记其渲染产物；之后组件内部状态写入只登记该组件脏、
// 只重渲染其子树，不触发整树重组合。父组件重渲染时组件照常经工厂更新路径重新渲染（参数可能已变）。
/// 实例身份即组件身份：必须稳定持有同一组件实例（字段或 UseMemo），每次 Render 传入同一实例；
/// 每帧新建实例会使该子树状态重置。参数变化走带参数的重载，Props 由工厂在渲染前写入。
/// </summary>
public sealed record ComponentElement(Component Component) : Element, IComponentElementAccess
{
    public override ElementKind Kind => ElementKind.Component;

    Component IComponentElementAccess.ComponentCore => Component;

    Element IComponentElementAccess.ElementCore => this;

    void IComponentElementAccess.ApplyProps()
    {
    }
}

/// <summary>带参数的组件元素：渲染前把 <see cref="Props"/> 写入组件实例的 Props。</summary>
public sealed record ComponentElement<TProps>(Component<TProps> Component, TProps Props) : Element, IComponentElementAccess
{
    public override ElementKind Kind => ElementKind.Component;

    Component IComponentElementAccess.ComponentCore => Component;

    Element IComponentElementAccess.ElementCore => this;

    void IComponentElementAccess.ApplyProps() => Component.Props = Props!;
}
