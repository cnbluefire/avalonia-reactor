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
    private bool _isRendering;
    private bool _renderAgain;

    public ReactorHost(Component rootComponent, ITextShaper textShaper, INodeMutator? mutator = null)
    {
        _rootComponent = rootComponent ?? throw new ArgumentNullException(nameof(rootComponent));
        _reconciler = new Reconciler(new NodeFactory(textShaper), mutator);
        _context = new RenderContext(RequestRender);
        _rootComponent.Context = _context;
        _scheduler.RenderRequested += Render;
    }

    public Node? Root { get; private set; }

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
            do
            {
                _renderAgain = false;
                _scheduler.Reset();
                _context.BeginRender();
                var element = _rootComponent.Render();
                Root = _reconciler.Reconcile(Root, element);
            }
            while (_renderAgain);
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
