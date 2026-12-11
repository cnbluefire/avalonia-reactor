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
/// <item>Size / Offset / Opacity 从 Node 和 VisualProperties 同步；根视觉本身不带裁剪；</item>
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

    private bool _enterPlayed;
    private bool _exitPlayed;

    internal CompositionNodeVisual(Compositor compositor, Node node)
    {
        _compositor = compositor ?? throw new ArgumentNullException(nameof(compositor));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _handler = new NodeContentHandler();
        _animationBinder = new VisualAnimationBinder(compositor);
        Visual = compositor.CreateCustomVisual(_handler);
    }

    internal Node Node => _node;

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
        var props = _node.VisualProperties;
        var transition = _node.Modifiers.Find<EnterExitTransitionNode>();
        var clips = new List<Clip>(_node.Modifiers.FindAll<Clip>());
        var hasClips = clips.Count > 0;
        var opacity = _node.Opacity * (props?.Opacity ?? 1);

        // 自然值：节点不带过渡/图层时的基础属性。过渡动画围绕自然值播（进场从离场态、
        // 离场向离场态），图层矩阵先按既有约定拆解并把枢轴烘进平移项。
        var naturalOpacity = (float)Math.Clamp(opacity, 0, 1);
        var naturalTranslation = default(AvaloniaVector3D);
        var naturalScale = new AvaloniaVector3D(1, 1, 1);
        var naturalRotation = 0f;
        if (props is not null)
        {
            (naturalTranslation, naturalScale, naturalRotation) =
                CompositionTransformMapper.Decompose(props.GetTransformMatrix(_node.Size));
        }

        // 裂开枢轴按视觉高换算，须在播放入场（按枢轴设 CenterPoint）前先同步尺寸；
        // 后方还有一处常规赋值，这里只是提前到状态机之前。
        Visual.Size = new AvaloniaVector(_node.Size.Width, _node.Size.Height);

        // 进/出过渡状态机：入场在视觉首次同步时播一次，离场在协调器标记 Exiting 时播一次；
        // 离场期间元素复活则停播恢复自然值（不重放入场，接受一次到位、避免跳变重播）。
        if (transition is null)
        {
            _enterPlayed = false;
            _exitPlayed = false;
        }
        else if (_node.Exiting && !_exitPlayed && transition.Exit is not null)
        {
            _exitPlayed = _animationBinder.PlayExit(
                Visual, transition.Exit, transition.Animation,
                naturalOpacity, naturalTranslation, naturalScale);
        }
        else if (!_node.Exiting && _exitPlayed)
        {
            // 离场中复活：停播恢复自然值且不重放入场（_enterPlayed 置真防下一趟误重播）。
            _animationBinder.StopAll(Visual);
            _exitPlayed = false;
            _enterPlayed = true;
        }
        else if (!_node.Exiting && !_enterPlayed && transition.Enter is not null)
        {
            _enterPlayed = _animationBinder.PlayEnter(
                Visual, transition.Enter, transition.Animation,
                naturalOpacity, naturalTranslation, naturalScale);
        }

        var transitionActive = transition is not null && (_enterPlayed || _exitPlayed);
        var affectsOpacity = false;
        var affectsTranslation = false;
        var affectsScale = false;
        if (transitionActive)
        {
            var (opacityFactor, translationDelta, scaleFactor, scaleFactorY, _) = VisualAnimationBinder.Accumulate(
                transition!.Combined, entering: !_node.Exiting);
            affectsOpacity = opacityFactor is not null;
            affectsTranslation = translationDelta != default;
            affectsScale = scaleFactor != 1f || scaleFactorY != 1f;
        }

        // clip 的有无会改变自内容的落点（主视觉 vs 子视觉），必须重录一次。
        if (_clipModeInitialized && hasClips != _hasClips)
            _node.InvalidateDraw();
        _clipModeInitialized = true;
        _hasClips = hasClips;

        Visual.Visible = _node.IsVisible;

        // 过渡进行中且该通道没有可播插值器接管时跳过同步：基础值已由
        // PlayEnter/PlayExit 写好，立即路径的 Stop 会把过渡动画直接打掉。
        // 通道带可播插值器时照常同步：自然值未变时绑定器直接返回，过渡不扰；变了则按既有约定接管该属性。
        // 离场_exiting 期间受影响通道归离场所有（无条件跳过），否则逐通道动画会同趟把退场动画拉回自然值。
        if (!(_exitPlayed && affectsOpacity) &&
            !(transitionActive && affectsOpacity && !VisualAnimationBinder.Supports(props?.OpacityTransition)))
            _animationBinder.ApplyOpacity(Visual, naturalOpacity, props?.OpacityTransition);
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

        if (props is null)
        {
            if (transitionActive)
            {
                // 只复位过渡不影响的属性；受影响属性的动画与基础值归过渡持有，不能 StopAll。
                if (!affectsTranslation)
                    Visual.Translation = default;
                if (!affectsScale)
                    Visual.Scale = new AvaloniaVector3D(1, 1, 1);
                Visual.RotationAngle = 0;
            }
            else
            {
                _animationBinder.StopAll(Visual);
                CompositionTransformMapper.Reset(Visual);
            }
        }
        else
        {
            // 逐通道同步：每通道按自身插值器走组合动画或立即写入（终值先行、服务端补间）；
            // 过渡进行中且通道无可播插值器时跳过该通道写入，不打掉过渡动画。
            // 缩放受过渡影响时枢轴归过渡所有（Split 枢轴行），不无条件复位（否则同趟抹掉）。
            if (!(transitionActive && affectsScale))
            {
                Visual.AnchorPoint = new AvaloniaVector(0, 0);
                Visual.CenterPoint = default;
            }
            if (!(_exitPlayed && affectsTranslation) &&
                !(transitionActive && affectsTranslation &&
                    !VisualAnimationBinder.SupportsAxis(props.TranslationXTransition, props.TranslationYTransition)))
                _animationBinder.ApplyTranslationAxes(Visual, naturalTranslation,
                    props.TranslationXTransition, props.TranslationYTransition);
            if (!(_exitPlayed && affectsScale) &&
                !(transitionActive && affectsScale &&
                    !VisualAnimationBinder.SupportsAxis(props.ScaleXTransition, props.ScaleYTransition)))
                _animationBinder.ApplyScaleAxes(Visual, naturalScale,
                    props.ScaleXTransition, props.ScaleYTransition);
            _animationBinder.ApplyRotation(Visual, naturalRotation, props.RotationTransition);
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
