using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// Composition 后端的顶层宿主。
///
/// 它本身只是一个薄 <see cref="Control"/>：
/// <list type="bullet">
/// <item>测量/摆放仍由 Core 的 Node 树完成；</item>
/// <item>真正的渲染对象是 <see cref="CompositionNodeTree"/> 里的每个 CompositionCustomVisual；</item>
/// <item>它只把根视觉挂到 <see cref="ElementComposition"/> 上，不重放 DrawList；</item>
/// <item>它重写 Render 只画一笔透明全幅矩形（见 <see cref="Render"/>），目的是让组合命中测试能命中宿主自身。</item>
/// </list>
///
/// 输入走宿主自身的指针路由：组合命中测试按渲染数据边界剪枝子树，
/// 没有渲染数据的宿主永远不会成为命中目标（与 Avalonia 控件混排时事件也会错过宿主）。
/// 指针由 <see cref="InputTranslator"/> 统一翻译（鼠标/触摸/笔同一条流）后交给 Core 命中测试。
///
/// 因此它不是“Control 级 ReactorVisual”；Node 级视觉对象在 Control 和协调器之下。
/// </summary>
public sealed class CompositionRoot : Control
{
    private readonly MeasureContext _measureContext;
    private readonly AvaloniaTextShaper _textShaper;
    private readonly PlacementContext _placementContext = new();
    private readonly DrawContext _drawContext = new();
    private readonly InputTranslator _inputTranslator;
    private readonly PointerInputEventProcessor _inputProcessor = new();
    private readonly AvaloniaSemanticsBridge _semanticsBridge;

    private Node? _root;
    private CompositionNodeTree? _tree;
    private bool _firstTreeUpdateLogged;

    // 量测执行期内的量测失效合并迟发旗（见 RequestMeasureInvalidation）。
    private bool _inMeasureOverride;
    private bool _pendingMeasureInvalidation;
    private FocusOwner? _focusOwner;
    private SemanticsOwner? _semanticsOwner;
    private IFrameScheduler? _frameScheduler;
    private AvaloniaFrameClock? _frameClock;
    private IPopupPresenter? _popupPresenter;

    /// <summary>浮层呈现器接缝（默认惰性创建 Avalonia 实现；测试可注入 mock 替换真实弹窗窗）。</summary>
    internal IPopupPresenter? PopupPresenterOverride { get; set; }

    /// <summary>
    /// 共享焦点所有者（弹窗内容根专用，由呈现器在建宿主前挂上宿主根的所有者）：
    /// 一窗一所有者跨树统一（遍历含弹窗内容、焦点全局唯一）；为空则本根自建所有者（宿主根形态）。
    /// </summary>
    internal FocusOwner? SharedFocusOwner { get; set; }

    /// <summary>
    /// 是否为弹窗内容宿主（由呈现器建弹窗宿主时置位）：全窗共享同一呈现器后，宿主根专属的外点转发/
    /// 模态守卫只应在真正的宿主根上生效——弹窗窗自己的按下是"面板内"（由 PopupNode 处理器裁决），
    /// 不能被全局状态表当成外点关掉或被模态守卫吞掉自身移动。
    /// </summary>
    internal bool IsPopupContentRoot { get; set; }

    /// <summary>弹窗内容根配对的锚点（呈现器建窗时挂上）：外距环带判定与关闭请求经它取状态。</summary>
    internal PopupAnchorModifierNode? PopupAnchorNode { get; set; }

    private IPopupPresenter PopupPresenter =>
        _popupPresenter ??= PopupPresenterOverride ?? new AvaloniaPopupPresenter(this, _textShaper);

    /// <summary>是否有模态浮层（焦点陷阱型）经本宿主打开：打开期间宿主输入被拦截（弹窗窗/叠层之外的点击不落到下层控件）。</summary>
    private bool IsModalPopupOpen => !IsPopupContentRoot && _popupPresenter?.HasModalPopup == true;

    /// <summary>
    /// 悬停准入（轻Dismiss 浮层打开期间抑制底层悬停，WinUI 语义）：本树即弹窗树时全放行；
    /// 宿主树内放行命中 PopupNode 子树者（叠层内容）与挂了悬停穿透标记的子树（MenuBar 顶栏），
    /// 其余抑制。无轻Dismiss 浮层打开时全放行。
    /// </summary>
    private bool IsHoverAllowed(Node target)
    {
        if (_popupPresenter is not { HasHoverSuppressingPopup: true })
            return true;

        if (_root is PopupNode)
            return true;

        for (Node? node = target; node is not null; node = node.Parent)
        {
            if (node is PopupNode)
                return true;
            if (node.Modifiers.Find<HoverPassThrough>() is not null)
                return true;
        }

        return false;
    }
    private TextBoxTextInputMethodClient? _imeClient;

    // 上次已通知 IME 管理器重查的焦点文本框（变化时才发重查事件，避免逐帧骚扰）。
    private TextInputNode? _imeField;

