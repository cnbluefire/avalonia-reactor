using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 一份执行阶段的标记：决定状态变化时要使哪个阶段重新执行。
/// 位掩码，方便同一节点在多个阶段读到同一份状态时合并。
/// </summary>
internal enum StateObservationPhase
{
    Measure = 1,
    Arrange = 2,
    Draw = 4,
}

/// <summary>
/// 可被节点观察的状态。节点在某次执行中读到它，就登记一笔观察；
/// 下次执行不再读时，观察会被撤销（只撤销那个阶段的位）。
/// </summary>
internal interface IStateObservation
{
    void AddObservation(Node node, int phaseMask);

    void RemoveObservation(Node node, int phaseMask);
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
        public required Node Node { get; init; }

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

    private sealed class Scope(List<Frame> frames, Frame frame) : IDisposable
    {
        public void Dispose()
        {
            // 正常情况下本帧应当是栈顶；用引用查找兜底，避免异常路径下栈错位。
            var index = frames.LastIndexOf(frame);
            if (index < 0)
                return;

            frames.RemoveAt(index);
            frame.Node.CommitObservations(frame.Reads, frame.Phase);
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
/// 可观察状态。对应 Compose 的 snapshot state：
///
/// <list type="bullet">
/// <item>在测量、摆放或绘制期间读取 <see cref="Value"/>，当前节点就与这份状态建立观察关系；</item>
/// <item>状态变化时，按建立观察的阶段调用节点的失效标记（measure/draw 读取不触发重组合）；</item>
/// <item>值未变时写入是空操作，不产生多余失效；</item>
/// <item>节点不再在某个阶段读取它时，该阶段的观察被撤销。</item>
/// </list>
///
/// 观察关系记录在状态里，以弱引用持有节点：节点被回收后，观察自动失效并在下次写入时清理。
/// 单线程模型：写入和读取都应在 UI 线程，与框架其余部分一致。
/// </summary>
public sealed class SnapshotState<T> : IStateObservation
{
    private readonly List<(WeakReference<Node> Node, int Mask)> _observers = new();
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

    void IStateObservation.AddObservation(Node node, int phaseMask)
    {
        for (var i = 0; i < _observers.Count; i++)
        {
            if (_observers[i].Node.TryGetTarget(out var target) && ReferenceEquals(target, node))
            {
                _observers[i] = (_observers[i].Node, _observers[i].Mask | phaseMask);
                return;
            }
        }

        _observers.Add((new WeakReference<Node>(node), phaseMask));
    }

    void IStateObservation.RemoveObservation(Node node, int phaseMask)
    {
        for (var i = _observers.Count - 1; i >= 0; i--)
        {
            if (!_observers[i].Node.TryGetTarget(out var target))
            {
                _observers.RemoveAt(i);
                continue;
            }

            if (!ReferenceEquals(target, node))
                continue;

            var mask = _observers[i].Mask & ~phaseMask;
            if (mask == 0)
                _observers.RemoveAt(i);
            else
                _observers[i] = (_observers[i].Node, mask);
        }
    }

    private void NotifyObservers()
    {
        if (_observers.Count == 0)
            return;

        // 先收集存活节点的掩码，再统一失效：失效会向上冒泡，顺序无关，但收集可避免迭代中被改动。
        var alive = new List<(Node Node, int Mask)>(_observers.Count);
        for (var i = _observers.Count - 1; i >= 0; i--)
        {
            if (_observers[i].Node.TryGetTarget(out var node))
                alive.Add((node, _observers[i].Mask));
            else
                _observers.RemoveAt(i);
        }

        foreach (var (node, mask) in alive)
        {
            if ((mask & (int)StateObservationPhase.Measure) != 0)
                node.InvalidateMeasure();

            if ((mask & (int)StateObservationPhase.Arrange) != 0)
                node.InvalidateArrange();

            if ((mask & (int)StateObservationPhase.Draw) != 0)
                node.InvalidateDraw();
        }
    }
}
