using System.Diagnostics;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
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
    private readonly PlacementContext _placementContext = new();
    private readonly DrawContext _drawContext = new();
    private readonly InputTranslator _inputTranslator;
    private readonly PointerInputEventProcessor _inputProcessor = new();
    private readonly AvaloniaSemanticsBridge _semanticsBridge;

    private Node? _root;
    private CompositionNodeTree? _tree;
    private FocusOwner? _focusOwner;
    private SemanticsOwner? _semanticsOwner;
    private IFrameScheduler? _frameScheduler;
    private AvaloniaFrameClock? _frameClock;
    private TextFieldTextInputMethodClient? _imeClient;

    // 失效阶段计数（诊断）：每 5 秒汇总一次各阶段次数与布局趟数，随后清零。
    private int _invMeasureCount;
    private int _invArrangeCount;
    private int _invDrawCount;
    private int _measureRunCount;
    private int _arrangeRunCount;
    private long _ratesLastLogTicks;
    private string? _firstMeasureNodeType;
    private string? _firstArrangeNodeType;

    static CompositionRoot()
    {
        // 焦点在本控件上时，IME 客户端请求由本控件应答（绑定当前焦点文本框；无则不设，平台无 IME）。
        InputElement.TextInputMethodClientRequestedEvent.AddClassHandler<CompositionRoot>(
            (root, e) => root.OnTextInputMethodClientRequested(e));
    }

    public CompositionRoot(ITextShaper textShaper)
    {
        _measureContext = new MeasureContext { TextShaper = textShaper };
        _inputTranslator = new InputTranslator(this);
        _semanticsBridge = new AvaloniaSemanticsBridge(this);

        // 这个 Control 就是输入表面。渲染仍由 CompositionVisual 完成；
        // 打开命中只是为了让 Avalonia 把指针事件送到 OnPointer*，命中路径由 Core 自己算。
        IsHitTestVisible = true;

        // 键盘事件需要控件自己拿到 Avalonia 焦点；按下时会把焦点拉到这里。
        Focusable = true;
    }

    public Node? Root => _root;

    public CompositionNodeTree? Tree => _tree;

    /// <summary>当前根节点对应的焦点树；没有根时为 null。</summary>
    public FocusOwner? FocusOwner => _focusOwner;

    /// <summary>当前根节点对应的语义树；排列后刷新，供 UIA 桥接层读取。</summary>
    public SemanticsOwner? SemanticsOwner => _semanticsOwner;

    /// <summary>UIA 桥接层；测试用它检查 peer 缓存是否随语义树回收。</summary>
    internal AvaloniaSemanticsBridge SemanticsBridge => _semanticsBridge;

    /// <summary>
    /// 驱动 <see cref="Animatable{T,V}"/> / <see cref="Transition{S}"/> 的帧时钟。
    /// 第一次取用时创建，真正请求帧时才要求宿主已经挂到窗口上。
    /// </summary>
    public MonotonicFrameClock FrameClock =>
        _frameClock ??= new AvaloniaFrameClock(FrameScheduler);

    /// <summary>
    /// 把声明层的重组合接到同一个帧来源上：动画和重组合同拍，
    /// 一帧内多次状态写入只组合一次。
    /// </summary>
    public IRecomposerScheduler CreateRecomposerScheduler() => new AvaloniaRecomposerScheduler(this);

    private IFrameScheduler FrameScheduler =>
        _frameScheduler ??= new TopLevelFrameScheduler(this);

    /// <summary>Core 的指针处理器。宿主可以在这里设置 <see cref="PointerInputEventProcessor.Context"/>。</summary>
    public PointerInputEventProcessor InputProcessor => _inputProcessor;

    public void SetRoot(Node root)
    {
        if (!ReferenceEquals(_root, root))
        {
            if (_focusOwner is not null)
                _focusOwner.FocusChanged -= OnFocusChanged;

            if (_root is not null)
                _root.Invalidated -= OnRootInvalidated;

            _semanticsOwner?.RemoveBridge(_semanticsBridge);

            _focusOwner = new FocusOwner(root);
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

        if (ScrollDiagnostics.Enabled) _measureRunCount++;
        var watch = ScrollDiagnostics.Enabled ? Stopwatch.StartNew() : null;
        _root.Measure(
            Constraints.Loose(availableSize.Width, availableSize.Height),
            _measureContext);
        if (watch is not null)
        {
            ScrollDiagnostics.LogThrottled(
                "root-measure",
                $"[root-measure] {watch.Elapsed.TotalMilliseconds:F2}ms");
        }

        return new global::Avalonia.Size(_root.Size.Width, _root.Size.Height);
    }

    protected override global::Avalonia.Size ArrangeOverride(global::Avalonia.Size finalSize)
    {
        if (ScrollDiagnostics.Enabled) _arrangeRunCount++;
        var watch = ScrollDiagnostics.Enabled ? Stopwatch.StartNew() : null;
        _root?.Place(Reactor.Core.Point.Zero, _placementContext);
        var placeMs = watch?.Elapsed.TotalMilliseconds ?? 0;
        _tree?.Update();
        var treeMs = watch is null ? 0 : watch.Elapsed.TotalMilliseconds - placeMs;

        // 语义边界和焦点状态都依赖摆放结果，所以每次排列后重建快照。
        _semanticsOwner?.Update();

        if (watch is not null)
        {
            ScrollDiagnostics.LogThrottled(
                "arrange",
                $"[arrange] place={placeMs:F2}ms tree={treeMs:F2}ms sem={watch.Elapsed.TotalMilliseconds - placeMs - treeMs:F2}ms");
        }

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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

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

        if (Dispatch(_inputTranslator.TranslateMove(e)))
            e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        var handled = Dispatch(_inputTranslator.TranslateUp(e));
        _inputTranslator.Reset(e.Pointer.Id);

        if (handled)
            e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        var translated = _inputTranslator.TranslateWheel(e);
        if (ScrollDiagnostics.Enabled)
        {
            var pos = translated.Changes[0].Position;
            ScrollDiagnostics.Log($"[host-wheel] delta={e.Delta.X:0.###},{e.Delta.Y:0.###} pos={pos.X:0},{pos.Y:0}");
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

    /// <summary>焦点变化后刷新语义树，让 UIA 的 Focused 属性跟上。</summary>
    private void OnFocusChanged(Focusable? focused) => _semanticsOwner?.Update();

    /// <summary>
    /// 节点失效按阶段分流（对标 Compose 的三阶段观察：
    /// 量测读到的状态变 → 请求重组布局；布局读到的变 → 只请求重排；
    /// 绘制读到的变 → 只失效图层、合并一次同步，不触发量测/排列/语义重建）。
    /// 快照直写（如滚动偏移、动画写值）不经重组提交，必须走这条信号才会上屏。
    /// </summary>
    private void OnRootInvalidated(Node node, InvalidationPhase phase)
    {
        if (ScrollDiagnostics.Enabled)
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
                ScrollDiagnostics.Log(
                    $"[rates] invMeasure={_invMeasureCount}({(_firstMeasureNodeType ?? "-")}) invArrange={_invArrangeCount}({(_firstArrangeNodeType ?? "-")}) invDraw={_invDrawCount} " +
                    $"measureRuns={_measureRunCount} arrangeRuns={_arrangeRunCount} (5s window) " +
                    $"byType[{ScrollDiagnostics.DrainInvalidationSummary()}]");
                _invMeasureCount = _invArrangeCount = _invDrawCount = 0;
                _measureRunCount = _arrangeRunCount = 0;
                _firstMeasureNodeType = _firstArrangeNodeType = null;
            }
        }

        switch (phase)
        {
            case InvalidationPhase.Measure:
                InvalidateMeasure();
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

    /// <summary>
    /// 仅绘制失效的合并刷新：同步更新节点树；更新期间重入的绘制失效记一面旗，
    /// 当前趟结束后立即再刷一趟，直到无重入失效为止（不依赖调度器续期，
    /// 避免合并标志因续期任务未被调度而卡死、后续失效被节点早退吞掉）。
    /// </summary>
    private void ScheduleDrawFlush()
    {
        ScrollDiagnostics.NoteInvalidation("FlushEntry", 100);
        if (_tree is null)
            return;

        if (_drawFlushing)
        {
            _drawFlushAgain = true;
            ScrollDiagnostics.NoteInvalidation("FlushSkip", 101);
            return;
        }

        _drawFlushing = true;
        try
        {
            do
            {
                _drawFlushAgain = false;
                _tree.Update();
            }
            while (_drawFlushAgain);
        }
        finally
        {
            _drawFlushing = false;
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
        for (var node = _focusOwner?.FocusedNode; node is not null; node = node.Parent)
        {
            if (node is TextFieldNode field)
            {
                if (field.Enabled)
                    e.Client = GetOrCreateImeClient(field);

                return;
            }
        }
    }

    private TextFieldTextInputMethodClient GetOrCreateImeClient(TextFieldNode field)
    {
        if (_imeClient is not null && ReferenceEquals(_imeClient.Field, field))
            return _imeClient;

        return _imeClient = new TextFieldTextInputMethodClient(this, field);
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

        if (DispatchKey(_inputTranslator.TranslateKey(e, KeyEventType.KeyDown)))
            e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);

        if (DispatchKey(_inputTranslator.TranslateKey(e, KeyEventType.KeyUp)))
            e.Handled = true;
    }

    /// <summary>文本输入直达焦点链（IME 提交文本同样经此）；TextField 以 KeyDown+Text 消费。</summary>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);

        if (DispatchKey(new KeyEvent(
                Reactor.Core.Key.Unknown, KeyEventType.KeyDown, KeyboardModifiers.None, e.Text)))
        {
            e.Handled = true;
        }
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