    // 失效阶段计数（诊断）：每 5 秒汇总一次各阶段次数与布局趟数，随后清零。
    private int _invMeasureCount;
    private int _invArrangeCount;
    private int _invDrawCount;
    private int _measureRunCount;
    private int _arrangeRunCount;
    private long _ratesLastLogTicks;
    private string? _firstMeasureNodeType;
    private string? _firstArrangeNodeType;

    // 帧时间浮层（REACTOR_FRAME_STATS=1 默认开启）：不走 Reactor 管道，合成线程自绘。
    // 资源（记录器/处理器/视觉）首次开启时才创建；关闭只摘除视觉、保留记录器。
    private bool _frameStatsEnabled =
        Environment.GetEnvironmentVariable("REACTOR_FRAME_STATS") == "1";
    private FrameTimeRecorder? _frameRecorder;
    private FlushPassRecorder? _passRecorder;
    private CompositionCustomVisual? _overlayVisual;
    private FrameStatsOverlayHandler? _overlayHandler;

    /// <summary>
    /// 帧时间浮层开关（刷新趟热力条 + 趟速数字、RAF 帧率小字，动态可开关）：默认跟随环境变量
    /// <c>REACTOR_FRAME_STATS=1</c>。首次开启才创建记录器与浮层视觉并开工；
    /// 关闭只把浮层摘下渲染树（记录器保留，再次开启可直接续画）。
    /// </summary>
    public bool FrameStatsOverlayEnabled
    {
        get => _frameStatsEnabled;
        set
        {
            // 同值默认开启但资源未建（环境变量缺省开启、尚未挂树确保）时仍需走确保路径。
            if (_frameStatsEnabled == value && (!value || _frameRecorder is not null))
                return;

            _frameStatsEnabled = value;
            if (value)
                EnsureFrameStatsOverlay();
            else
                DetachFrameStatsOverlay();
        }
    }

    /// <summary>帧统计浮层处理器（测试诊断用；未启用时为 null）。</summary>
    internal FrameStatsOverlayHandler? OverlayHandler => _overlayHandler;

    /// <summary>帧统计浮层视觉（测试诊断用；未启用时为 null）。</summary>
    internal CompositionCustomVisual? OverlayVisual => _overlayVisual;



    static CompositionRoot()
    {
        // 焦点在本控件上时，IME 客户端请求由本控件应答（绑定当前焦点文本框；无则不设，平台无 IME）。
        InputElement.TextInputMethodClientRequestedEvent.AddClassHandler<CompositionRoot>(
            (root, e) => root.OnTextInputMethodClientRequested(e));
    }

    public CompositionRoot(AvaloniaTextShaper? textShaper = null)
    {
        _textShaper = textShaper ?? new AvaloniaTextShaper();
        _measureContext = new MeasureContext { TextShaper = _textShaper };
        _inputTranslator = new InputTranslator(this);
        _inputProcessor.HoverAllowed = IsHoverAllowed;
        _semanticsBridge = new AvaloniaSemanticsBridge(this);

        // 关掉 Avalonia 默认焦点装饰框：键盘焦点进本控件时 Avalonia 会按其默认模板在控件周围画选中框，
        // 整窗即宿主边界，框会变成绕全窗的一圈——Reactor 内部有自己的焦点环（Core 绘制），不需要这层。
        FocusAdorner = null;

        // 这个 Control 就是输入表面。渲染仍由 CompositionVisual 完成；
        // 打开命中只是为了让 Avalonia 把指针事件送到 OnPointer*，命中路径由 Core 自己算。
        IsHitTestVisible = true;

        // 键盘事件需要控件自己拿到 Avalonia 焦点；按下时会把焦点拉到这里。
        Focusable = true;
    }

    internal Node? Root => _root;

    internal CompositionNodeTree? Tree => _tree;

    /// <summary>帧时间记录器（浮层启用时非空）：供测试喂合成帧数据。</summary>
    internal FrameTimeRecorder? FrameRecorder => _frameRecorder;

    /// <summary>刷新趟记录器（浮层启用时非空）：供测试喂合成趟数据。</summary>
    internal FlushPassRecorder? PassRecorder => _passRecorder;

    /// <summary>
    /// 是否按内容尺寸定尺寸（弹窗内嵌宿主用）：为 true 时量测返回内容尺寸而非撑满可用区域。
    /// </summary>
    internal bool SizeToContent { get; set; }

    /// <summary>当前根节点对应的焦点树；没有根时为 null。</summary>
    internal FocusOwner? FocusOwner => _focusOwner;

    /// <summary>当前根节点对应的语义树；排列后刷新，供 UIA 桥接层读取。</summary>
    internal SemanticsOwner? SemanticsOwner => _semanticsOwner;

    /// <summary>UIA 桥接层；测试用它检查 peer 缓存是否随语义树回收。</summary>
    internal AvaloniaSemanticsBridge SemanticsBridge => _semanticsBridge;

    /// <summary>
    /// 驱动 <see cref="Animatable{T,V}"/> / <see cref="Transition{S}"/> 的帧时钟。
    /// 第一次取用时创建，真正请求帧时才要求宿主已经挂到窗口上。
    /// </summary>
    public MonotonicFrameClock FrameClock =>
        _frameClock ??= new AvaloniaFrameClock(FrameScheduler, _frameRecorder);

