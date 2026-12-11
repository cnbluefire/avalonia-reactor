using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// <see cref="StateTransition{S}"/> 内部管理的单个动画。非泛型成员只暴露“是否在跑、
/// 重定向到新状态、停止”，这样 <see cref="StateTransition{S}"/> 不用为每个值类型各写一份集合。
/// </summary>
internal interface IStateTransitionAnimationState<S>
{
    bool IsRunning { get; }

    void Retarget(S targetState);

    void Stop();
}

/// <summary>
/// 由目标状态驱动的动画集合。对应 Compose 的 <c>Transition&lt;S&gt;</c>。
///
/// 用法：先用初始状态创建，再为每个要动画的属性调用 <see cref="Animate{T,V}"/> /
/// <see cref="AnimateFloat"/> 建立一条 <see cref="StateTransitionAnimationState{T,V}"/>；
/// 之后每次状态变化调用 <see cref="SetTargetState"/>（对应 Compose 的
/// <c>updateTransition(targetState)</c>）。每条动画会从当前值重新指向新状态对应的目标值，
/// 不会先跳回起点。
///
/// 注意：Core 层直接使用时由 <see cref="SetTargetState"/> 显式驱动；声明层经
/// `UseTransition` 钩子在每次渲染时自动同步状态，无需手动调用。动画本身由
/// <see cref="MonotonicFrameClock"/> 逐帧推进，值背靠快照、读即可见更新。
/// </summary>
public sealed class StateTransition<S> : IDisposable
{
    private readonly MonotonicFrameClock _clock;
    private readonly List<IStateTransitionAnimationState<S>> _animations = new();
    private readonly Dictionary<int, ISlotBinding> _slotBindings = new();

    public StateTransition(S initialState, MonotonicFrameClock clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        State = initialState;
        TargetState = initialState;
    }

    /// <summary>当前已结算的状态；动画进行中仍是旧状态。</summary>
    public S State { get; private set; }

    /// <summary>正在趋近的状态。对应 Compose 的 <c>targetState</c>。</summary>
    public S TargetState { get; private set; }

