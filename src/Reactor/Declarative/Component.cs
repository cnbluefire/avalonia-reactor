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

    /// <summary>槽位种类标签（首次占用时写入，如 UseState&lt;Int32&gt;）：调用次序错位时抛明确异常。</summary>
    internal string Kind = "";

    public object?[] Dependencies = Array.Empty<object?>();

    public Action? Cleanup;
}

/// <summary>
/// 每个组件实例一份的钩子上下文。它保证同一位置的钩子跨渲染拿到同一个槽位�?///
/// 状态写入只通知 <see cref="Recomposer"/>“需要重组合”，
/// 具体在本批的哪一次组合里生效由它决定（见 <see cref="Recomposer"/>）�?/// </summary>
/// <summary>预绑定交互状态对：同一帧槽内跨渲染稳定，Source 与 Focusable 互绑。</summary>
public readonly record struct InteractionState(InteractionSource Source, Focusable Focusable);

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

    internal Func<IClipboard?>? ClipboardProvider { get; set; }

    /// <summary>把文本写入宿主剪贴板（无提供者时返回 false）。</summary>
    public bool TrySetClipboardText(string text)
    {
        var clipboard = ClipboardProvider?.Invoke();
        if (clipboard is null)
            return false;

        _ = clipboard.SetTextAsync(text);
        return true;
    }

    internal void BeginRender() => _cursor = 0;

    [ReactorHook]
    public (T Value, Action<T> Set) UseState<T>(T initialValue)
    {
        var slot = NextSlot($"UseState<{typeof(T).Name}>");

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
    [ReactorHook]
    public SnapshotState<T> UseSnapshotState<T>(T initialValue)
    {
        var slot = NextSlot($"UseSnapshotState<{typeof(T).Name}>");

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
    [ReactorHook]
    public Animatable<T, V> UseAnimatable<T, V>(T initialValue, TwoWayConverter<T, V> converter)
        where V : AnimationVector
    {
        var slot = NextSlot($"UseAnimatable<{typeof(T).Name},{typeof(V).Name}>");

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
    [ReactorHook]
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
    /// 状态转换钩子（对应 Compose 的 <c>updateTransition</c>）：
    /// 每次渲染把当前状态同步给转换对象并归零作用域内部游标，随后 <see cref="StateTransitionScope{S}.Animate{T,V}"/>
    /// 等注册按序消费槽位（同槽位返回同一动画对象并更新规格/选择器）；
    /// 状态与已结算值不同时自动重定向其绑定的动画。
    /// </summary>
    [ReactorHook]
    public StateTransitionScope<S> UseTransition<S>(S state)
    {
        var slot = NextSlot($"UseTransition<{typeof(S).Name}>");

        if (!slot.HasValue)
        {
            var clock = FrameClock ?? throw new InvalidOperationException(
                "UseTransition 需要帧时钟：请在创建 ComponentEngine 时注入 frameClock" +
                "（生产经渲染层 ReactorHost 自动接好，测试注入手动时钟）。");

            var transition = new StateTransition<S>(state, clock);
            var scope = new StateTransitionScope<S>(transition);
            slot.Value = scope;
            slot.HasValue = true;
            slot.Cleanup = transition.Dispose;
        }

        var result = (StateTransitionScope<S>)slot.Value!;
        result.ResetCursor();
        if (!EqualityComparer<S>.Default.Equals(result.State, state))
            result.SetTargetState(state);

        return result;
    }

    /// <summary>取当前帧槽位的预绑定交互状态对（Source/Focusable 互绑、跨渲染同实例）。</summary>
    [ReactorHook]
    public InteractionState UseInteraction() =>
        UseMemo(() =>
        {
            var source = new InteractionSource();
            return new InteractionState(source, new Focusable { InteractionSource = source });
        });

    [ReactorHook]
    public T UseMemo<T>(Func<T> factory, params object?[] dependencies)
    {
        var slot = NextSlot($"UseMemo<{typeof(T).Name}>");

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Value = factory();
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }

        return (T)slot.Value!;
    }

    [ReactorHook]
    public void UseEffect(Action effect, params object?[] dependencies)
    {
        var slot = NextSlot("UseEffect");

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Cleanup?.Invoke();
            effect();
            slot.Cleanup = null;
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }
    }

    [ReactorHook]
    public void UseEffect(Func<Action?> effect, params object?[] dependencies)
    {
        var slot = NextSlot("UseEffect");

        if (!slot.HasValue || !DependenciesEqual(slot.Dependencies, dependencies))
        {
            slot.Cleanup?.Invoke();
            slot.Cleanup = effect();
            slot.HasValue = true;
            slot.Dependencies = dependencies.ToArray();
        }
    }

    [ReactorHook]
    public Ref<T> UseRef<T>(T initialValue)
    {
        var slot = NextSlot($"UseRef<{typeof(T).Name}>");

        if (!slot.HasValue)
        {
            slot.Value = new Ref<T>(initialValue);
            slot.HasValue = true;
        }

        return (Ref<T>)slot.Value!;
    }

    /// <summary>
    /// 合成引用钩子：返回跨渲染稳定的 <see cref="CompositionRef"/>，经 .CompositionRef(ref) 挂到目标元素上后，
    /// 渲染层把元素节点的 `CompositionVisual` 连同绑定变化（挂载/尺寸变化/解绑，见 <see cref="CompositionRefChange"/>）
    /// 一并交给变化回调；回调里可用原始 CompositionVisual 启动合成动画（如转圈），全程不经过快照状态、不通知 UI 更新。
    /// 注意挂载可能早于量测：尺寸相关的配置请在 Resized 时做（或声明 <see cref="CompositionRef.PivotFraction"/> 交给同步兑现）。
    /// 每次渲染传入最新回调即可（令牌同一实例，回调随后更新）。
    /// </summary>
    [ReactorHook]
    public CompositionRef UseCompositionRef(
        Action<CompositionRefChange>? onChange = null)
    {
        var slot = NextSlot("UseCompositionRef");

        if (!slot.HasValue)
        {
            slot.Value = new CompositionRef(onChange);
            slot.HasValue = true;
        }
        else
        {
            var existing = (CompositionRef)slot.Value!;
            existing.ChangeCallback = onChange;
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

    private HookSlot NextSlot(string kind)
    {
        if (_cursor == _slots.Count)
        {
            var created = new HookSlot { Kind = kind };
            _slots.Add(created);
            _cursor++;
            return created;
        }

        var existing = _slots[_cursor];
        if (!string.Equals(existing.Kind, kind, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"钩子调用次序错位：槽位 #{_cursor} 首建时是 {existing.Kind}，本渲染调用的是 {kind}。" +
                "钩子必须每次渲染以相同无条件顶层顺序调用（条件分支内调用请改走状态值驱动的单次调用）。");
        }

        _cursor++;
        return existing;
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

