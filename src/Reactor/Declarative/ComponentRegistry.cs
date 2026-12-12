using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 一个子组件实例的登记记录：独立的钩子上下文（槽位不与其它组件共享）、
/// 最近一次渲染产物、其包装节点与脏标记。状态写只标脏本记录，引擎据此只重渲染该子树。
/// </summary>
internal sealed class ComponentRecord
{
    internal ComponentRecord(Component component)
    {
        Component = component;
        Context = new RenderContext(() => MarkDirtyRequested?.Invoke(this));
        Scope = new CompositionObservationScope(() => MarkDirtyRequested?.Invoke(this));
    }

    public Component Component { get; }

    public RenderContext Context { get; }

    public CompositionObservationScope Scope { get; }

    /// <summary>最近一次经工厂渲染时收到的组件元素访问面（参数应用用；子树重渲染时复用）。</summary>
    internal IComponentElementAccess? LastAccess { get; set; }

    /// <summary>最近一次渲染产物（协调器按此协调包装节点的子层）。</summary>
    internal Element? LastRendered { get; set; }

    /// <summary>该组件在合成树里的包装节点（子树协调的锚点）。</summary>
    internal Node? WrapperNode { get; set; }

    /// <summary>本组件状态已变、待子树重渲染（由上下文回调置位，渲染时清除）。</summary>
    internal bool Dirty { get; set; }

    /// <summary>登记表注入的脏通知（引擎接线到重组调度）。</summary>
    internal Action<ComponentRecord>? MarkDirtyRequested { get; set; }
}

/// <summary>
/// 子组件注册表：工厂在渲染组件元素时登记/取出记录，引擎按脏记录做子树重渲染。
/// 以组件实例为键（引用相等）：同一实例在树里只能出现一次（组件树是单亲的）。
/// </summary>
internal sealed class ComponentRegistry
{
    private readonly Dictionary<Component, ComponentRecord> _records = new(ReferenceEqualityComparer.Instance);

    /// <summary>包装节点 → 记录的反向索引（单亲不变量的强制面）：包装节点同时只属于一条记录；
    /// 协调器的位置兜底复用据此拒绝把组件包装节点复用给其它组件元素。</summary>
    private readonly Dictionary<Node, ComponentRecord> _byWrapper = new(ReferenceEqualityComparer.Instance);
    private readonly MonotonicFrameClock? _frameClock;
    private readonly Action<ComponentRecord> _onDirty;
    private readonly ControlRegistry? _controls;

    internal ComponentRegistry(MonotonicFrameClock? frameClock, Action<ComponentRecord> onDirty, ControlRegistry? controls = null)
    {
        _frameClock = frameClock;
        _onDirty = onDirty ?? throw new ArgumentNullException(nameof(onDirty));
        _controls = controls;
    }

    internal IEnumerable<ComponentRecord> Records => _records.Values;

    internal ComponentRecord GetOrCreate(Component component)
    {
        if (_records.TryGetValue(component, out var existing))
            return existing;

        var record = new ComponentRecord(component)
        {
            MarkDirtyRequested = _onDirty,
        };
        record.Context.FrameClock = _frameClock;
        if (_controls is not null)
            record.Context.Registry = _controls;

        component.Context = record.Context;
        _records.Add(component, record);
        return record;
    }

    /// <summary>在组件自身上下文里渲染一次：先写入参数，再走钩子槽位渲染，产物留存供协调。</summary>
    internal Element RenderComponent(ComponentRecord record, IComponentElementAccess access)
    {
        access.ApplyProps();
        record.Context.BeginRender();
        using var scope = record.Scope.Begin();
        var rendered = record.Component.Render();
        record.LastRendered = rendered;
        record.LastAccess = access;
        record.Dirty = false;
        return rendered;
    }

    /// <summary>协调器读取组件上次渲染产物（工厂已在创建/更新时渲染过）。</summary>
    internal Element RenderedOf(Component component)
    {
        var record = GetOrCreate(component);
        if (record.LastRendered is not null)
            return record.LastRendered;

        if (record.LastAccess is null)
            throw new InvalidOperationException("组件元素未经工厂渲染即被协调。");

        return RenderComponent(record, record.LastAccess);
    }

    internal void DisposeEffects()
    {
        foreach (var record in _records.Values)
            record.Context.DisposeEffects();
    }

    /// <summary>
    /// 把包装节点认领给记录（包装节点所有权的唯一写入口）：节点原属其它记录时先清其指针
    ///（旧主的下一次渲染走新建包装，绝不凭旧指针协调进已被接管的节点）；记录的旧包装
    /// 被取代时撤其反向登记。由此「同一组件实例在树中只出现一次、包装节点只属于一条记录」
    /// 不再依赖调用方自觉。
    /// </summary>
    internal void AdoptWrapper(ComponentRecord record, Node wrapper)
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

    /// <summary>查包装节点当前归属的记录（无归属返回 null）。</summary>
    internal ComponentRecord? RecordOfWrapper(Node node) =>
        _byWrapper.TryGetValue(node, out var record) ? record : null;

    /// <summary>
    /// 清扫已脱离树的记录：包装节点向上的父链既不到引擎根、也无树根标记的记录视为已卸载
    ///（协调器摘除后父链断裂），跑其效应清理并出表，防钩子/动画/子树永久泄漏。
    /// 弹窗内容树以内容根为树根（IsTreeRoot）同样视为存活。
    /// </summary>
    internal void SweepDetached(Node? engineRoot)
    {
        if (_records.Count == 0)
            return;

        List<Component>? dead = null;
        foreach (var (component, record) in _records)
        {
            var wrapper = record.WrapperNode;
            if (wrapper is null)
                continue;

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
                (dead ??= new List<Component>()).Add(component);
        }

        if (dead is null)
            return;

        foreach (var component in dead)
        {
            var record = _records[component];
            record.Context.DisposeEffects();
            if (record.WrapperNode is { } wrapper &&
                _byWrapper.TryGetValue(wrapper, out var owner) &&
                ReferenceEquals(owner, record))
            {
                _byWrapper.Remove(wrapper);
            }

            _records.Remove(component);
        }
    }
}