    /// <summary>
    /// 把声明层的重组合接到同一个帧来源上：动画和重组合同拍，
    /// 一帧内多次状态写入只组合一次。
    /// </summary>
    public IRecomposerScheduler CreateRecomposerScheduler() => new AvaloniaRecomposerScheduler(this);

    private IFrameScheduler FrameScheduler =>
        _frameScheduler ??= new TopLevelFrameScheduler(this);

    /// <summary>Core 的指针处理器。宿主可以在这里设置 <see cref="PointerInputEventProcessor.Context"/>。</summary>
    internal PointerInputEventProcessor InputProcessor => _inputProcessor;

    /// <summary>取树内节点的组合视觉（弹窗入场元素滑动用；树未建/节点未同步返回 null）。</summary>
    internal global::Avalonia.Rendering.Composition.CompositionVisual? GetNodeVisual(Node node) =>
        _tree?.GetVisual(node);

    internal void SetRoot(Node root)
    {
        if (!ReferenceEquals(_root, root))
        {
            if (_focusOwner is not null)
                _focusOwner.FocusChanged -= OnFocusChanged;

            if (_root is not null)
            {
                _root.Invalidated -= OnRootInvalidated;
                _root.IsTreeRoot = false;
                // 旧根的焦点所有者注册一并摘除（否则注册表残留旧根→所有者条目，弱表项要等旧根被回收才消失）。
                FocusOwner.Registry.Remove(_root);
            }

            root.IsTreeRoot = true;

            _semanticsOwner?.RemoveBridge(_semanticsBridge);

            if (SharedFocusOwner is { } shared)
            {
                // 弹窗树与宿主共用同一所有者：注册表按本树根登记（刚物化目标的 RequestFocus 重试靠它找所有者）。
                _focusOwner = shared;
                FocusOwner.Registry.Remove(root);
                FocusOwner.Registry.Add(root, shared);
                shared.RebuildTargets();
            }
            else
            {
                _focusOwner = new FocusOwner(root);
            }

            _focusOwner.FocusChanged += OnFocusChanged;

            _semanticsOwner = new SemanticsOwner(root);
            _semanticsOwner.AddBridge(_semanticsBridge);

            _root = root;
            _root.Invalidated += OnRootInvalidated;
        }

        _root = root;

        if (_tree is not null)
        {
            _tree.SetRoot(root);
            AttachRootVisual();
            UpdateTree();
        }

        RequestMeasureInvalidation();
    }

    /// <summary>Node 树发生变化后调用；布局会在下一帧重新测量，合成树可立即同步。</summary>
    public void InvalidateReactor()
    {
        RequestMeasureInvalidation();
        UpdateTree();
    }

    /// <summary>量测失效的统一入口：量测执行期内只登记一面旗（量测返回后迟发一趟），
    /// 期外直发。期内的当场转发会把本控件翻回未量测态、饿死本趟排列（见 MeasureOverride）。</summary>
    private void RequestMeasureInvalidation()
    {
        if (_inMeasureOverride)
            _pendingMeasureInvalidation = true;
        else
            InvalidateMeasure();
    }

    protected override global::Avalonia.Size MeasureOverride(global::Avalonia.Size availableSize)
    {
        if (_root is null)
            return default;

        EnsureTree();

        // 画布尺寸喂给树根（内嵌虚拟化切片的根播种；无界时 setter 忽略、保留上值）。
        _root?.SetTreeViewportSize(new global::Reactor.Core.Size(availableSize.Width, availableSize.Height));

        if (Diag.Layout.Enabled) _measureRunCount++;
        var watch = Diag.Layout.Enabled ? Stopwatch.StartNew() : null;
        _inMeasureOverride = true;
        try
        {
            _root.Measure(
                Constraints.Loose(availableSize.Width, availableSize.Height),
                _measureContext);
        }
        finally
        {
            _inMeasureOverride = false;
        }

        // 量测期内登记的失效在此统一迟发：当场转发会翻转 Avalonia 的 IsMeasureValid，
        // 让本趟量测后排列被 AncestorMeasureInvalid 饿死、反复重测永不排列；迟发一趟
        // 后续量测（缓存命中）即放行排列，语义不变（失效合并到下一趟自然发生）。
        if (_pendingMeasureInvalidation)
        {
            _pendingMeasureInvalidation = false;
            InvalidateMeasure();
        }
        if (watch is not null)
        {
            Diag.Layout.LogThrottled(
                DiagLevel.Info, "root-measure", 500,
                "root-measure {ElapsedMs:F2}ms", watch.Elapsed.TotalMilliseconds);
        }

        if (SizeToContent)
        {
            // 弹窗内嵌宿主：尺寸取内容尺寸（量测已按约束钳制），不撑满可用区域。
            return new global::Avalonia.Size(_root.Size.Width, _root.Size.Height);
        }

        // 宿主默认撑满外部（可用区域有限时）：量测仍按可用约束量根，返回尺寸取可用值，
        // 否则宿主只占内容宽度、右侧不接收输入。无界时退回根尺寸。
        var width = double.IsInfinity(availableSize.Width) ? _root.Size.Width : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? _root.Size.Height : availableSize.Height;
        return new global::Avalonia.Size(width, height);
    }