    /// <summary>是否还有动画没跑完。</summary>
    public bool IsRunning
    {
        get
        {
            foreach (var animation in _animations)
            {
                if (animation.IsRunning)
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// 切换目标状态。对应 Compose 中状态变化后重新调用 <c>updateStateTransition</c>。
    /// 目标值没变的属性不会重启动画；目标值变了的属性从当前值继续动画。
    /// </summary>
    public void SetTargetState(S targetState)
    {
        if (EqualityComparer<S>.Default.Equals(TargetState, targetState))
            return;

        TargetState = targetState;

        if (_animations.Count == 0)
        {
            State = targetState;
            return;
        }

        foreach (var animation in _animations)
            animation.Retarget(targetState);

        // 所有属性的目标值都没变时不会启动新动画，状态应当立即结算。
        if (!IsRunning)
            State = targetState;
    }

    /// <summary>
    /// 为某个属性建立动画。初始值取“初始状态对应的目标值”，
    /// 和 Compose 的 <c>animateValueAsState</c> 一致。
    /// </summary>
    public StateTransitionAnimationState<T, V> Animate<T, V>(
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter,
        Func<S, T> targetValueByState)
        where V : AnimationVector
    {
        if (targetValueByState is null)
            throw new ArgumentNullException(nameof(targetValueByState));

        var animation = new StateTransitionAnimationState<T, V>(
            NotifyAnimationFinished,
            _clock,
            animationSpec,
            converter,
            targetValueByState(State));

        _animations.Add(new Binding<T, V>(animation, targetValueByState));
        return animation;
    }

    /// <summary>一维浮点属性的便捷入口。</summary>
    public StateTransitionAnimationState<float, AnimationVector1D> AnimateFloat(
        AnimationSpec<float> animationSpec,
        Func<S, float> targetValueByState) =>
        Animate(animationSpec, TwoWayConverters.Float, targetValueByState);

    /// <summary>停止所有动画并释放集合；已结算的值保留。</summary>
    public void Dispose()
    {
        foreach (var animation in _animations)
            animation.Stop();

        _animations.Clear();
        _slotBindings.Clear();
    }

    /// <summary>
    /// 槽位注册（供 <see cref="StateTransitionScope{S}"/> 每帧幂等调用）：同槽位已有绑定时返回同一动画对象并更新其规格/选择器；
    /// 泛型类型与既有绑定不符时抛错。注册即刷新代次，配合 <see cref="PruneSlotBindings"/> 清理离开组合的槽位。
    /// </summary>
    internal StateTransitionAnimationState<T, V> GetOrCreateSlotBinding<T, V>(
        int slot, long generation,
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter,
        Func<S, T> targetValueByState)
        where V : AnimationVector
    {
        ArgumentNullException.ThrowIfNull(targetValueByState);
        if (_slotBindings.TryGetValue(slot, out var existing))
        {
            if (existing is Binding<T, V> binding)
            {
                binding.LastGeneration = generation;
                binding.Update(animationSpec, targetValueByState, TargetState);
                return binding.Animation;
            }

            throw new InvalidOperationException(
                $"槽位 {slot} 已被其他类型的动画占用，同一槽位不可复用为不同值类型。");
        }

        var animation = new StateTransitionAnimationState<T, V>(
            NotifyAnimationFinished,
            _clock,
            animationSpec,
            converter,
            targetValueByState(State));
        var created = new Binding<T, V>(animation, targetValueByState) { LastGeneration = generation };
        _slotBindings[slot] = created;
        _animations.Add(created);
        return animation;
    }

    /// <summary>清理未在本代及上一代被消费的槽位绑定（离开组合一帧宽限后摘除并停播）。</summary>
    internal void PruneSlotBindings(long generation)
    {
        if (_slotBindings.Count == 0)
            return;

        List<int>? stale = null;
        foreach (var pair in _slotBindings)
        {
            if (pair.Value.LastGeneration < generation - 1)
                (stale ??= []).Add(pair.Key);
        }

        if (stale is null)
            return;

        foreach (var slot in stale)
        {
            var binding = _slotBindings[slot];
            _slotBindings.Remove(slot);
            _animations.Remove((IStateTransitionAnimationState<S>)binding);
            binding.Stop();
        }
    }

    /// <summary>某条动画完成时由它回调；全部停下后才把 <see cref="State"/> 推到目标状态。</summary>
    internal void NotifyAnimationFinished()
    {
        if (!IsRunning)
            State = TargetState;
    }

    /// <summary>
    /// 把不携带状态类型 <typeparamref name="S"/> 的公开动画对象，适配成
    /// <see cref="StateTransition{S}"/> 能统一重定向的内部条目。
    /// </summary>
    private sealed class Binding<T, V> : IStateTransitionAnimationState<S>, ISlotBinding where V : AnimationVector
    {
        private readonly StateTransitionAnimationState<T, V> _animation;
        private Func<S, T> _targetValueByState;

        public Binding(StateTransitionAnimationState<T, V> animation, Func<S, T> targetValueByState)
        {
            _animation = animation;
            _targetValueByState = targetValueByState;
        }

        internal StateTransitionAnimationState<T, V> Animation => _animation;

        public long LastGeneration { get; set; }

        public bool IsRunning => _animation.IsRunning;

        public void Retarget(S targetState) =>
            _animation.RetargetToValue(_targetValueByState(targetState));

        public void Stop() => _animation.Stop();

        /// <summary>槽位复用时的更新：换规格与选择器，并按当前目标状态立即重定向（目标未变不起播）。</summary>
        internal void Update(AnimationSpec<T> spec, Func<S, T> selector, S currentTargetState)
        {
            _targetValueByState = selector;
            _animation.UpdateSpec(spec);
            Retarget(currentTargetState);
        }
    }

    /// <summary>槽位绑定内部条目（代次清理用）。</summary>
    private interface ISlotBinding
    {
        long LastGeneration { get; set; }

        void Stop();
    }
}

/// <summary>
/// <see cref="StateTransition{S}"/> 里的一条属性动画。对应 Compose 的
/// <c>StateTransitionAnimationState&lt;T, V&gt;</c>。
///
/// 它持有一个独立的 <see cref="Animatable{T,V}"/>；重定向时取消旧动画并接受新目标，
/// 旧动画的完成回调通过代号（generation）识别并丢弃，避免把新动画误判为结束。
/// </summary>
public sealed class StateTransitionAnimationState<T, V> :
    IAnimationState<T, V>
    where V : AnimationVector
{
    private readonly Action _onFinished;
    private AnimationSpec<T> _animationSpec;
    private readonly Animatable<T, V> _animatable;

    private int _generation;
    private bool _isRunning;

    internal StateTransitionAnimationState(
        Action onFinished,
        MonotonicFrameClock clock,
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter,
        T initialValue)
    {
        _onFinished = onFinished;
        _animationSpec = animationSpec ?? throw new ArgumentNullException(nameof(animationSpec));
        _animatable = new Animatable<T, V>(initialValue, converter, clock);
    }

    public T Value => _animatable.Value;

    public T Velocity => _animatable.Velocity;

    public T TargetValue => _animatable.TargetValue;

    public bool IsRunning => _isRunning;

    /// <summary>槽位复用时更新规格：只影响下一次启动的运行，当前运行不打断（目标未变不起播时）。</summary>
    internal void UpdateSpec(AnimationSpec<T> spec) =>
        _animationSpec = spec ?? throw new ArgumentNullException(nameof(spec));

    internal void RetargetToValue(T target)
    {
        if (EqualityComparer<T>.Default.Equals(target, _animatable.TargetValue))
            return;

        Start(target);
    }

    internal void Stop()
    {
        _generation++;
        _isRunning = false;
        _animatable.Stop();
    }

    private void Start(T target)
    {
        var generation = ++_generation;
        _isRunning = true;
        _ = RunAsync(target, generation);
    }

    private async Task RunAsync(T target, int generation)
    {
        try
        {
            await _animatable
                .AnimateTo(target, _animationSpec)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 重定向或 Stop 会取消旧动画，这是正常路径。
        }
        finally
        {
            if (generation == _generation)
            {
                _isRunning = false;
                _onFinished();
            }
        }
    }
}

/// <summary>
/// <see cref="StateTransition{S}"/> 的组合内作用域（对应 Compose 的 <c>Transition</c> 作用域）：
/// 每次组合调用 <see cref="RenderContext.UseTransition{S}"/> 时内部游标归零，随后各动画注册按序消费槽位，
/// 同槽位返回同一动画对象并更新规格/选择器（幂等）；离开组合两帧后绑定摘除停播。
/// 状态对象侧可直接用 <see cref="StateTransition{S}.Animate{T,V}"/> 注册一次（无槽位语义）。
/// </summary>
public sealed class StateTransitionScope<S>
{
    private int _cursor;
    private long _generation;

    internal StateTransitionScope(StateTransition<S> transition) =>
        Transition = transition ?? throw new ArgumentNullException(nameof(transition));

    /// <summary>底层转换对象（手动注册/直接控制入口）。</summary>
    public StateTransition<S> Transition { get; }

    /// <summary>已结算状态（全部动画停稳后才翻转）。</summary>
    public S State => Transition.State;

    /// <summary>正在趋近的状态。</summary>
    public S TargetState => Transition.TargetState;

    /// <summary>是否还有动画在跑。</summary>
    public bool IsRunning => Transition.IsRunning;

    /// <summary>切目标状态（事件侧手动驱动时用；组合内由钩子同步）。</summary>
    public void SetTargetState(S targetState) => Transition.SetTargetState(targetState);

    /// <summary>本帧组合开始：游标归零并清理过时槽位。由钩子在每次调用时执行。</summary>
    internal void ResetCursor()
    {
        _generation++;
        Transition.PruneSlotBindings(_generation);
        _cursor = 0;
    }

    /// <summary>按槽位注册/复用一条属性动画（组合内每帧重复调用幂等，规格/选择器更新生效）。</summary>
    public StateTransitionAnimationState<T, V> Animate<T, V>(
        AnimationSpec<T> animationSpec,
        TwoWayConverter<T, V> converter,
        Func<S, T> targetValueByState)
        where V : AnimationVector =>
        Transition.GetOrCreateSlotBinding(_cursor++, _generation, animationSpec, converter, targetValueByState);

    /// <summary>一维浮点属性的便捷入口（槽位注册）。</summary>
    public StateTransitionAnimationState<float, AnimationVector1D> AnimateFloat(
        AnimationSpec<float> animationSpec,
        Func<S, float> targetValueByState) =>
        Animate(animationSpec, TwoWayConverters.Float, targetValueByState);
}
