using Avalonia.Controls;
using Avalonia.Media;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 每个层一个的 Avalonia Control。它只负责在 Render 里重放本层的 DrawList，
/// 并把 GraphicsLayer 的整体透明度/变换/缓存策略交给 CompositionPresenter。
/// 命中测试不在这里做：IsHitTestVisible 恒为 false。
/// </summary>
public sealed class LayerHost : Control
{
    private readonly DrawReplay _replay = new();
    private DrawList? _currentList;
    private GraphicsLayer? _layer;

    public LayerHost()
    {
        IsHitTestVisible = false;
    }

    public DrawList? CurrentList => _currentList;

    public GraphicsLayer? Layer
    {
        get => _layer;
        set
        {
            _layer = value;

            if (_layer != null)
                CompositionPresenter.Present(this, _layer);
        }
    }

    public void SetDrawList(DrawList list)
    {
        _currentList = list;
        InvalidateVisual();
    }

    public void Clear()
    {
        _currentList = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (_currentList != null)
            _replay.Replay(context, _currentList);
    }
}