    protected override global::Avalonia.Size ArrangeOverride(global::Avalonia.Size finalSize)
    {
        EnsureTree();
        UpdateOverlayLayout(finalSize);
        if (Diag.Layout.Enabled) _arrangeRunCount++;
        var watch = Diag.Layout.Enabled || _frameStatsEnabled ? Stopwatch.StartNew() : null;
        _root?.Place(Reactor.Core.Point.Zero, _placementContext);
        var placeMs = watch?.Elapsed.TotalMilliseconds ?? 0;
        UpdateTree();
        var treeMs = watch is null ? 0 : watch.Elapsed.TotalMilliseconds - placeMs;

        // 语义边界和焦点状态都依赖摆放结果，所以每次排列后重建快照。
        _semanticsOwner?.Update();

        if (watch is not null && Diag.Layout.Enabled)
        {
            Diag.Layout.LogThrottled(
                DiagLevel.Info, "arrange", 500,
                "arrange place={PlaceMs:F2}ms tree={TreeMs:F2}ms sem={SemMs:F2}ms",
                placeMs, treeMs, watch.Elapsed.TotalMilliseconds - placeMs - treeMs);
        }

        // 浮层喂数：本趟总耗时（摆放+树同步+语义）与树同步段耗时。
        if (_frameStatsEnabled && watch is not null)
            _passRecorder?.RecordPass(
                watch.ElapsedTicks * 1_000_000_000L / Stopwatch.Frequency,
                (long)(treeMs * 1_000_000));

        return finalSize;
    }

