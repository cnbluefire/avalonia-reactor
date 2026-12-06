using System;
using System.Collections.Generic;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using AvaloniaVector = Avalonia.Vector;
using AvaloniaVector3D = Avalonia.Vector3D;
using CorePoint = Reactor.Core.Point;
using CoreSize = Reactor.Core.Size;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 一个 <see cref="Node"/> 在合成树里的对应物。
///
/// 它持有一个主 <see cref="CompositionCustomVisual"/>：
/// <list type="bullet">
/// <item>这一层自己的内容由 <see cref="NodeContentHandler"/> 画，内容来自 <see cref="Node.DrawSelfSections"/> 的快照；</item>
/// <item>子节点是它的 <c>CompositionVisual.Children</c>，按 <see cref="Node.ZSortedChildren"/> 排；</item>
/// <item>Size / Offset / Opacity / ClipToBounds 从 Node 和 GraphicsLayer 同步；</item>
/// <item>内缩/圆角裁剪另外写到 <c>CompositionVisual.Clip</c>，由 <see cref="CompositionClipMapper"/> 负责。</item>
/// </list>
///
/// 如果 modifier 在内容之后继续画（例如 Border），这些指令不能留在主视觉里——
/// 主视觉的内容永远在子视觉之下。此时会额外创建一个覆盖视觉，排在本节点所有子视觉之后，
/// 专门承载“子节点之上”的内容。没有这类内容时不会创建它。
///
/// 它不是 Control，也没有自己的 Avalonia 布局/命中；控制和协调器都在它上面。
/// </summary>
public sealed class CompositionNodeVisual
{
    private readonly Compositor _compositor;
    private readonly Node _node;
    private readonly NodeContentHandler _handler;
    private readonly List<CompositionNodeVisual> _children = new();

    private NodeContentHandler? _overlayHandler;
    private CompositionCustomVisual? _overlayVisual;
    private bool _hasOverlayContent;
    private readonly CompositionClipCache _clipCache = new();

    internal CompositionNodeVisual(Compositor compositor, Node node)
    {
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _handler = new NodeContentHandler();
        Visual = compositor.CreateCustomVisual(_handler);
    }

    public Node Node => _node;

    public CompositionCustomVisual Visual { get; }

    public IReadOnlyList<CompositionNodeVisual> Children => _children;

    /// <summary>承载“子节点之上”内容的视觉；只有存在这类内容时才创建。</summary>
    internal CompositionCustomVisual? OverlayVisual => _overlayVisual;

    /// <summary>
    /// 把 Node 的视觉属性同步到 CompositionVisual。每次布局后调用。
    /// 这里不重录内容；内容是否失效由 <see cref="Node.IsSelfDrawValid"/> 决定。
    /// </summary>
    internal void UpdateVisual()
    {
        var layer = _node.Modifiers.Find<GraphicsLayer>();
        var clip = _node.Modifiers.Find<Clip>();
        var opacity = _node.Opacity * (layer?.Opacity ?? 1);

        Visual.Visible = _node.IsVisible;
        Visual.Opacity = (float)Math.Clamp(opacity, 0, 1);
        Visual.ClipToBounds = clip is not null;
        Visual.Size = new AvaloniaVector(_node.Size.Width, _node.Size.Height);
        Visual.Offset = new AvaloniaVector3D(_node.RelativePosition.X, _node.RelativePosition.Y, 0);

        // 裁剪落在这个 clip 所在的 layout 空间里；padding 在 clip 前面时只裁内容区。
        // 矩形满裁剪仍交给 ClipToBounds 快路径。
        var clipSpace = clip is null
            ? default
            : clip.GetSpaceBounds(_node);
        CompositionClipMapper.Apply(Visual, clip, clipSpace, _node.Size, _clipCache);

        if (layer is null)
            CompositionTransformMapper.Reset(Visual);
        else
            CompositionTransformMapper.Apply(layer.GetTransformMatrix(_node.Size), Visual);

        if (_overlayVisual is not null)
        {
            // 覆盖视觉和主视觉同坐标、同尺寸，并作为子视觉继承主视觉的
            // clip / opacity / transform；不要重复设置这些属性。
            _overlayVisual.Size = Visual.Size;
            _overlayVisual.Offset = default;
            _overlayVisual.Visible = _hasOverlayContent;
        }
    }

    internal void SetContent(
        DrawList content,
        DrawList overlay,
        CorePoint origin,
        CoreSize size)
    {
        var snapshot = new NodeDrawSnapshot(content, origin, size);
        _handler.SetSnapshot(snapshot);
        Visual.SendHandlerMessage(NodeContentHandler.InvalidateMessage);

        _hasOverlayContent = overlay.Count > 0;
        if (_hasOverlayContent)
        {
            EnsureOverlay();
            _overlayHandler!.SetSnapshot(new NodeDrawSnapshot(overlay, origin, size));
            _overlayVisual!.SendHandlerMessage(NodeContentHandler.InvalidateMessage);
        }

        if (_overlayVisual is not null)
            _overlayVisual.Visible = _hasOverlayContent;
    }

    /// <summary>
    /// 把子视觉对象同步到指定顺序。复用已有视觉对象，只调整 CompositionVisual.Children 的顺序。
    /// 覆盖视觉（如果存在）永远排在所有子视觉之后。
    /// </summary>
    internal void SyncChildren(IReadOnlyList<CompositionNodeVisual> desired)
    {
        var children = Visual.Children;
        var desiredVisuals = new List<CompositionVisual>(desired.Count + 1);

        for (var i = 0; i < desired.Count; i++)
            desiredVisuals.Add(desired[i].Visual);

        if (_overlayVisual is not null)
            desiredVisuals.Add(_overlayVisual);

        // 先移除不在目标集合里的视觉。覆盖视觉总在最后，不能靠“从尾部截断”
        // 来删子节点，否则会把覆盖视觉删掉、留下要删除的子节点。
        var desiredSet = new HashSet<CompositionVisual>(
            desiredVisuals, ReferenceEqualityComparer.Instance);

        for (var i = children.Count - 1; i >= 0; i--)
        {
            if (!desiredSet.Contains(children[i]))
                children.RemoveAt(i);
        }

        for (var i = 0; i < desiredVisuals.Count; i++)
        {
            var child = desiredVisuals[i];
            if (i < children.Count && ReferenceEquals(children[i], child))
                continue;

            var existing = children.IndexOf(child);
            if (existing >= 0)
                children.RemoveAt(existing);

            if (i < children.Count)
                children.Insert(i, child);
            else
                children.Add(child);
        }

        _children.Clear();
        for (var i = 0; i < desired.Count; i++)
            _children.Add(desired[i]);
    }

    private void EnsureOverlay()
    {
        if (_overlayVisual is not null)
            return;

        _overlayHandler = new NodeContentHandler();
        _overlayVisual = _compositor.CreateCustomVisual(_overlayHandler);
        _overlayVisual.Size = Visual.Size;
        _overlayVisual.Offset = default;
        _overlayVisual.ClipToBounds = false;
        _overlayVisual.Opacity = 1;
        _overlayVisual.Visible = true;
    }
}
