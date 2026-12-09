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
/// <item>没有 <see cref="Clip"/> 时，这一层自己的内容由主视觉画，内容来自
/// <see cref="Node.DrawSelfSections"/> 的快照；</item>
/// <item>子节点按 <see cref="Node.ZSortedChildren"/> 排；</item>
/// <item>Size / Offset / Opacity 从 Node 和 GraphicsLayer 同步；根视觉本身不带裁剪；</item>
/// <item>有 <see cref="Clip"/> 时，主视觉不画内容也不带裁剪，而是把自内容拆到子视觉、
/// 把子节点放进按顺序嵌套的 clip 容器，见 <see cref="SyncClips"/>。</item>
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
    private readonly VisualAnimationBinder _animationBinder;
    private readonly List<CompositionNodeVisual> _children = new();
    private readonly CompositionClipCache _clipCache = new();

    private NodeContentHandler? _contentHandler;
    private CompositionCustomVisual? _contentVisual;
    private bool _hasContent;

    private NodeContentHandler? _overlayHandler;
    private CompositionCustomVisual? _overlayVisual;
    private bool _hasOverlayContent;

    private readonly List<CompositionContainerVisual> _clipVisuals = new();
    private readonly List<CompositionClipCache> _clipCaches = new();
    private bool _hasClips;
    private bool _clipModeInitialized;

    internal CompositionNodeVisual(Compositor compositor, Node node)
    {
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _handler = new NodeContentHandler();
        _animationBinder = new VisualAnimationBinder(compositor);
        Visual = compositor.CreateCustomVisual(_handler);
    }

    public Node Node => _node;

    public CompositionCustomVisual Visual { get; }

    public IReadOnlyList<CompositionNodeVisual> Children => _children;

    /// <summary>承载“子节点之上”内容的视觉；只有存在这类内容时才创建。</summary>
    internal CompositionCustomVisual? OverlayVisual => _overlayVisual;

    /// <summary>
    /// 承载子节点的 clip 容器，从最外层到最内层。没有 <see cref="Clip"/> 时为空。
    /// 第一个是根视觉的直接子对象，最后一个直接挂子节点。
    /// </summary>
    internal IReadOnlyList<CompositionContainerVisual> ClipVisuals => _clipVisuals;

    /// <summary>
    /// 把 Node 的视觉属性同步到 CompositionVisual。每次布局后调用。
    /// 这里不重录内容；内容是否失效由 <see cref="Node.IsSelfDrawValid"/> 决定。
    /// </summary>
    internal void UpdateVisual()
    {
        var layer = _node.Modifiers.Find<GraphicsLayer>();
        var clips = new List<Clip>(_node.Modifiers.FindAll<Clip>());
        var hasClips = clips.Count > 0;
        var opacity = _node.Opacity * (layer?.Opacity ?? 1);

        // clip 的有无会改变自内容的落点（主视觉 vs 子视觉），必须重录一次。
        if (_clipModeInitialized && hasClips != _hasClips)
            _node.InvalidateDraw();
        _clipModeInitialized = true;
        _hasClips = hasClips;

        Visual.Visible = _node.IsVisible;
        var layerTween = layer?.Animation as TweenSpec<float>;
        _animationBinder.ApplyOpacity(Visual, (float)Math.Clamp(opacity, 0, 1), layerTween);
        Visual.Size = new AvaloniaVector(_node.Size.Width, _node.Size.Height);
        Visual.Offset = new AvaloniaVector3D(_node.RelativePosition.X, _node.RelativePosition.Y, 0);

        // 根视觉永远不带裁剪。自内容的 clip 顺序由 DrawList 里的 push/pop 保证；
        // 子节点由嵌套的 clip 容器保证。这样 clip 之前的绘制不会被误裁。
        Visual.ClipToBounds = false;
        CompositionClipMapper.Apply(Visual, null, default, _node.Size, _clipCache);

        SyncClips(clips);

        if (_contentVisual is not null)
        {
            _contentVisual.Size = Visual.Size;
            _contentVisual.Offset = default;
            _contentVisual.ClipToBounds = false;
            _contentVisual.Visible = _hasContent;
        }

        if (_overlayVisual is not null)
        {
            // 覆盖视觉和主视觉同坐标、同尺寸，并作为子视觉继承主视觉的
            // opacity / transform；不要重复设置这些属性。它不继承 clip：
            // 覆盖内容的裁剪已经由 DrawList 的 push/pop 精确处理。
            _overlayVisual.Size = Visual.Size;
            _overlayVisual.Offset = default;
            _overlayVisual.Visible = _hasOverlayContent;
        }

        if (layer is null)
        {
            _animationBinder.StopAll(Visual);
            CompositionTransformMapper.Reset(Visual);
        }
        else if (layerTween is not null && VisualAnimationBinder.MapEasing(layerTween.Easing) is not null)
        {
            // 组合动画路径：终值先行写入基础属性，动画在服务端从当前显示值补间到终值。
            var (translation, scale, rotation) = CompositionTransformMapper.Decompose(layer.GetTransformMatrix(_node.Size));
            Visual.AnchorPoint = new AvaloniaVector(0, 0);
            Visual.CenterPoint = default;
            _animationBinder.ApplyTranslation(Visual, translation, layerTween);
            _animationBinder.ApplyScale(Visual, scale, layerTween);
            _animationBinder.ApplyRotation(Visual, rotation, layerTween);
        }
        else
        {
            _animationBinder.StopAll(Visual);
            CompositionTransformMapper.Apply(layer.GetTransformMatrix(_node.Size), Visual);
        }
    }

    internal void SetContent(
        DrawList content,
        DrawList overlay,
        CorePoint origin,
        CoreSize size)
    {
        if (_hasClips)
        {
            // 根视觉在 clip 模式下是纯容器，不能再保留旧内容。
            _handler.SetSnapshot(new NodeDrawSnapshot(new DrawList(), origin, size));
            Visual.SendHandlerMessage(NodeContentHandler.InvalidateMessage);

            _hasContent = HasDrawableOps(content);
            if (_hasContent)
            {
                EnsureContentVisual();
                _contentHandler!.SetSnapshot(new NodeDrawSnapshot(content, origin, size));
                _contentVisual!.SendHandlerMessage(NodeContentHandler.InvalidateMessage);
            }

            if (_contentVisual is not null)
                _contentVisual.Visible = _hasContent;
        }
        else
        {
            var snapshot = new NodeDrawSnapshot(content, origin, size);
            _handler.SetSnapshot(snapshot);
            Visual.SendHandlerMessage(NodeContentHandler.InvalidateMessage);

            if (_contentVisual is not null)
                _contentVisual.Visible = false;
        }

        _hasOverlayContent = HasDrawableOps(overlay);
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
    ///
    /// 有 clip 时，子视觉挂在最内层 clip 容器下；否则直接挂在主视觉下。
    /// 覆盖视觉（如果存在）永远排在所有子视觉之后，并且不在 clip 容器里——
    /// clip 之前的覆盖绘制不应被裁剪。
    /// </summary>
    internal void SyncChildren(IReadOnlyList<CompositionNodeVisual> desired)
    {
        var childVisuals = new List<CompositionVisual>(desired.Count);
        for (var i = 0; i < desired.Count; i++)
            childVisuals.Add(desired[i].Visual);

        if (_hasClips)
        {
            var rootChildren = new List<CompositionVisual>(_clipVisuals.Count + 2);
            if (_contentVisual is not null && _hasContent)
                rootChildren.Add(_contentVisual);
            if (_clipVisuals.Count > 0)
                rootChildren.Add(_clipVisuals[0]);
            if (_overlayVisual is not null && _hasOverlayContent)
                rootChildren.Add(_overlayVisual);

            SyncVisualChildren(Visual, rootChildren);

            for (var i = 0; i < _clipVisuals.Count; i++)
            {
                IReadOnlyList<CompositionVisual> link = i + 1 < _clipVisuals.Count
                    ? new List<CompositionVisual> { _clipVisuals[i + 1] }
                    : childVisuals;
                SyncVisualChildren(_clipVisuals[i], link);
            }
        }
        else
        {
            var rootChildren = new List<CompositionVisual>(childVisuals.Count + 1);
            rootChildren.AddRange(childVisuals);
            if (_overlayVisual is not null && _hasOverlayContent)
                rootChildren.Add(_overlayVisual);

            SyncVisualChildren(Visual, rootChildren);
        }

        _children.Clear();
        for (var i = 0; i < desired.Count; i++)
            _children.Add(desired[i]);
    }

    private void SyncClips(IReadOnlyList<Clip> clips)
    {
        while (_clipVisuals.Count < clips.Count)
        {
            var visual = _compositor.CreateContainerVisual();
            visual.Size = Visual.Size;
            visual.Offset = default;
            visual.Opacity = 1;
            visual.Visible = true;
            _clipVisuals.Add(visual);
            _clipCaches.Add(new CompositionClipCache());
        }

        while (_clipVisuals.Count > clips.Count)
        {
            var last = _clipVisuals[_clipVisuals.Count - 1];
            last.Children.Clear();
            _clipVisuals.RemoveAt(_clipVisuals.Count - 1);
            _clipCaches.RemoveAt(_clipCaches.Count - 1);
        }

        for (var i = 0; i < clips.Count; i++)
        {
            var visual = _clipVisuals[i];
            var clip = clips[i];

            visual.Size = Visual.Size;
            visual.Offset = default;
            visual.Opacity = 1;
            visual.Visible = _node.IsVisible;
            visual.ClipToBounds = true;

            // clip 落在这个 clip 所在的 layout 空间里；padding 在 clip 前面时只裁内容区。
            // 多个 clip 通过嵌套容器叠加，而不是只保留最外层。
            CompositionClipMapper.Apply(visual, clip, clip.GetSpaceBounds(_node), _node.Size, _clipCaches[i]);
        }
    }

    private static void SyncVisualChildren(
        CompositionContainerVisual parent,
        IReadOnlyList<CompositionVisual> desiredVisuals)
    {
        var children = parent.Children;

        // 先移除不在目标集合里的视觉。覆盖视觉/连接容器总在最后，不能靠“从尾部截断”
        // 来删子节点，否则会把最后一项删掉、留下要删除的视觉。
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
    }

    /// <summary>
    /// 判断一层绘制列表是否真的产生像素。只含 push/pop 的列表只是成对的栈操作，
    /// 没有实际绘制；用它来避免为空的覆盖层/内容层创建额外视觉对象。
    /// </summary>
    private static bool HasDrawableOps(DrawList list)
    {
        for (var i = 0; i < list.Ops.Count; i++)
        {
            if (list.Ops[i] is not PushClipOp and not PushTransformOp and not PopOp)
                return true;
        }

        return false;
    }

    private void EnsureContentVisual()
    {
        if (_contentVisual is not null)
            return;

        _contentHandler = new NodeContentHandler();
        _contentVisual = _compositor.CreateCustomVisual(_contentHandler);
        _contentVisual.Size = Visual.Size;
        _contentVisual.Offset = default;
        _contentVisual.ClipToBounds = false;
        _contentVisual.Opacity = 1;
        _contentVisual.Visible = false;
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
