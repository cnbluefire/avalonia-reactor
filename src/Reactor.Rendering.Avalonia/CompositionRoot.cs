using Avalonia;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// Composition 后端的顶层宿主。
///
/// 它本身只是一个薄 <see cref="Control"/>：
/// <list type="bullet">
/// <item>测量/摆放仍由 Core 的 Node 树完成；</item>
/// <item>真正的渲染对象是 <see cref="CompositionNodeTree"/> 里的每个 CompositionCustomVisual；</item>
/// <item>它只把根视觉挂到 <see cref="ElementComposition"/> 上，不重写 Render，也不重放 DrawList。</item>
/// </list>
///
/// 因此它不是“Control 级 ReactorVisual”；Node 级视觉对象在 Control 和协调器之下。
/// </summary>
public sealed class CompositionRoot : Control
{
    private readonly MeasureContext _measureContext;
    private readonly PlacementContext _placementContext = new();
    private readonly DrawContext _drawContext = new();

    private Node? _root;
    private CompositionNodeTree? _tree;

    public CompositionRoot(ITextShaper textShaper)
    {
        _measureContext = new MeasureContext { TextShaper = textShaper };
        IsHitTestVisible = false;
    }

    public Node? Root => _root;

    public CompositionNodeTree? Tree => _tree;

    public void SetRoot(Node root)
    {
        _root = root;

        if (_tree is not null)
        {
            _tree.SetRoot(root);
            AttachRootVisual();
            _tree.Update();
        }

        InvalidateMeasure();
    }

    /// <summary>Node 树发生变化后调用；布局会在下一帧重新测量，合成树可立即同步。</summary>
    public void InvalidateReactor()
    {
        InvalidateMeasure();
        _tree?.Update();
    }

    protected override global::Avalonia.Size MeasureOverride(global::Avalonia.Size availableSize)
    {
        if (_root is null)
            return default;

        _root.Measure(
            Constraints.Loose(availableSize.Width, availableSize.Height),
            _measureContext);

        return new global::Avalonia.Size(_root.Size.Width, _root.Size.Height);
    }

    protected override global::Avalonia.Size ArrangeOverride(global::Avalonia.Size finalSize)
    {
        _root?.Place(Reactor.Core.Point.Zero, _placementContext);
        _tree?.Update();
        return finalSize;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        var elementVisual = ElementComposition.GetElementVisual(this);
        if (elementVisual is null)
            return;

        _tree = new CompositionNodeTree(elementVisual.Compositor, _drawContext);
        _tree.SetRoot(_root);
        AttachRootVisual();
        _tree.Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ElementComposition.SetElementChildVisual(this, null);
        _tree = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachRootVisual()
    {
        var rootVisual = _tree?.RootVisual;
        if (rootVisual is not null)
            ElementComposition.SetElementChildVisual(this, rootVisual.Visual);
    }
}
