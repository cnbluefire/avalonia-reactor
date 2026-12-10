using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 一份执行阶段的标记：决定状态变化时要使哪个阶段重新执行。
/// 位掩码，方便同一观察者在多个阶段读到同一份状态时合并。
/// </summary>
internal enum StateObservationPhase
{
    Measure = 1,
    Arrange = 2,
    Draw = 4,
    Composition = 8,
}

/// <summary>
/// 状态变化的接收者：节点（按阶段失效）或组合订阅（请求重组合）。
/// </summary>
internal interface IStateObserver
{
    void OnStateInvalidated(int phaseMask);
}

/// <summary>
/// 可被观察的状态。观察者在某次执行中读到它，就登记一笔观察；
/// 下次执行不再读时，观察会被撤销（只撤销那个阶段的位）。
/// </summary>
internal interface IStateObservation
{
    void AddObservation(IStateObserver observer, int phaseMask);

    void RemoveObservation(IStateObserver observer, int phaseMask);
}

/// <summary>
/// 读取跟踪栈。它记录“当前正在执行哪个节点的哪个阶段”，
/// 状态读取被归因给栈顶那一帧。单线程模型（UI 线程），与 Compose 的快照应用路径一致。
/// </summary>
internal static class StateObservationTracker
{
    [ThreadStatic] private static List<Frame>? _frames;

    private sealed class Frame
    {
        public Node? Node { get; init; }

        public CompositionObservationScope? CompositionScope { get; init; }

        public required int Phase { get; init; }

        public HashSet<IStateObservation> Reads { get; } = new();
    }

    /// <summary>把一次 <see cref="SnapshotState{T}"/> 读取记到当前栈顶。</summary>
    public static void Record(IStateObservation state)
    {
        var frames = _frames;
        if (frames is { Count: > 0 })
            frames[^1].Reads.Add(state);
    }

    /// <summary>
    /// 开始跟踪一个节点的执行。同一个节点同一阶段嵌套进入时不重复建帧，
    /// 否则内层帧的读取会被外层帧的提交覆盖掉。
    /// 返回值释放时提交本帧的读取（即使执行抛了异常，已读到的也算数）。
    /// </summary>
    public static IDisposable Begin(Node node, StateObservationPhase phase)
    {
        var frames = _frames ??= new List<Frame>();

        if (frames.Count > 0 &&
            ReferenceEquals(frames[^1].Node, node) &&
            frames[^1].Phase == (int)phase)
        {
            return NoopScope.Instance;
        }

        var frame = new Frame { Node = node, Phase = (int)phase };
        frames.Add(frame);
        return new Scope(frames, frame);
    }

    /// <summary>
    /// 开始跟踪一次组合（Render）。组合中读到的状态登记到组合订阅上：
    /// 任一状态变化都会回调订阅的重组合请求（对应 Compose 的组合作用域订阅）。
    /// 同一作用域嵌套进入时不重复建帧。
    /// </summary>
    public static IDisposable BeginComposition(CompositionObservationScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var frames = _frames ??= new List<Frame>();

        if (frames.Count > 0 &&
            ReferenceEquals(frames[^1].CompositionScope, scope))
        {
            return NoopScope.Instance;
        }

        var frame = new Frame
        {
            CompositionScope = scope,
            Phase = (int)StateObservationPhase.Composition,
        };
        frames.Add(frame);
        return new Scope(frames, frame);
    }

    /// <summary>
    /// 提交一帧的读取集合：本阶段读到的登记，之前登记过但本阶段没读到的撤销该阶段观察。
    /// 其他阶段的位保持不变，所以同一状态可以同时供多个阶段使用。
    /// </summary>
    internal static void CommitObservationDiff(
        Dictionary<IStateObservation, int> table,
        IStateObserver observer,
        HashSet<IStateObservation> reads,
        int phaseMask)
    {
        var additions = new List<(IStateObservation State, int Mask)>();
        var removals = new List<(IStateObservation State, int Mask)>();
        var updates = new List<(IStateObservation State, int Mask)>();
        var drops = new List<IStateObservation>();

        foreach (var (state, mask) in table)
        {
            var newMask = reads.Contains(state)
                ? mask | phaseMask
                : mask & ~phaseMask;

            if (newMask == mask)
                continue;

            if (newMask == 0)
                drops.Add(state);
            else
                updates.Add((state, newMask));

            var added = newMask & ~mask;
            if (added != 0)
                additions.Add((state, added));

            var removed = mask & ~newMask;
            if (removed != 0)
                removals.Add((state, removed));
        }

        foreach (var (state, mask) in updates)
            table[state] = mask;

        foreach (var state in drops)
            table.Remove(state);

        foreach (var state in reads)
        {
            if (table.ContainsKey(state))
                continue;

            table[state] = phaseMask;
            additions.Add((state, phaseMask));
        }

        foreach (var (state, mask) in additions)
            state.AddObservation(observer, mask);

        foreach (var (state, mask) in removals)
            state.RemoveObservation(observer, mask);
    }

