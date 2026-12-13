using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 一个展开帧的登记记录：按身份路径键控的钩子上下文（槽位跨渲染保留）、
/// 观察作用域、包装节点与脏标记。状态写只标脏本记录，引擎据此只重渲染该子树，
/// 与旧组件记录（ComponentRecord）并行共存于双路径过渡期。
/// </summary>
internal sealed class FrameRecord
{
    internal FrameRecord(NodeIdentity identity, Type elementType, int generation)
    {
        Identity = identity;
        ElementType = elementType;
        CreatedGeneration = generation;
        LastSeenGeneration = generation;
    }

    /// <summary>本帧的逻辑身份路径（帧注册表键）。</summary>
    internal NodeIdentity Identity { get; }

    /// <summary>帧所属的元素精确类型（类型判据：同身份换类型即重置帧）。</summary>
    internal Type ElementType { get; }

    /// <summary>本帧的钩子上下文（槽位表）。</summary>
    internal RenderContext Context { get; set; } = null!;

    /// <summary>本帧的组合观察作用域（渲染期快照读取登记于此）。</summary>
    internal CompositionObservationScope Scope { get; set; } = null!;

    /// <summary>该帧在合成树里的包装节点（子树同步锚点）。</summary>
    internal Node? WrapperNode { get; set; }

    /// <summary>本帧状态已变、待子树重渲染。</summary>
    internal bool Dirty { get; set; }

    /// <summary>最近一次展开用的元素（脏重渲染时复用）。</summary>
    internal Element? LastElement { get; set; }

    internal int CreatedGeneration { get; }

    internal int LastSeenGeneration { get; set; }
}

/// <summary>
/// 函数组件帧注册表：以协调器身份路径（父路径 + Key/下标段）为键。
/// 元素实例每趟新建无妨，帧按位置认人；同身份换元素类型即清旧帧建新帧。
/// </summary>
internal sealed class FrameRegistry
{
    private readonly Dictionary<NodeIdentity, FrameRecord> _byIdentity = new();
    private readonly Dictionary<Node, FrameRecord> _byWrapper = new(ReferenceEqualityComparer.Instance);
    private readonly MonotonicFrameClock? _frameClock;
    private readonly Func<IClipboard?>? _clipboardProvider;
    private readonly Action<FrameRecord> _onDirty;
    private int _generation;

    internal FrameRegistry(MonotonicFrameClock? frameClock, Action<FrameRecord> onDirty, Func<IClipboard?>? clipboardProvider = null)
    {
        _frameClock = frameClock;
        _clipboardProvider = clipboardProvider;
        _onDirty = onDirty ?? throw new ArgumentNullException(nameof(onDirty));
    }

    internal IEnumerable<FrameRecord> Records => _byIdentity.Values;

    internal int CurrentGeneration => _generation;

    /// <summary>每轮组合开始时递增一代（孤儿帧按代清扫用）。</summary>
    internal void BeginGeneration() => _generation++;

    internal FrameRecord GetOrCreate(NodeIdentity identity, Element element)
    {
        if (_byIdentity.TryGetValue(identity, out var existing))
        {
            existing.LastSeenGeneration = _generation;
            if (existing.ElementType == element.GetType())
                return existing;

            // 同身份换类型: 旧帧效应清理并丢弃槽位, 建新帧
            DisposeRecord(existing);
        }

        var record = new FrameRecord(identity, element.GetType(), _generation);
        record.Context = new RenderContext(() => MarkDirty(record));
        record.Scope = new CompositionObservationScope(() => MarkDirty(record));
        record.Context.FrameClock = _frameClock;
        record.Context.ClipboardProvider = _clipboardProvider;
        _byIdentity.Add(identity, record);
        return record;
    }

    void MarkDirty(FrameRecord record)
    {
        record.Dirty = true;
        _onDirty(record);
    }

    /// <summary>把包装节点认领给帧（唯一写入口）：旧帧的反向登记随之撤销。</summary>
    internal void AdoptWrapper(FrameRecord record, Node wrapper)
    {
        if (record.WrapperNode is { } previousWrapper &&
            !ReferenceEquals(previousWrapper, wrapper) &&
            _byWrapper.TryGetValue(previousWrapper, out var previousSelf) &&
            ReferenceEquals(previousSelf, record))
        {
            _byWrapper.Remove(previousWrapper);
        }

        if (_byWrapper.TryGetValue(wrapper, out var previousOwner) &&
            !ReferenceEquals(previousOwner, record))
        {
            previousOwner.WrapperNode = null;
        }

        record.WrapperNode = wrapper;
        _byWrapper[wrapper] = record;
    }

    internal FrameRecord? RecordOfWrapper(Node node) =>
        _byWrapper.TryGetValue(node, out var record) ? record : null;

    internal void DisposeEffects()
    {
        foreach (var record in _byIdentity.Values)
            record.Context.DisposeEffects();
    }

    /// <summary>
    /// 清扫已脱离的帧：包装节点父链既不到引擎根、也无树根标记视为已卸载；
    /// 从未挂上包装节点且非本代新建的孤儿帧一并清除（展开抛异常残留防线）。
    /// </summary>
    internal void SweepDetached(Node? engineRoot)
    {
        List<FrameRecord>? dead = null;
        foreach (var record in _byIdentity.Values)
        {
            var wrapper = record.WrapperNode;
            if (wrapper is null)
            {
                if (record.CreatedGeneration < _generation)
                    (dead ??= []).Add(record);
                continue;
            }

            var connected = false;
            for (Node? cursor = wrapper; cursor is not null; cursor = cursor.Parent)
            {
                if (ReferenceEquals(cursor, engineRoot) || cursor.IsTreeRoot)
                {
                    connected = true;
                    break;
                }
            }

            if (!connected)
                (dead ??= []).Add(record);
        }

        if (dead is null)
            return;

        foreach (var record in dead)
            DisposeRecord(record);
    }

    /// <summary>退役包装节点当前帧所有者（结构元素接管该节点时调用）：
    /// 旧帧即刻注销并清脏，防脏帧快照之后再往已被顶替的节点里渲染（切页后控件消失根因）。</summary>
    internal void RetireWrapperOwner(Node node)
    {
        if (RecordOfWrapper(node) is { } owner)
            DisposeRecord(owner);
    }

    void DisposeRecord(FrameRecord record)
    {
        record.Dirty = false;
        record.Context.DisposeEffects();
        _byIdentity.Remove(record.Identity);
        if (record.WrapperNode is { } wrapper &&
            _byWrapper.TryGetValue(wrapper, out var owner) &&
            ReferenceEquals(owner, record))
        {
            _byWrapper.Remove(wrapper);
        }

        record.WrapperNode = null;
    }
}
