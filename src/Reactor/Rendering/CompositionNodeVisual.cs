using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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
/// 例外（阴影独立子视觉）：outset 盒阴影不与面板同画布——它拆到主视觉下的第一个子视觉，
/// 画布按规格外溢外扩、原点平移补偿，继承主视觉的变换/透明度但不受本层画布界与自身 Clip 裁切，
/// 布局上零占用（尺寸只由节点排列后尺寸 + 外溢导出，不进量测）。inset 阴影仍留主列表。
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

    /// <summary>一个 clip 层深上的阴影槽：矩形 op 与掩膜位图按深度共存于同一影子子视觉。</summary>
    private sealed class ShadowSlot
    {
        public required int Depth { get; init; }
        public NodeContentHandler? Handler;
        public CompositionCustomVisual? Visual;
        public bool HasContent;
        public Thickness Extent;
        public DrawList RectOps = new();
        public ShadowRoundedRectOp? Synthesized;
        public Bitmap? MaskBitmap;
    }

    private readonly Dictionary<int, ShadowSlot> _shadowSlots = new();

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

        foreach (var slot in _shadowSlots.Values)
        {
            if (slot.Visual is null)
                continue;

            // 阴影子视觉：尺寸 = 节点尺寸 + 四边外溢，偏移 (-L,-T)：几何完全由排列后尺寸导出，不进布局。
            // 作为主视觉（或对应 clip 容器）的子层继承变换/透明度（面板缩放/淡入淡出同步）。
            slot.Visual.Size = new AvaloniaVector(
                _node.Size.Width + slot.Extent.Horizontal,
                _node.Size.Height + slot.Extent.Vertical);
            slot.Visual.Offset = new AvaloniaVector3D(-slot.Extent.Left, -slot.Extent.Top, 0);
            slot.Visual.ClipToBounds = false;
            slot.Visual.Visible = slot.HasContent;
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
        // 阴影拆分（按 clip 层深分组）：outset 规格抽到对应层深的影子子视觉（外扩画布、快照原点反向平移），
        // 主/overlay 列表只留其余（含 inset 阴影）。层深 = 该 op 在绘制列表中处于几层 Clip 推栈之内。
        var groups = new Dictionary<int, (DrawList Ops, List<BoxShadowSpec> Specs)>();
        content = ExtractOutsetShadows(content, groups);
        overlay = ExtractOutsetShadows(overlay, groups);
        foreach (var depth in groups.Keys)
            SlotFor(depth);
        foreach (var slot in _shadowSlots.Values)
        {
            if (groups.TryGetValue(slot.Depth, out var group))
            {
                slot.RectOps = group.Ops;
                var rectExtent = ThemeShadow.ExtentOf(group.Specs);
                slot.Extent = new Thickness(
                    Math.Max(rectExtent.Left, slot.MaskBitmap is null ? 0 : slot.Extent.Left),
                    Math.Max(rectExtent.Top, slot.MaskBitmap is null ? 0 : slot.Extent.Top),
                    Math.Max(rectExtent.Right, slot.MaskBitmap is null ? 0 : slot.Extent.Right),
                    Math.Max(rectExtent.Bottom, slot.MaskBitmap is null ? 0 : slot.Extent.Bottom));
            }
            else
            {
                // 本趟无阴影组（含 DropShadow 修饰器已被移除的节点复用）：旧掩膜/合成 op 必须清掉，
                // 否则槽永远 HasContent、旧阴影在新内容上残留（跨页复用卡片组件即可见残影）。
                // 仍有掩膜候选的节点由同趟后段 RebuildMask 重新合成，不受影响。
                slot.RectOps = new DrawList();
                slot.Synthesized = null;
                slot.MaskBitmap = null;
                slot.Extent = default;
            }

            RefreshSlotSnapshot(slot, origin, size);
        }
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

        // 阴影子视觉按层深插入 clip 链：depth=0 在 root 第一位（不受本节点 clip 裁），
        // depth=k 挂在第 k 个 clip 容器内首位（被其及外层容器裁剪）——与链上 shadow/clip 先后一致。
        List<CompositionVisual> SlotsAt(int depth)
        {
            var result = new List<CompositionVisual>();
            if (_shadowSlots.TryGetValue(depth, out var slot)
                && slot.Visual is not null && slot.HasContent)
                result.Add(slot.Visual);
            return result;
        }

        if (_hasClips)
        {
            var rootChildren = new List<CompositionVisual>(_clipVisuals.Count + 2);
            rootChildren.AddRange(SlotsAt(0));
            if (_contentVisual is not null && _hasContent)
                rootChildren.Add(_contentVisual);
            if (_clipVisuals.Count > 0)
                rootChildren.Add(_clipVisuals[0]);
            if (_overlayVisual is not null && _hasOverlayContent)
                rootChildren.Add(_overlayVisual);

            SyncVisualChildren(Visual, rootChildren);

            for (var i = 0; i < _clipVisuals.Count; i++)
            {
                var link = SlotsAt(i + 1);
                if (i + 1 < _clipVisuals.Count)
                    link.Add(_clipVisuals[i + 1]);
                else
                    link.AddRange(childVisuals);
                SyncVisualChildren(_clipVisuals[i], link);
            }
        }
        else
        {
            var rootChildren = new List<CompositionVisual>(childVisuals.Count + 2);
            rootChildren.AddRange(SlotsAt(0));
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

    private ShadowSlot SlotFor(int depth)
    {
        if (!_shadowSlots.TryGetValue(depth, out var slot))
        {
            slot = new ShadowSlot { Depth = depth };
            _shadowSlots[depth] = slot;
        }

        return slot;
    }

    private void EnsureSlotVisual(ShadowSlot slot)
    {
        if (slot.Visual is not null)
            return;

        slot.Handler = new NodeContentHandler();
        slot.Visual = _compositor.CreateCustomVisual(slot.Handler);
        slot.Visual.Size = Visual.Size;
        slot.Visual.Offset = default;
        slot.Visual.ClipToBounds = false;
        slot.Visual.Opacity = 1;
        slot.Visual.Visible = false;
    }

    /// <summary>按槽的矩形 op（+合成 op）与掩膜位图刷新快照与几何（外扩画布、原点反向平移）。</summary>
    private void RefreshSlotSnapshot(ShadowSlot slot, CorePoint origin, CoreSize size)
    {
        var list = new DrawList();
        foreach (var op in slot.RectOps.Ops)
            list.Add(op);
        if (slot.Synthesized is not null)
            list.Add(slot.Synthesized);

        slot.HasContent = list.Count > 0 || slot.MaskBitmap is not null;
        if (!slot.HasContent)
        {
            if (slot.Visual is not null)
                slot.Visual.Visible = false;
            return;
        }

        EnsureSlotVisual(slot);
        var shadowOrigin = new CorePoint(origin.X - slot.Extent.Left, origin.Y - slot.Extent.Top);
        var shadowSize = new CoreSize(
            size.Width + slot.Extent.Horizontal,
            size.Height + slot.Extent.Vertical);
        slot.Visual!.Size = new AvaloniaVector(shadowSize.Width, shadowSize.Height);
        slot.Visual.Offset = new AvaloniaVector3D(-slot.Extent.Left, -slot.Extent.Top, 0);
        slot.Handler!.SetSnapshot(new NodeDrawSnapshot(list, shadowOrigin, shadowSize, slot.MaskBitmap));
        slot.Visual.SendHandlerMessage(NodeContentHandler.InvalidateMessage);
        slot.Visual.Visible = true;
    }

    /// <summary>调试快照用：阴影槽摘要（层深、外扩、含矩形 op、含掩膜位图）。</summary>
    internal IReadOnlyList<(int Depth, Thickness Extent, bool HasRect, bool HasMask)> ShadowDebugSlots() =>
        _shadowSlots.Values
            .Where(slot => slot.HasContent)
            .OrderBy(slot => slot.Depth)
            .Select(slot => (slot.Depth, slot.Extent,
                slot.RectOps.Count > 0 || slot.Synthesized is not null,
                slot.MaskBitmap is not null))
            .ToList();

    /// <summary>调试快照用：本节点各子视觉及其角色（main/content/overlay/shadow@层深/clip）。</summary>
    internal IEnumerable<(CompositionVisual Visual, string Role)> DebugVisualRoles()
    {
        yield return (Visual, "main");
        if (_contentVisual is not null)
            yield return (_contentVisual, "content");
        foreach (var slot in _shadowSlots.Values.OrderBy(s => s.Depth))
        {
            if (slot.Visual is not null)
                yield return (slot.Visual, $"shadow@{slot.Depth}");
        }

        foreach (var clipVisual in _clipVisuals)
            yield return (clipVisual, "clip");
        if (_overlayVisual is not null)
            yield return (_overlayVisual, "overlay");
    }

    /// <summary>本节点阴影来源策略非矩形（掩膜候选；Auto 的最终裁决在 <see cref="RebuildMask"/>）。</summary>
    internal bool HasMaskShadowCandidate =>
        _node.Modifiers.Find<DropShadow>() is { } ds && ds.SourcePolicy != DropShadowSourcePolicy.Rect;

    /// <summary>收集本节点各层现有快照（掩膜源：主/内容/覆盖层；不含阴影层自身防反馈）。</summary>
    internal void CollectSnapshots(List<NodeDrawSnapshot> acc)
    {
        if (_handler.CurrentSnapshot is { } main)
            acc.Add(main);
        if (_contentHandler?.CurrentSnapshot is { } content)
            acc.Add(content);
        if (_overlayHandler?.CurrentSnapshot is { } overlay)
            acc.Add(overlay);
    }

    /// <summary>
    /// 重建非矩形来源阴影：InheritFromVisualContent 恒掩膜；Auto 在子树源含文本/图片绘制 op 时掩膜、
    /// 否则合成矩形阴影 op。由 <see cref="CompositionNodeTree"/> 在子树处理完成后调用（当趟后代快照已最新）。
    /// </summary>
    internal void RebuildMask(IReadOnlyList<NodeDrawSnapshot> sources)
    {
        if (_node.Modifiers.Find<DropShadow>() is not { } shadowNode
            || shadowNode.SourcePolicy == DropShadowSourcePolicy.Rect)
            return;

        // 取当前有效规格（Shadows 已含 ShadowFadeState 等绘制期缩放）；BaseShadows 为未缩放原件。
        var specs = new List<BoxShadowSpec>();
        foreach (var spec in shadowNode.Shadows)
        {
            if (!spec.IsInset)
                specs.Add(spec);
        }

        if (specs.Count == 0)
            return;

        var useMask = shadowNode.SourcePolicy == DropShadowSourcePolicy.InheritFromVisualContent
            || SourcesContainTextOrImage(sources);

        // 层深 = 本节点链上该 DropShadow 之前有多少个 Clip（与矩形路径的 op 层深同口径）。
        var depth = 0;
        foreach (var modifier in _node.Modifiers)
        {
            if (ReferenceEquals(modifier, shadowNode))
                break;
            if (modifier is Clip)
                depth++;
        }

        var slot = SlotFor(depth);
        var maskExtent = ThemeShadow.ExtentOf(specs);
        slot.Extent = new Thickness(
            Math.Max(slot.Extent.Left, maskExtent.Left),
            Math.Max(slot.Extent.Top, maskExtent.Top),
            Math.Max(slot.Extent.Right, maskExtent.Right),
            Math.Max(slot.Extent.Bottom, maskExtent.Bottom));

        if (useMask)
        {
            slot.Synthesized = null;
            // 源为原尺寸：跳过本节点自身 clip 的推/弹再取 alpha（后代 clip 保留在各自列表内）。
            var filtered = StripOwnClipPushes(sources);
            var origin = _node.Position;
            var shadowOrigin = new CorePoint(origin.X - slot.Extent.Left, origin.Y - slot.Extent.Top);
            var shadowSize = new CoreSize(
                _node.Size.Width + slot.Extent.Horizontal,
                _node.Size.Height + slot.Extent.Vertical);
            slot.MaskBitmap = BuildMaskBitmap(filtered, shadowOrigin, shadowSize, specs);
        }
        else
        {
            slot.MaskBitmap = null;
            // Auto 回落矩形：本节点不发矩形 op，在此按节点界合成（根坐标与其它阴影 op 同口径）。
            slot.Synthesized = new ShadowRoundedRectOp(
                new Rect(_node.Position.X, _node.Position.Y, _node.Size.Width, _node.Size.Height),
                shadowNode.Radius,
                specs);
        }

        RefreshSlotSnapshot(slot, _node.Position, _node.Size);
    }

    /// <summary>
    /// 掩膜源去本节点 clip：本节点自身快照（主/内容/覆盖层）里的 PushClip/Pop 按栈配对剔除，
    /// 使 alpha 为未经本节点 clip 裁剪的原尺寸内容；后代快照原样保留（其 clip 是自身绘制的一部分）。
    /// </summary>
    private List<NodeDrawSnapshot> StripOwnClipPushes(IReadOnlyList<NodeDrawSnapshot> sources)
    {
        var own = new HashSet<NodeDrawSnapshot>(ReferenceEqualityComparer.Instance);
        if (_handler.CurrentSnapshot is { } main)
            own.Add(main);
        if (_contentHandler?.CurrentSnapshot is { } content)
            own.Add(content);
        if (_overlayHandler?.CurrentSnapshot is { } overlay)
            own.Add(overlay);

        var result = new List<NodeDrawSnapshot>(sources.Count);
        foreach (var snapshot in sources)
        {
            if (!own.Contains(snapshot))
            {
                result.Add(snapshot);
                continue;
            }

            var filtered = new DrawList();
            var stack = new List<bool>(); // true=被剔除的 clip 推栈
            foreach (var op in snapshot.List.Ops)
            {
                switch (op)
                {
                    case PushClipOp:
                        stack.Add(true);
                        break;
                    case PushTransformOp:
                    case PushPathClipOp:
                        stack.Add(false);
                        filtered.Add(op);
                        break;
                    case PopOp:
                        var stripped = stack.Count > 0 && stack[^1];
                        if (stack.Count > 0)
                            stack.RemoveAt(stack.Count - 1);
                        if (!stripped)
                            filtered.Add(op);
                        break;
                    default:
                        filtered.Add(op);
                        break;
                }
            }

            result.Add(new NodeDrawSnapshot(
                filtered, snapshot.Origin,
                new CoreSize(snapshot.Bounds.Width, snapshot.Bounds.Height)));
        }

        return result;
    }

    /// <summary>Auto 裁决：子树源含文本或图片绘制 op 时用掩膜。</summary>
    private static bool SourcesContainTextOrImage(IReadOnlyList<NodeDrawSnapshot> sources)
    {
        foreach (var snapshot in sources)
        {
            foreach (var op in snapshot.List.Ops)
            {
                if (op is DrawTextOp or DrawImageOp)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 掩膜位图生成（UI 线程）：子树快照重放至离屏图取 alpha，逐规格三趟盒式模糊近似高斯、
    /// 按偏移、`SrcOver` 染规格色合成。输出 BGRA 预乘位图，与快照 Bounds 同尺寸域。
    /// </summary>
    private static Bitmap BuildMaskBitmap(
        IReadOnlyList<NodeDrawSnapshot> sources, CorePoint shadowOrigin, CoreSize shadowSize,
        IReadOnlyList<BoxShadowSpec> specs)
    {
        var w = Math.Max(1, (int)Math.Ceiling(shadowSize.Width));
        var h = Math.Max(1, (int)Math.Ceiling(shadowSize.Height));

        var src = new RenderTargetBitmap(new global::Avalonia.PixelSize(w, h), new AvaloniaVector(96, 96));
        using (var ctx = src.CreateDrawingContext())
        using (ctx.PushTransform(
                   global::Avalonia.Matrix.CreateTranslation(-shadowOrigin.X, -shadowOrigin.Y)))
        {
            var replay = new DrawReplay();
            foreach (var snapshot in sources)
                replay.Replay(ctx, snapshot.List);
        }

        var alpha = ReadAlpha(src, w, h);
        src.Dispose();

        var pixels = new byte[w * h * 4];
        foreach (var spec in specs)
        {
            var blurred = BlurAlpha(alpha, w, h, spec.Blur);
            var dx = (int)Math.Round(spec.OffsetX);
            var dy = (int)Math.Round(spec.OffsetY);
            var tintAlpha = spec.Color.A / 255f;
            var tintB = spec.Color.B;
            var tintG = spec.Color.G;
            var tintR = spec.Color.R;
            for (var y = 0; y < h; y++)
            {
                var sy = y - dy;
                if (sy < 0 || sy >= h)
                    continue;

                for (var x = 0; x < w; x++)
                {
                    var sx = x - dx;
                    if (sx < 0 || sx >= w)
                        continue;

                    var sa = blurred[sy * w + sx] * tintAlpha;
                    if (sa <= 0)
                        continue;

                    var idx = (y * w + x) * 4;
                    var inv = 1f - sa / 255f;
                    pixels[idx] = (byte)(tintB * sa / 255f + pixels[idx] * inv);
                    pixels[idx + 1] = (byte)(tintG * sa / 255f + pixels[idx + 1] * inv);
                    pixels[idx + 2] = (byte)(tintR * sa / 255f + pixels[idx + 2] * inv);
                    pixels[idx + 3] = (byte)(sa + pixels[idx + 3] * inv);
                }
            }
        }

        // 掏洞：与矩形阴影的 Difference 挖洞同语义——以内容原始 alpha 为洞形（不透明内容全洞、
        // 半透明内容部分洞），只留轮廓外环，半透明内容内部不透出阴影。
        for (var i = 0; i < alpha.Length; i++)
        {
            var keep = 1f - alpha[i] / 255f;
            if (keep >= 1f)
                continue;

            var idx = i * 4;
            pixels[idx] = (byte)(pixels[idx] * keep);
            pixels[idx + 1] = (byte)(pixels[idx + 1] * keep);
            pixels[idx + 2] = (byte)(pixels[idx + 2] * keep);
            pixels[idx + 3] = (byte)(pixels[idx + 3] * keep);
        }

        var dst = new WriteableBitmap(
            new global::Avalonia.PixelSize(w, h), new AvaloniaVector(96, 96),
            global::Avalonia.Platform.PixelFormat.Bgra8888, global::Avalonia.Platform.AlphaFormat.Premul);
        using (var locked = dst.Lock())
        {
            for (var y = 0; y < h; y++)
                Marshal.Copy(pixels, y * w * 4, IntPtr.Add(locked.Address, y * locked.RowBytes), w * 4);
        }

        return dst;
    }

    private static byte[] ReadAlpha(RenderTargetBitmap bitmap, int w, int h)
    {
        var alpha = new byte[w * h];
        var buffer = Marshal.AllocHGlobal(w * h * 4);
        try
        {
            bitmap.CopyPixels(new global::Avalonia.PixelRect(0, 0, w, h), buffer, w * h * 4, w * 4);
            var raw = new byte[w * h * 4];
            Marshal.Copy(buffer, raw, 0, raw.Length);
            for (var i = 0; i < alpha.Length; i++)
                alpha[i] = raw[i * 4 + 3]; // Bgra8888：alpha 在 +3
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return alpha;
    }

    /// <summary>
    /// 可分离三趟盒式模糊近似高斯（σ 与 Avalonia 换算一致）；边缘钳制。
    /// 大图面降采样模糊（阴影柔和，2× 降采样无可见差别，成本降 4 倍；超大再降一级）。
    /// </summary>
    private static byte[] BlurAlpha(byte[] alpha, int w, int h, double blur)
    {
        if (blur <= 0)
            return alpha;

        var pixels = (long)w * h;
        var scale = pixels > 1_000_000 ? 4 : pixels > 262_144 ? 2 : 1;
        if (scale > 1)
        {
            var small = DownsampleAlpha(alpha, w, h, scale, out var sw, out var sh);
            var blurredSmall = BlurAlphaCore(small, sw, sh, blur / scale);
            return UpsampleAlpha(blurredSmall, sw, sh, w, h);
        }

        return BlurAlphaCore(alpha, w, h, blur);
    }

    private static byte[] DownsampleAlpha(byte[] alpha, int w, int h, int scale, out int sw, out int sh)
    {
        sw = Math.Max(1, w / scale);
        sh = Math.Max(1, h / scale);
        var small = new byte[sw * sh];
        for (var y = 0; y < sh; y++)
        {
            for (var x = 0; x < sw; x++)
            {
                var sum = 0;
                var count = 0;
                for (var dy = 0; dy < scale; dy++)
                {
                    var sy = Math.Min(h - 1, y * scale + dy);
                    for (var dx = 0; dx < scale; dx++)
                    {
                        sum += alpha[sy * w + Math.Min(w - 1, x * scale + dx)];
                        count++;
                    }
                }

                small[y * sw + x] = (byte)(sum / count);
            }
        }

        return small;
    }

    private static byte[] UpsampleAlpha(byte[] alpha, int sw, int sh, int w, int h)
    {
        var result = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            var sy = Math.Min(sh - 1, y * sh / h);
            for (var x = 0; x < w; x++)
                result[y * w + x] = alpha[sy * sw + Math.Min(sw - 1, x * sw / w)];
        }

        return result;
    }

    private static byte[] BlurAlphaCore(byte[] alpha, int w, int h, double blur)
    {
        var radius = Math.Max(1, (int)Math.Round(0.288675 * blur + 0.5));
        var current = new float[alpha.Length];
        for (var i = 0; i < alpha.Length; i++)
            current[i] = alpha[i];
        var buffer = new float[alpha.Length];

        for (var pass = 0; pass < 3; pass++)
        {
            BlurPass(current, buffer, w, h, radius, horizontal: true);
            BlurPass(buffer, current, w, h, radius, horizontal: false);
        }

        var result = new byte[alpha.Length];
        for (var i = 0; i < alpha.Length; i++)
            result[i] = (byte)Math.Clamp(Math.Round(current[i]), 0, 255);
        return result;
    }

    private static void BlurPass(float[] src, float[] dst, int w, int h, int radius, bool horizontal)
    {
        var window = 2 * radius + 1;
        if (horizontal)
        {
            for (var y = 0; y < h; y++)
            {
                var row = y * w;
                var sum = 0f;
                for (var x = -radius; x <= radius; x++)
                    sum += src[row + Math.Clamp(x, 0, w - 1)];
                for (var x = 0; x < w; x++)
                {
                    dst[row + x] = sum / window;
                    sum += src[row + Math.Clamp(x + radius + 1, 0, w - 1)] - src[row + Math.Clamp(x - radius, 0, w - 1)];
                }
            }
        }
        else
        {
            for (var x = 0; x < w; x++)
            {
                var sum = 0f;
                for (var y = -radius; y <= radius; y++)
                    sum += src[Math.Clamp(y, 0, h - 1) * w + x];
                for (var y = 0; y < h; y++)
                {
                    dst[y * w + x] = sum / window;
                    sum += src[Math.Clamp(y + radius + 1, 0, h - 1) * w + x] - src[Math.Clamp(y - radius, 0, h - 1) * w + x];
                }
            }
        }
    }

    /// <summary>
    /// 把列表中的 outset 阴影规格按 clip 层深抽进 <paramref name="groups"/>
    ///（op 矩形保持根坐标，快照原点平移补偿；层深 = 该 op 处于几层 Clip 推栈内），
    /// 返回剔除 outset 后的列表（inset 规格留原 op）；无 outset 时原样返回。
    /// </summary>
    private static DrawList ExtractOutsetShadows(
        DrawList source, Dictionary<int, (DrawList Ops, List<BoxShadowSpec> Specs)> groups)
    {
        var anyOutset = false;
        for (var i = 0; i < source.Ops.Count && !anyOutset; i++)
        {
            if (source.Ops[i] is ShadowRoundedRectOp shadow)
            {
                foreach (var spec in shadow.Shadows)
                {
                    if (!spec.IsInset)
                    {
                        anyOutset = true;
                        break;
                    }
                }
            }
        }

        if (!anyOutset)
            return source;

        var filtered = new DrawList();
        var stack = new List<bool>(); // true=Clip 推栈
        var clipDepth = 0;
        for (var i = 0; i < source.Ops.Count; i++)
        {
            var op = source.Ops[i];
            switch (op)
            {
                case PushClipOp:
                    stack.Add(true);
                    clipDepth++;
                    filtered.Add(op);
                    continue;
                case PushTransformOp:
                case PushPathClipOp:
                    stack.Add(false);
                    filtered.Add(op);
                    continue;
                case PopOp:
                    if (stack.Count > 0)
                    {
                        if (stack[^1])
                            clipDepth--;
                        stack.RemoveAt(stack.Count - 1);
                    }

                    filtered.Add(op);
                    continue;
            }

            if (op is not ShadowRoundedRectOp shadow)
            {
                filtered.Add(op);
                continue;
            }

            List<BoxShadowSpec>? outset = null;
            List<BoxShadowSpec>? inset = null;
            foreach (var spec in shadow.Shadows)
            {
                if (spec.IsInset)
                    (inset ??= new List<BoxShadowSpec>()).Add(spec);
                else
                    (outset ??= new List<BoxShadowSpec>()).Add(spec);
            }

            if (outset is not null)
            {
                if (!groups.TryGetValue(clipDepth, out var group))
                {
                    group = (new DrawList(), new List<BoxShadowSpec>());
                    groups[clipDepth] = group;
                }

                group.Ops.Add(new ShadowRoundedRectOp(shadow.Rect, shadow.Radius, outset));
                group.Specs.AddRange(outset);
            }

            if (inset is not null)
                filtered.Add(new ShadowRoundedRectOp(shadow.Rect, shadow.Radius, inset));
            else if (outset is null)
                filtered.Add(op);
        }

        return filtered;
    }
}