    private sealed class Scope(List<Frame> frames, Frame frame) : IDisposable
    {
        public void Dispose()
        {
            // 正常情况下本帧应当是栈顶；用引用查找兜底，避免异常路径下栈错位。
            var index = frames.LastIndexOf(frame);
            if (index < 0)
                return;

            frames.RemoveAt(index);
            if (frame.Node is not null)
                frame.Node.CommitObservations(frame.Reads, frame.Phase);
            else
                frame.CompositionScope?.Commit(frame.Reads);
        }
    }

    private sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();

        public void Dispose()
        {
        }
    }
}

/// <summary>
/// 组合阶段的观察作用域。对应 Compose 的重组作用域订阅：
/// 一次 Render（组合）里读到的状态全部登记到这里，任一状态变化都回调请求一次重组合；
/// 值类动画（见 <see cref="Animatable{T,V}"/>）逐帧写快照时，动画期间因此持续重组，动画停下后不再请求。
/// </summary>
internal sealed class CompositionObservationScope
{
    private readonly Dictionary<IStateObservation, int> _observed = new();
    private readonly IStateObserver _observer;

    public CompositionObservationScope(Action onInvalidated)
    {
        ArgumentNullException.ThrowIfNull(onInvalidated);
        _observer = new CompositionObserver(onInvalidated);
    }

    public IDisposable Begin() => StateObservationTracker.BeginComposition(this);

    internal void Commit(HashSet<IStateObservation> reads) =>
        StateObservationTracker.CommitObservationDiff(
            _observed,
            _observer,
            reads,
            (int)StateObservationPhase.Composition);

    private sealed class CompositionObserver(Action callback) : IStateObserver
    {
        public void OnStateInvalidated(int phaseMask)
        {
            if ((phaseMask & (int)StateObservationPhase.Composition) != 0)
                callback();
        }
    }
}

/// <summary>
/// 可观察状态。对应 Compose 的 snapshot state：
///
/// <list type="bullet">
/// <item>在测量、摆放、绘制或组合（Render）期间读取 <see cref="Value"/>，当前观察者就与这份状态建立观察关系；</item>
/// <item>状态变化时，按建立观察的阶段通知观察者（节点阶段失效不触发重组合，组合阶段请求重组合）；</item>
/// <item>值未变时写入是空操作，不产生多余失效；</item>
/// <item>观察者不再在某个阶段读取它时，该阶段的观察被撤销。</item>
/// </list>
///
/// 观察关系记录在状态里，以弱引用持有观察者：观察者被回收后，观察自动失效并在下次写入时清理。
/// 单线程模型：写入和读取都应在 UI 线程，与框架其余部分一致。
/// </summary>
public sealed class SnapshotState<T> : IStateObservation
{
    private readonly List<(WeakReference<IStateObserver> Observer, int Mask)> _observers = new();
    private T _value;

    public SnapshotState(T initialValue) => _value = initialValue;

    /// <summary>当前值。在跟踪上下文中读取会建立观察关系。</summary>
    public T Value
    {
        get
        {
            StateObservationTracker.Record(this);
            return _value;
        }
        set
        {
            if (EqualityComparer<T>.Default.Equals(_value, value))
                return;

            _value = value;
            NotifyObservers();
        }
    }

    /// <summary>读当前值但不建立观察关系（“只看不用”的场景）。</summary>
    public T Peek() => _value;

    /// <summary>基于当前值产出新值再写入。读取不建立观察（任务场景通常在跟踪上下文外调用）。</summary>
    public void Update(Func<T, T> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        Value = transform(_value);
    }

    void IStateObservation.AddObservation(IStateObserver observer, int phaseMask)
    {
        for (var i = 0; i < _observers.Count; i++)
        {
            if (_observers[i].Observer.TryGetTarget(out var target) && ReferenceEquals(target, observer))
            {
                _observers[i] = (_observers[i].Observer, _observers[i].Mask | phaseMask);
                return;
            }
        }

        _observers.Add((new WeakReference<IStateObserver>(observer), phaseMask));
    }

    void IStateObservation.RemoveObservation(IStateObserver observer, int phaseMask)
    {
        for (var i = _observers.Count - 1; i >= 0; i--)
        {
            if (!_observers[i].Observer.TryGetTarget(out var target))
            {
                _observers.RemoveAt(i);
                continue;
            }

            if (!ReferenceEquals(target, observer))
                continue;

            var mask = _observers[i].Mask & ~phaseMask;
            if (mask == 0)
                _observers.RemoveAt(i);
            else
                _observers[i] = (_observers[i].Observer, mask);
        }
    }

    private void NotifyObservers()
    {
        if (_observers.Count == 0)
            return;

        // 先收集存活观察者的掩码，再统一通知：节点失效会向上冒泡，顺序无关，但收集可避免迭代中被改动。
        var alive = new List<(IStateObserver Observer, int Mask)>(_observers.Count);
        for (var i = _observers.Count - 1; i >= 0; i--)
        {
            if (_observers[i].Observer.TryGetTarget(out var observer))
                alive.Add((observer, _observers[i].Mask));
            else
                _observers.RemoveAt(i);
        }

        foreach (var (observer, mask) in alive)
            observer.OnStateInvalidated(mask);
    }
}
