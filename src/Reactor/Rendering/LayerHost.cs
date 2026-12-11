using Avalonia.Controls;
using Avalonia.Media;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 旧渲染路径：一个 <see cref="Control"/> 负责在 Render 里重放一份 DrawList，
/// 并把 VisualProperties 的整体透明度/变换/缓存策略交给 <see cref="CompositionPresenter"/>。
/// 新代码请用 <see cref="CompositionRoot"/> + <see cref="CompositionNodeTree"/>；
/// 每个 Node 的 <see cref="CompositionNodeVisual"/> 已经承担了“层”的职责，
/// 不再有 LayerPlan 来创建/复用 LayerHost。
/// 命中测试不在这里做：IsHitTestVisible 恒为 false。
/// </summary>
public sealed class LayerHost : Control
{
    private readonly DrawReplay _replay = new();
    private DrawList? _currentList;
    private VisualProperties? _layer;

    public LayerHost()
    {
        IsHitTestVisible = false;
    }

    public DrawList? CurrentList => _currentList;

    public VisualProperties? Layer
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
