using Avalonia.Controls;
using Avalonia.Media;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 旧渲染路径的顶层 <see cref="Control"/>。它持有一棵 Core 的 Node 树：
/// 尺寸变化时触发 Core 的测量/定位；Render 时生成 DrawList 并全量重放。
/// 新代码请用 <see cref="CompositionRoot"/>：它只挂根 <see cref="CompositionNodeVisual"/>，
/// 不重写 Render，也不逐帧重放整棵树。
/// 它不把布局交给 Avalonia，也不把命中交给 Avalonia。
/// </summary>
public sealed class ReactorRoot : Control
{
    private readonly DrawReplay _replay = new();
    private readonly MeasureContext _measureContext;
    private readonly PlacementContext _placementContext = new();
    private readonly DrawContext _drawContext = new();
    private Node? _root;

    public ReactorRoot(AvaloniaTextShaper? textShaper = null)
    {
        _measureContext = new MeasureContext { TextShaper = textShaper ?? new AvaloniaTextShaper() };
        IsHitTestVisible = false;
    }

    internal Node? Root => _root;

    internal void SetRoot(Node root)
    {
        _root = root;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>节点树发生变化后调用，触发下一帧重新测量和重绘。</summary>
    public void InvalidateReactor()
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override global::Avalonia.Size MeasureOverride(global::Avalonia.Size availableSize)
    {
        if (_root == null)
            return default;

        _root.Measure(
            Constraints.Loose(availableSize.Width, availableSize.Height),
            _measureContext);

        return new global::Avalonia.Size(_root.Size.Width, _root.Size.Height);
    }

    protected override global::Avalonia.Size ArrangeOverride(global::Avalonia.Size finalSize)
    {
        _root?.Place(Point.Zero, _placementContext);
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (_root == null)
            return;

        var list = new DrawList();
        _root.Draw(list, _drawContext);
        _replay.Replay(context, list);
    }
}