    /// <summary>
    /// 只画一笔透明全幅矩形，不画任何实际内容。
    /// 组合命中测试按本控件渲染数据的边界剪枝子树；边界为空时宿主永远命不中、
    /// 指针事件到不了这里。实际内容由子组合视觉绘制（见类说明）。
    /// </summary>
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new global::Avalonia.Rect(Bounds.Size));
    }

    private static global::Reactor.Core.Point ToCorePoint(global::Avalonia.Point point) => new(point.X, point.Y);

    /// <summary>本次按下是否含右键（外点守卫分流用：右键关旧浮层但放行派发）。</summary>
    private bool IsSecondaryPress(PointerPressedEventArgs e) =>
        e.GetCurrentPoint(this).Properties.IsRightButtonPressed;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        // 弹窗窗外距环带（装饰边距内、可见内容外）：纯阴影溢出不参与命中，按下按外点处理——
        // 请求关闭本浮层并吞噬（对照 WinUI 窗口化 Popup：窗矩形含紧致外距，该环带在 XAML 命中外、
        // 按外点轻Dismiss；点击不激活下层控件，与宿主外点语义一致）。陷阱型不适用（模态环带必须拦截）。
        if (IsPopupContentRoot && PopupAnchorNode is { State.FocusTrapping: false } anchor)
        {
            var insets = anchor.State.DecorationInsets;
            if ((insets.Left > 0 || insets.Top > 0 || insets.Right > 0 || insets.Bottom > 0) &&
                !anchor.State.ContainsContentPoint(
                    new global::Reactor.Core.Rect(0, 0, Bounds.Width, Bounds.Height),
                    ToCorePoint(e.GetPosition(this))))
            {
                anchor.ContentRoot.RequestDismiss();
                e.Handled = true;
                return;
            }
        }

        // 外点关闭转发优先于模态守卫：来源是宿主本身（叠层模式下按进浮层子元素者 Source 不等本控件，
        // 不误吞面板内点击）时对最上层轻Dismiss 浮层发请求关闭；左键吞掉（元素不激活），
        // 右键不吞、继续派发——右键菜单以弹起为触发，同元素重按必须能到达元素处理器（按下关旧、松手开新）。
        // 左键按下点在浮层锚点本体上时不算外点（点回文本框继续输入），位置豁免在呈现器内判定；
        // 右键不带位置（同元素重按关旧开新语义不变）。
        if (!IsPopupContentRoot &&
            ReferenceEquals(e.Source, this) &&
            _popupPresenter?.RequestDismissFromOutside(
                IsSecondaryPress(e) ? null : ToCorePoint(e.GetPosition(this))) == true &&
            !IsSecondaryPress(e))
        {
            e.Handled = true;
            return;
        }

        if (IsModalPopupOpen)
        {
            e.Handled = true;
            return;
        }

        // 点中输入表面后，后续键盘事件才会送到这个 Control。
        Focus();

        if (Dispatch(_inputTranslator.TranslateDown(e)))
        {
            e.Handled = true;

            // 按下后捕获指针：移出控件和控件外释放仍会回到同一条命中路径。
            e.Pointer.Capture(this);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (IsModalPopupOpen)
        {
            e.Handled = true;
            return;
        }

        if (Dispatch(_inputTranslator.TranslateMove(e)))
            e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (IsModalPopupOpen)
        {
            _inputTranslator.Reset(e.Pointer.Id);
            e.Handled = true;
            return;
        }

        var handled = Dispatch(_inputTranslator.TranslateUp(e));
        _inputTranslator.Reset(e.Pointer.Id);

        if (handled)
            e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        // 浮层打开时滚轮落在宿主上：先尝试请求关闭（优先于模态守卫，未命中再吞噬）；
        // 滚轮点在锚点本体上同样不算外点（位置豁免与按下同口径）。
        if (!IsPopupContentRoot &&
            ReferenceEquals(e.Source, this) &&
            _popupPresenter?.RequestDismissFromOutside(ToCorePoint(e.GetPosition(this))) == true)
        {
            e.Handled = true;
            return;
        }

        if (IsModalPopupOpen)
        {
            e.Handled = true;
            return;
        }

        var translated = _inputTranslator.TranslateWheel(e);
        if (Diag.Scroll.Enabled)
        {
            var pos = translated.Changes[0].Position;
            Diag.Scroll.LogInfo(
                "host-wheel delta={DX:0.###},{DY:0.###} pos={X:0},{Y:0}",
                e.Delta.X, e.Delta.Y, pos.X, pos.Y);
        }

        if (Dispatch(translated))
            e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);

        if (_root is not null &&
            _inputProcessor.ProcessExit(_root, _inputTranslator.TranslateMove(e)))
        {
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);

        // 释放事件通常已经清空路径；只有意外丢失捕获时才补一个 Cancel。
        if (_root is not null && _inputProcessor.HasPointerPath)
            _inputProcessor.Process(_root, _inputTranslator.TranslateCancel(e.Pointer.Id));
        else
            _inputTranslator.Reset(e.Pointer.Id);
    }

    private bool Dispatch(PointerEvent pointerEvent) =>
        _root is not null && _inputProcessor.Process(_root, pointerEvent);

    /// <summary>焦点变化后刷新语义树，让 UIA 的 Focused 属性跟上；焦点文本框变化时通知 IME 管理器重查客户端
    /// （Avalonia 焦点在本控件上恒定，不重查则管理器永远停在首次同步查询到的空结果）。</summary>
    private void OnFocusChanged(Focusable? focused)
    {
        _semanticsOwner?.Update();

        var field = FindFocusedTextField();
        if (!ReferenceEquals(field, _imeField))
        {
            _imeField = field;
            RaiseEvent(new global::Avalonia.Input.TextInput.TextInputMethodClientRequeryRequestedEventArgs
            {
                RoutedEvent = global::Avalonia.Input.InputMethod.TextInputMethodClientRequeryRequestedEvent,
            });
        }
    }

    /// <summary>焦点链上最近的文本框（无则 null）。</summary>
    private TextInputNode? FindFocusedTextField()
    {
        for (var node = _focusOwner?.FocusedNode; node is not null; node = node.Parent)
        {
            if (node is TextInputNode field)
                return field.Enabled ? field : null;
        }

        return null;
    }

    /// <summary>
    /// 节点失效按阶段分流（对标 Compose 的三阶段观察：
    /// 量测读到的状态变 → 请求重组布局；布局读到的变 → 只请求重排；
    /// 绘制读到的变 → 只失效图层、合并一次同步，不触发量测/排列/语义重建）。
    /// 快照直写（如滚动偏移、动画写值）不经重组提交，必须走这条信号才会上屏。
    /// </summary>
    private void OnRootInvalidated(Node node, InvalidationPhase phase)
    {
        if (Diag.Invalidation.Enabled)
        {
            switch (phase)
            {
                case InvalidationPhase.Measure:
                    _invMeasureCount++;
                    _firstMeasureNodeType ??= node.GetType().Name;
                    break;
                case InvalidationPhase.Arrange:
                    _invArrangeCount++;
                    _firstArrangeNodeType ??= node.GetType().Name;
                    break;
                case InvalidationPhase.Draw: _invDrawCount++; break;
            }

            var now = Environment.TickCount64;
            if (now - _ratesLastLogTicks >= 5000)
            {
                _ratesLastLogTicks = now;
                Diag.Invalidation.LogInfo(
                    "rates invMeasure={Measure}({FirstMeasure}) invArrange={Arrange}({FirstArrange}) invDraw={Draw} " +
                    "measureRuns={MeasureRuns} arrangeRuns={ArrangeRuns} (5s window) byType[{Summary}]",
                    _invMeasureCount, _firstMeasureNodeType ?? "-", _invArrangeCount, _firstArrangeNodeType ?? "-",
                    _invDrawCount, _measureRunCount, _arrangeRunCount,
                    Diag.DrainInvalidationSummary());
                _invMeasureCount = _invArrangeCount = _invDrawCount = 0;
                _measureRunCount = _arrangeRunCount = 0;
                _firstMeasureNodeType = _firstArrangeNodeType = null;
            }
        }

        switch (phase)
        {
            case InvalidationPhase.Measure:
                RequestMeasureInvalidation();
                break;
            case InvalidationPhase.Arrange:
                InvalidateArrange();
                break;
            case InvalidationPhase.Draw:
                ScheduleDrawFlush();
                break;
        }
    }

    private bool _drawFlushing;
    private bool _drawFlushAgain;
    private bool _drawFlushPending;

    /// <summary>
    /// 仅绘制失效的合并刷新：失效先登记待刷标志，投递到 Render 优先级统一刷一趟
    /// （帧内多次失效只刷一次，呈现前完成同步）；更新期间重入的绘制失效记一面旗，
    /// 当前趟结束后立即再刷一趟，直到无重入失效为止。
    /// 延迟账：视觉同步最迟延一帧，但上屏本来要等 vsync，感知延迟不增（对标 Compose 帧首统一应用变更）；
    /// 量测/排列失效不走这里（Avalonia 布局标志天然按帧合并）。
    /// </summary>
    private void ScheduleDrawFlush()
    {
        Diag.NoteInvalidation("FlushEntry", 100);
        if (_tree is null)
            return;

        if (_drawFlushing)
        {
            _drawFlushAgain = true;
            Diag.NoteInvalidation("FlushSkip", 101);
            return;
        }

        if (_drawFlushPending)
        {
            Diag.NoteInvalidation("FlushSkip", 102);
            return;
        }

        _drawFlushPending = true;
        global::Avalonia.Threading.Dispatcher.UIThread.Post(FlushDrawPending, global::Avalonia.Threading.DispatcherPriority.Render);

        // Render 优先级作业要等渲染帧被调度才跑：无人触发帧时（如停滚后的纯悬停变化）作业会饿死、画面冻住。
        // 标记视觉失效保证帧被调度，作业在呈现前执行（合并语义不变，只是多一次空帧登记）。
        InvalidateVisual();
    }

    private void FlushDrawPending()
    {
        _drawFlushPending = false;
        if (_tree is null)
            return;

        _drawFlushing = true;
        var watch = _frameStatsEnabled ? Stopwatch.StartNew() : null;
        try
        {
            // 上限防活锁：绘制处理中节点自失效振荡时不在一帧内无限刷树，余量投递下一帧。
            var iterations = 0;
            do
            {
                _drawFlushAgain = false;
                UpdateTree();
            }
            while (_drawFlushAgain && ++iterations < 8);

            if (_drawFlushAgain)
            {
                _drawFlushPending = true;
                global::Avalonia.Threading.Dispatcher.UIThread.Post(
                    FlushDrawPending, global::Avalonia.Threading.DispatcherPriority.Render);
            }
        }
        finally
        {
            _drawFlushing = false;
        }

        // 浮层喂数：纯绘制刷新整趟计为一趟（总时长 = 树同步时长）；空趟（处理节点数为零）不记录，
        // 避免跟随 arrange 趟的尾随空刷虚高趟速。
        if (watch is not null && _tree.LastProcessedCount > 0)
        {
            var nanos = watch.ElapsedTicks * 1_000_000_000L / Stopwatch.Frequency;
            _passRecorder?.RecordPass(nanos, nanos);
        }
    }

    /// <summary>UIA 从这个 peer 进入语义树；子 peer 在 <see cref="AvaloniaSemanticsBridge"/> 里构建。</summary>
    protected override AutomationPeer OnCreateAutomationPeer() =>
        new SemanticsAutomationPeer(this, _semanticsBridge);

    /// <summary>把 Core 键盘事件交给焦点树；返回 true 表示已消费。</summary>
    public bool DispatchKey(KeyEvent keyEvent)
    {
        var handled = _focusOwner?.DispatchKeyEvent(keyEvent) == true;
        if (handled)
            _imeClient?.NotifyTextChanged();

        return handled;
    }

    /// <summary>IME 客户端请求：焦点链上最近的文本框接管（禁用时不提供）。</summary>
    private void OnTextInputMethodClientRequested(global::Avalonia.Input.TextInput.TextInputMethodClientRequestedEventArgs e)
    {
        if (FindFocusedTextField() is { } field)
            e.Client = GetOrCreateImeClient(field);
    }

    private TextBoxTextInputMethodClient GetOrCreateImeClient(TextInputNode field)
    {
        if (_imeClient is not null && ReferenceEquals(_imeClient.Field, field))
            return _imeClient;

        return _imeClient = new TextBoxTextInputMethodClient(this, field);
    }

    /// <summary>当前顶层的平台剪贴板包装（未入视觉树/无顶层时为 null，文本框剪贴板快捷键随之为无操作）。</summary>
    internal Reactor.Core.IClipboard? GetClipboard()
    {
        var platform = TopLevel.GetTopLevel(this)?.Clipboard;
        return platform is null ? null : new AvaloniaClipboard(platform);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        var isEscape = e.Key == global::Avalonia.Input.Key.Escape;

        // 模态打开时非 Escape 仍先吞（与既有守卫一致）；Escape 放行到焦点分发（浮层逐级处理或兜底）。
        if (IsModalPopupOpen && !isEscape)
        {
            e.Handled = true;
            return;
        }

        if (DispatchKey(_inputTranslator.TranslateKey(e, KeyEventType.KeyDown)))
        {
            e.Handled = true;
            return;
        }

        // 焦点分发未消费 Escape 时兜底关最深合格浮层（悬停开窗、焦点留在宿主侧的情形）；
        // 焦点在浮层内时已由 PopupNode 逐级处理，不走这里。
        if (isEscape && _popupPresenter?.RequestDismissDeepest() == true)
        {
            e.Handled = true;
            return;
        }

        if (IsModalPopupOpen)
            e.Handled = true;
    }

    /// <summary>焦点离开本宿主（Tab 出边界/切到 Avalonia 同级控件/窗口失活）：存下核心焦点供返回恢复。</summary>
    protected override void OnLostFocus(global::Avalonia.Input.FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _focusOwner?.SaveFocusForRestore();
    }

    /// <summary>焦点返回本宿主：恢复离开前的核心焦点（无存档时由首个 Tab 在分发里落首项，不在此抢先）。
    /// Tab/方向键回来按键盘来源恢复（焦点框亮），其余按编程式（不亮）。</summary>
    protected override void OnGotFocus(global::Avalonia.Input.FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        var origin = e.NavigationMethod is global::Avalonia.Input.NavigationMethod.Tab
            or global::Avalonia.Input.NavigationMethod.Directional
            ? FocusOrigin.Keyboard
            : FocusOrigin.Programmatic;
        _focusOwner?.RestoreSavedFocus(origin);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (IsModalPopupOpen)
        {
            e.Handled = true;
            return;
        }

        if (DispatchKey(_inputTranslator.TranslateKey(e, KeyEventType.KeyUp)))
            e.Handled = true;
    }

    /// <summary>文本输入直达焦点链（IME 提交文本同样经此）；TextBox 以 KeyDown+Text 消费。</summary>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);

        if (IsModalPopupOpen)
        {
            e.Handled = true;
            return;
        }

        if (DispatchKey(new KeyEvent(
                Reactor.Core.Key.Unknown, KeyEventType.KeyDown, KeyboardModifiers.None, e.Text)))
        {
            e.Handled = true;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (Diag.Visual.Enabled)
        {
            Diag.Visual.LogInfo(
                "diag-tree attach self={Self} coreRoot={RootType}#{RootHash} coreChildren={Children} treeNull={TreeNull}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this),
                _root?.GetType().Name,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_root!),
                _root?.Children.Count, _tree is null);
        }

        EnsureTree();
        ReactorDebug.RegisterRoot(this);
        TryAutoFocus();
    }

    /// <summary>
    /// 无显式 Avalonia 焦点时宿主自聚焦：窗口里还没有任何控件被明确聚焦（用户代码 Focus、点击、
    /// Tab 导航都算）时，本宿主拿 Avalonia 焦点，键盘事件一开始就进 Reactor——直接嵌窗时首个
    /// Tab 不再先落空、混排在 Avalonia 控件中时不必先点一下宿主。弹窗内容根除外（由呈现器开窗落焦）。
    /// 只在挂树时试一次（外加未就绪时补投递一次且复查无明确焦点），不做常驻抢夺：Tab 遍历出宿主
    /// 落到 Avalonia 同级控件后不会被拉回。
    /// </summary>
    private void TryAutoFocus()
    {
        if (IsPopupContentRoot || IsFocused || HasExplicitFocusInThisRoot())
            return;

        if (Focus())
            return;

        // 刚挂树时可能尚未可见/可聚焦（Focus 被拒）：下一调度趟复查后再补一次，期间若已有明确焦点则放弃。
        global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!IsPopupContentRoot && this.IsAttachedToVisualTree() && !IsFocused && !HasExplicitFocusInThisRoot())
                Focus();
        });
    }

    /// <summary>本顶层窗口内是否已有明确的 Avalonia 焦点目标（别人的窗口里有不算本窗的）。</summary>
    private bool HasExplicitFocusInThisRoot()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.FocusManager?.GetFocusedElement() is not { } focused)
            return false;

        if (ReferenceEquals(focused, this) || ReferenceEquals(focused, topLevel))
            return false;

        return focused is not Visual focusedVisual
            || ReferenceEquals(TopLevel.GetTopLevel(focusedVisual), topLevel);
    }

    /// <summary>
    /// 确保合成树已建：附加到视觉树时 ElementVisual 可能尚未就绪（弹窗窗模板应用时机不同），
    /// 未就绪时由量测/排列入口重试补建，避免内容宿主永远没有视觉树（白窗）。
    /// </summary>
    private void EnsureTree()
    {
        if (_tree is not null || _root is null)
            return;

        var elementVisual = ElementComposition.GetElementVisual(this);
        if (elementVisual is null)
            return;

        _tree = new CompositionNodeTree(elementVisual.Compositor, _drawContext, PopupPresenter);
        _tree.SetRoot(_root);
        AttachRootVisual();
        if (Diag.Visual.Enabled)
        {
            Diag.Visual.LogInfo(
                "diag-tree tree-created self={Self} coreRoot={RootType}#{RootHash} coreChildren={Children}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this),
                _root?.GetType().Name,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_root!),
                _root?.Children.Count);
        }

        UpdateTree();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (Diag.Visual.Enabled)
        {
            Diag.Visual.LogInfo(
                "diag-tree detach self={Self} hadTree={HadTree}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), _tree is not null);
        }

        ReactorDebug.UnregisterRoot(this);

        // 树消亡全清：本树内浮层锚点会话硬终止（窗已去、树不再更新，Prune 等不到，
        // 状态与窗体只能在此确定性回收；含内部组件效应的声明层硬拆除）。
        _tree?.CloseAllAnchors();
        ElementComposition.SetElementChildVisual(this, null);
        _tree = null;
        _firstTreeUpdateLogged = false;
        _overlayVisual = null;
        _overlayHandler = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void AttachRootVisual()
    {
        var rootVisual = _tree?.RootVisual;
        if (rootVisual is null)
            return;

        ElementComposition.SetElementChildVisual(this, rootVisual.Visual);

        if (_frameStatsEnabled)
            EnsureFrameStatsOverlay();
    }

    /// <summary>
    /// 开启浮层：首次调用才创建记录器（并接上已存在的帧时钟）与浮层视觉；
    /// 已挂载到窗口时立即补挂到根视觉末尾并启动其动画帧循环。
    /// </summary>
    private void EnsureFrameStatsOverlay()
    {
        _frameRecorder ??= new FrameTimeRecorder();
        _passRecorder ??= new FlushPassRecorder();
        if (_tree is not null)
            _tree.CountProcessed = true;
        if (_frameClock is not null)
            _frameClock.Recorder = _frameRecorder;

        if (_tree?.RootVisual is not { } rootVisual)
            return;

        var created = _overlayVisual is null;
        _overlayVisual ??= CreateOverlayVisual(rootVisual.Visual.Compositor);
        EnsureOverlayChild(rootVisual.Visual);
        UpdateOverlayLayout(Bounds.Size);
        if (!created)
            _overlayVisual.SendHandlerMessage(FrameStatsOverlayHandler.Start);
    }

    /// <summary>关闭浮层：仅把视觉摘下渲染树（记录器与处理器保留，再次开启直接续画）。</summary>
    private void DetachFrameStatsOverlay()
    {
        if (_tree is not null)
            _tree.CountProcessed = false;

        if (_overlayVisual is not null
            && _tree?.RootVisual?.Visual is CompositionContainerVisual container)
        {
            container.Children.Remove(_overlayVisual);
        }
    }

    /// <summary>同步节点树后把帧浮层补挂为根视觉的末子级（SyncChildren 会清掉它，故每次更新后补挂）。</summary>
    private void UpdateTree()
    {
        _tree?.Update();
        if (Diag.Visual.Enabled && _tree is not null && !_firstTreeUpdateLogged)
        {
            _firstTreeUpdateLogged = true;
            Diag.Visual.LogInfo(
                "diag-tree first-update self={Self} processed={Processed} rootVisualChildren={Children} childVisual={HasChild}",
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this),
                _tree.LastProcessedCount, _tree.RootVisual?.Children.Count,
                ElementComposition.GetElementChildVisual(this) is not null);
        }
        // 静止光标下内容滚动/布局变化后纠正 hover（无 Move 事件时 Enter/Exit 永不重合成，表现为高亮时灵时不灵）：
        // 布局后（Arrange→UpdateTree）与纯绘制帧（裁剪动画）都走到这里，统一在此刷新。
        if (_root is not null)
            _inputProcessor.RefreshHover(_root);
        if (_frameStatsEnabled && _tree?.RootVisual is { } rootVisual)
            EnsureOverlayChild(rootVisual.Visual);
    }

    private void EnsureOverlayChild(CompositionVisual parent)
    {
        if (_overlayVisual is null || parent is not CompositionContainerVisual container)
            return;

        var children = container.Children;
        if (children.Count == 0 || !ReferenceEquals(children[^1], _overlayVisual))
        {
            children.Remove(_overlayVisual);
            children.Add(_overlayVisual);
        }
    }

    /// <summary>
    /// 强制把 Visible/Opacity 同步到服务端：合成视觉的客户端默认值已是 true/1，
    /// 直接赋同值不会产生同步变更，服务端仍停在零值而被渲染遍跳过（节点视觉靠每次更新重设才幸免）。
    /// </summary>
    private static void ForceVisible(CompositionVisual visual)
    {
        visual.Visible = false;
        visual.Visible = true;
        visual.Opacity = 0;
        visual.Opacity = 1;
    }

    private CompositionCustomVisual CreateOverlayVisual(Compositor compositor)
    {
        var handler = new FrameStatsOverlayHandler(_frameRecorder!, _passRecorder!);
        _overlayHandler = handler;
        var visual = compositor.CreateCustomVisual(handler);
        ForceVisible(visual);
        visual.SendHandlerMessage(FrameStatsOverlayHandler.Start);
        return visual;
    }

    private void UpdateOverlayLayout(global::Avalonia.Size size)
    {
        if (_overlayVisual is not null)
        {
            _overlayVisual.Size = new global::Avalonia.Vector(size.Width, size.Height);
            _overlayVisual.Offset = default;
        }
    }
}
