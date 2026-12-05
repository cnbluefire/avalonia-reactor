using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 持有根组件，驱动“状态变化 → 协调 → 提交”的循环。
/// 它不关心具体控件，也不引用 Avalonia。
/// </summary>
public sealed class ReactorHost : IDisposable
{
    private readonly Component _rootComponent;
    private readonly Reconciler _reconciler;
    private readonly RenderContext _context;
    private readonly RenderScheduler _scheduler = new();
    private readonly INodeMutator _mutator;
    private bool _isRendering;
    private bool _renderAgain;

    public ReactorHost(Component rootComponent, ITextShaper textShaper, INodeMutator? mutator = null)
    {
        _rootComponent = rootComponent ?? throw new ArgumentNullException(nameof(rootComponent));
        _mutator = mutator ?? new NodeMutator();
        _reconciler = new Reconciler(new NodeFactory(textShaper));
        _context = new RenderContext(RequestRender);
        _rootComponent.Context = _context;
        _scheduler.RenderRequested += Render;
    }

    public Node? Root { get; private set; }

    /// <summary>最近一次产生了实际变更的提交。没有变更时保持原值。</summary>
    public Commit? LastCommit { get; private set; }

    /// <summary>每轮协调有实际变更时触发一次，宿主/后端据此安排布局和重绘。</summary>
    public event Action<Commit>? Committed;

    public void Mount() => Render();

    public void Render()
    {
        if (_isRendering)
        {
            _renderAgain = true;
            return;
        }

        _isRendering = true;
        try
        {
            Commit? last = null;

            do
            {
                _renderAgain = false;
                _scheduler.Reset();
                _context.BeginRender();
                var element = _rootComponent.Render();

                var commit = new Commit(_mutator);
                Root = _reconciler.Reconcile(Root, element, commit);
                last = commit;
            }
            while (_renderAgain);

            if (last != null)
            {
                LastCommit = last;
                Committed?.Invoke(last);
            }
        }
        finally
        {
            _isRendering = false;
        }
    }

    public void Dispose() => _context.DisposeEffects();

    private void RequestRender()
    {
        if (_isRendering)
        {
            _renderAgain = true;
            return;
        }

        _scheduler.Request();
    }
}
