using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 滚动条可见性（对应 WinUI ScrollView 的 <c>ScrollingScrollBarVisibility</c>）：
/// Auto 时空闲收缩为距外侧边 2 的 2px 细线滑块（无轨道无箭头），悬停时展开出轨道与上下箭头，
/// 停后保留 2 秒再收缩；Hidden 永不显示且占位折叠为零。
/// </summary>
public enum ScrollbarVisibility
{
    /// <summary>需要时展开（可滚动且滚动中/悬停时），空闲收缩为细线。</summary>
    Auto,

    /// <summary>始终展开显示（即使内容装得下）。</summary>
    Visible,

    /// <summary>始终隐藏且不占位。</summary>
    Hidden,
}

/// <summary>
/// <summary>
/// 滚动条节点（对应 Compose Desktop 的 `VerticalScrollbar`/`HorizontalScrollbar`，样式取 WinUI ScrollBar）：
/// 与滚动容器并排放置、共享同一份 <see cref="ScrollState"/>（适配器模式同 Compose 的 ScrollbarAdapter），
/// 布局约定：滚动条的轴向长度等于容器视口长度（同高/同宽），滑块几何据此换算：
/// 总量 = 有效轴长 + MaxValue，滑块长 = max(30, 有效轴长²/总量)，滑块起点 = 偏移/总量×有效轴长，
/// 有效轴长 = 轴长 − 两端按钮行各 12（收缩态按钮不可见但行位仍让出，滑块不顶头尾）− 展开时的滑块端部间隙各 2。
/// 两种形态（对齐 WinUI ConsciousStates）：展开态有轨道（圆角 6）+ 两端箭头按钮（RepeatButton 式：按住 400ms
/// 后每 50ms 步进 48px；箭头为 SegoeIcons 字形轮廓）+ 圆头滑块（宽 = 轴宽 − 两侧内缩 2，半径 = 宽/2）；收缩态无轨道无按钮，
/// 滑块缩为距外侧边 2 的 2px 细线（TouchIndicator 的 PanningThumb）；
/// 展开/收缩以 167ms 补间（`ScrollBarExpandDuration`/`ContractDuration`）。Auto 空闲 2 秒后收缩
/// （`ScrollBarContractDelay`），不直接消失。占位宽度恒为 Thickness（12），收缩不引发布局跳动
/// （WinUI 为覆盖层实现，本框架为布局内控件的适配）。
/// 交互：拖滑块按比例改偏移（无飞行尾巴）、点轨道向该方向翻一页（动画补间）、点/按住箭头步进。
/// 滚轮事件不在此消费（穿过落到下方容器）。默认尺寸/配色取 WinUI ScrollBar 主题资源：
/// 轴宽 12、滑块最小长 30、圆角 3、轨道半透明、滑块 ControlStrongFillColorDefault（各状态同色）。
/// </summary>
public sealed class ScrollbarNode : Node
{
    private const double DefaultThickness = 12;
    private const double MinThumbLength = 30;
    private const double ThumbInset = 2;
    // 展开态滑块轴向两端与箭头按钮之间的间隙（模板按钮行之外再让 2px）。
    private const double ThumbAxisGap = 2;
    // 收缩态细线滑块宽 2（WinUI 空闲指示的细线形态，距外侧边 2px、不贴边）。
    private const double ContractedThumbWidth = 2;
    private const double LineStep = 48;
    private const long RepeatDelayNanos = 400_000_000L;
    private const long RepeatIntervalNanos = 50_000_000L;

    // 未显式传色时走主题语义色（滑块 ControlStrongFillColorDefault、轨道 DividerStrokeColorDefault）；
    // 显式传色优先且不随主题变。

    private static readonly TweenSpec<float> PageTween = new(200, easing: EasingFunctions.EaseOut);

    /// <summary>Auto 模式停滚/离 hover 后保持展开的时长（纳秒，对应 WinUI 的 2000ms 收缩倒计时）。</summary>
    private const long HideDelayNanos = 2_000_000_000L;

    private static readonly TweenSpec<float> ExpandSpec = new(167, easing: EasingFunctions.FastOutSlowIn);

    private readonly MonotonicFrameClock? _clock;
    private readonly Animatable<float, AnimationVector1D> _expandAnim;
    private CancellationTokenSource? _hideStop;
    private int _hideGeneration;
    private bool _hideCountdownPending;
    private bool _withinHideWindow;
    private float _expandTarget;
    private CancellationTokenSource? _repeatStop;
    private float _lineTarget;

    private int _hoverButton = -1; // -1 无、0 起始端（上/左）、1 末端（下/右）
    private int _pressedButton = -1;

    public ScrollbarNode(
        ScrollState state,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        MonotonicFrameClock? clock = null,
        double thickness = DefaultThickness,
        Color? thumbColor = null,
        Color? trackColor = null,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible)
        : base(NodeKind.Custom)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        Orientation = orientation;
        _clock = clock;
        Visibility = visibility;
        _expandAnim = new Animatable<float, AnimationVector1D>(
            visibility == ScrollbarVisibility.Visible ? 1f : 0f, TwoWayConverters.Float);
        _expandTarget = _expandAnim.Value;
        Thickness = thickness > 0 ? thickness : DefaultThickness;
        _thumbColorOverride = thumbColor;
        _trackColorOverride = trackColor;

        Modifiers.AddPinned(new ScrollbarDrawNode(this));
        Modifiers.AddPinned(new ScrollbarPointerNode(this));
    }

    public ScrollState State { get; internal set; }

    public ScrollOrientation Orientation { get; internal set; }

    /// <summary>可见性模式（Auto/Visible/Hidden；默认 Visible 保持既有常显行为）。</summary>
    public ScrollbarVisibility Visibility { get; internal set; }

    /// <summary>当前展开度（0 收缩细线、1 完全展开带箭头；Visible 恒 1）。</summary>
    internal float ExpandFraction => _expandAnim.Value;

    /// <summary>是否处于展开态（展开度过半；箭头按钮仅展开态可点）。</summary>
    internal bool IsExpanded => _expandAnim.Value > 0.5f;

    /// <summary>箭头按钮边长（等于轴宽，WinUI ScrollBarSize）。</summary>
    internal double ButtonSize => Thickness;

    internal bool DraggingThumb { get; private set; }

    internal double Thickness { get; private set; }

    private Color? _thumbColorOverride;
    private Color? _trackColorOverride;

    /// <summary>滑块色（显式传色优先，否则主题 ControlStrongFillColorDefault）。</summary>
    internal Color ThumbColor => _thumbColorOverride ?? ThemeAmbient.Peek.ControlStrongFillColorDefault;

    /// <summary>轨道色（显式传色优先，否则主题 DividerStrokeColorDefault）。</summary>
    internal Color TrackColor => _trackColorOverride ?? ThemeAmbient.Peek.DividerStrokeColorDefault;

    internal bool Hovered { get; private set; }

    /// <summary>
    /// 有效轴长：两端恒让出按钮行（模板网格中按钮行恒占位，收缩态按钮不可见但行高仍在），
    /// 展开态再多让出滑块与按钮之间的间隙；展开度动画期间按比例插值。
    /// </summary>
    internal double EffectiveAxisLength(double axisLength) =>
        Math.Max(0, axisLength - (2 * ButtonSize) - (2 * ThumbAxisGap * _expandAnim.Value));

    /// <summary>
    /// 滑块几何（沿滚动轴的起点与长度，含端部按钮行与展开间隙偏移）。
    /// 无可滚量时滑块铺满有效轴长（两按钮之间）。
    /// </summary>
    internal (double Start, double Length) GetThumbGeometry(double axisLength)
    {
        if (axisLength <= 0)
            return (0, 0);

        var travelStart = ButtonSize + (ThumbAxisGap * _expandAnim.Value);
        var effective = EffectiveAxisLength(axisLength);
        if (effective <= 0)
            return (travelStart, 0);

        var max = State.MaxValue;
        if (max <= 0f)
            return (travelStart, effective);

        var total = effective + max;
        var length = Math.Min(effective, Math.Max(MinThumbLength, effective * effective / total));
        var start = Math.Clamp(effective * (State.Offset / total), 0, effective - length);
        return (start + travelStart, length);
    }

    /// <summary>按轴坐标判定箭头按钮（仅展开态）：-1 无、0 起始端（上/左）、1 末端（下/右）。</summary>
    internal int ButtonAt(double axisPos, double axisLength)
    {
        if (!IsExpanded)
            return -1;
        if (axisPos < ButtonSize)
            return 0;
        return axisPos > axisLength - ButtonSize ? 1 : -1;
    }

    internal int HoverButton => _hoverButton;

    internal int PressedButton => _pressedButton;

    internal void SetHoverButton(int button)
    {
        if (_hoverButton == button)
            return;
        _hoverButton = button;
        InvalidateDraw();
    }

    /// <summary>按下箭头按钮：立即步进一格（48px）并启动按住连发（400ms 后每 50ms 一格）。</summary>
    internal void PressButton(int button)
    {
        _pressedButton = button;
        _lineTarget = State.Offset;
        StepLine(button);
        InvalidateDraw();
        StartRepeat(button);
    }

    /// <summary>释放箭头按钮：停连发并清按下态。</summary>
    internal void ReleaseButton()
    {
        StopRepeat();
        if (_pressedButton == -1)
            return;
        _pressedButton = -1;
        InvalidateDraw();
    }

    void StepLine(int button)
    {
        // 步进直接落点（不用补间）：连发间隔 50ms 小于补间时长，反复重启动画会让值永远写不出来；
        // 单击 48px 直接落点、按住连发即连续滚动，与滑块拖动的跟手口径一致。
        var direction = button == 0 ? -1 : 1;
        _lineTarget = Math.Clamp(_lineTarget + direction * (float)LineStep, 0f, State.MaxValue);
        State.ScrollTo(_lineTarget);
    }

    void StartRepeat(int button)
    {
        StopRepeat();
        if (_clock is null)
            return;

        var stop = new CancellationTokenSource();
        _repeatStop = stop;
        _ = RepeatAsync(button, stop.Token);
    }

    void StopRepeat()
    {
        _repeatStop?.Cancel();
        _repeatStop?.Dispose();
        _repeatStop = null;
    }

    async Task RepeatAsync(int button, CancellationToken cancellationToken)
    {
        try
        {
            var start = await _clock!.WithFrameNanos(time => time, cancellationToken);
            var next = start + RepeatDelayNanos;
            while (true)
            {
                var now = await _clock.WithFrameNanos(time => time, cancellationToken);
                if (now >= next)
                {
                    StepLine(button);
                    next = now + RepeatIntervalNanos;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>声明层更新配置时调用：换状态/朝向/尺寸/配色/可见性。</summary>
    internal void ApplyConfig(
        ScrollState state,
        ScrollOrientation orientation,
        double thickness,
        Color? thumbColor,
        Color? trackColor,
        ScrollbarVisibility visibility = ScrollbarVisibility.Visible)
    {
        ArgumentNullException.ThrowIfNull(state);
        var changed = !ReferenceEquals(State, state) || Orientation != orientation || Visibility != visibility;
        State = state;
        Orientation = orientation;
        Visibility = visibility;
        Thickness = thickness > 0 ? thickness : DefaultThickness;
        _thumbColorOverride = thumbColor;
        _trackColorOverride = trackColor;
        if (changed)
        {
            _hideGeneration++;
            _hideStop?.Cancel();
            _hideStop = null;
            _hideCountdownPending = false;
            _withinHideWindow = false;
            StopRepeat();
            _pressedButton = -1;
            _hoverButton = -1;
            _expandAnim.SnapTo(visibility == ScrollbarVisibility.Visible ? 1f : 0f);
            _expandTarget = _expandAnim.Value;
            InvalidateMeasure();
        }

        InvalidateDraw();
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        // Hidden 与 Auto-不可滚动折叠为零尺寸（WinUI ComputedVisibility Collapsed 口径；紧约束的下限除外）。
        if (Visibility == ScrollbarVisibility.Hidden ||
            (Visibility == ScrollbarVisibility.Auto && State.MaxValue <= 0f))
        {
            var collapsed = constraints.Constrain(Size.Zero);
            return scope.Layout(collapsed.Width, collapsed.Height, _ => { });
        }

        UpdateAutoVisibility();

        var vertical = Orientation == ScrollOrientation.Vertical;
        var axisMax = vertical ? constraints.MaxHeight : constraints.MaxWidth;
        var axis = double.IsInfinity(axisMax) ? 0 : axisMax;
        var size = constraints.Constrain(vertical
            ? new Size(Thickness, axis)
            : new Size(axis, Thickness));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    /// <summary>轨道翻页（点轨道时）：动画补间一页；无时钟直接落点。</summary>
    internal void PageBy(int direction, double pageSize)
    {
        var target = Math.Clamp(State.Offset + direction * (float)pageSize, 0f, State.MaxValue);
        if (target == State.Offset)
            return;

        if (_clock is null)
        {
            State.ScrollTo(target);
            return;
        }

        _ = PageAsync(target);
    }

    async Task PageAsync(float target)
    {
        try
        {
            await State.Animatable.AnimateTo(target, PageTween, _clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal void SetHovered(bool hovered)
    {
        if (Hovered == hovered)
            return;

        Hovered = hovered;
        UpdateAutoVisibility();
        InvalidateDraw();
    }

    internal void SetDraggingThumb(bool dragging)
    {
        if (DraggingThumb == dragging)
            return;

        DraggingThumb = dragging;
        UpdateAutoVisibility();
        InvalidateDraw();
    }

    /// <summary>
    /// 当前是否应保持展开：仅鼠标悬停在滚动条上（WinUI 行为：滚动本身不展开，内容滚动时只有细线滑块移动）。
    /// 拖滑块/按住箭头期间指针被捕获，悬停状态保持。
    /// </summary>
    internal bool IsShowActive() => Hovered || DraggingThumb || _pressedButton >= 0;

    /// <summary>
    /// 按当前模式刷新展开目标（在测量/绘制/悬停变化时调用）：
    /// Visible 恒展开；Auto 时活动期间展开并启动 2 秒倒计时，倒计时到期且活动停止后收缩为细线。
    /// </summary>
    internal void UpdateAutoVisibility()
    {
        if (Visibility == ScrollbarVisibility.Visible)
        {
            SetExpandTarget(1f);
            return;
        }

        if (Visibility == ScrollbarVisibility.Hidden)
        {
            SetExpandTarget(0f);
            return;
        }

        if (IsShowActive() || _withinHideWindow)
        {
            _withinHideWindow = true;
            SetExpandTarget(1f);
            ScheduleHideCountdown();
        }
    }

    void ScheduleHideCountdown()
    {
        if (_hideCountdownPending)
            return;

        if (_clock is null)
        {
            // 无时钟无法计时：悬停/拖动解除后下一次刷新直接收缩（UpdateAutoVisibility 活动条件不再成立时）。
            _withinHideWindow = IsShowActive();
            if (!_withinHideWindow)
                SetExpandTarget(0f);
            return;
        }

        _hideCountdownPending = true;
        var generation = ++_hideGeneration;
        var stop = new CancellationTokenSource();
        _hideStop = stop;
        _ = HideAfterAsync(generation, stop.Token);
    }

    async Task HideAfterAsync(int generation, CancellationToken cancellationToken)
    {
        try
        {
            var start = await _clock!.WithFrameNanos(time => time, cancellationToken);
            while (true)
            {
                var now = await _clock.WithFrameNanos(time => time, cancellationToken);
                if (generation != _hideGeneration)
                    return;

                if (IsShowActive())
                {
                    start = now;
                    continue;
                }

                if (now - start >= HideDelayNanos)
                    break;
            }

            if (generation != _hideGeneration)
                return;

            _hideCountdownPending = false;
            _withinHideWindow = false;
            SetExpandTarget(0f);
        }
        catch (OperationCanceledException)
        {
        }
    }

    void SetExpandTarget(float target)
    {
        if (_expandTarget == target)
            return;

        _expandTarget = target;
        if (_clock is null)
        {
            _expandAnim.SnapTo(target);
            return;
        }

        _ = ExpandAsync(target);
    }

    async Task ExpandAsync(float target)
    {
        try
        {
            await _expandAnim.AnimateTo(target, ExpandSpec, _clock!);
        }
        catch (OperationCanceledException)
        {
        }
    }

    static Color WithOpacity(Color color, float opacity) =>
        Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B);

    // WinUI ScrollBarThumbFill 各状态同为 ControlStrongFillColorDefault（悬停不变色）。
    internal Color EffectiveThumbColor(UiTheme theme) =>
        _thumbColorOverride ?? theme.ControlStrongFillColorDefault;

    // 轨道填充：WinUI 为 AcrylicInAppFillColorDefault（半透明背板），本框架滚动条占布局列不overlay 内容，
    // 用不透明的页面层色近似（Dark=Tertiary #282828 柱面、Light=Secondary #EEEEEE），保证双主题下轨道可见。
    internal Color EffectiveTrackColor(UiTheme theme) =>
        _trackColorOverride ?? (theme.Variant == ThemeVariant.Dark
            ? theme.SolidBackgroundFillColorTertiary
            : theme.SolidBackgroundFillColorSecondary);

    /// <summary>
    /// 滚动条绘制（钉住的 DrawModifierNode）：轨道（随展开度淡入）→ 两端箭头按钮 → 滑块。
    /// 收缩态只画 2px 细线滑块（距外侧边 2、行程两端让出按钮行）；展开态滑块宽 8（两侧内缩 2）、两头圆头、轨道圆角 6。
    /// </summary>
    private sealed class ScrollbarDrawNode(ScrollbarNode owner) : DrawModifierNode
    {
        // 箭头字形轮廓：提取自 SegoeIcons.ttf 的 glyf 表（upem 2048），
        // 码点与模板 FontIcon 一一对应（ScrollBar_themeresources.xaml:258/301/344/387）：
        // EDDB 上、EDDC 下、EDD9 左、EDDA 右；按 ScrollBarButtonArrowIconFontSize=8 换算，
        // 以墨迹包围盒中心为原点。Pressed 时按 ScrollBarButtonArrowScalePressed=0.875 缩放。
        private const double PressedArrowScale = 0.875;

        private static readonly PathNode[] ChevronUpGlyph =
        {
            new PathNode.MoveTo(-3.008, 2.98), new PathNode.QuadTo(-3.215, 2.98, -3.395, 2.9),
            new PathNode.QuadTo(-3.574, 2.82, -3.709, 2.686), new PathNode.QuadTo(-3.844, 2.551, -3.922, 2.369),
            new PathNode.QuadTo(-4, 2.188, -4, 1.98), new PathNode.QuadTo(-4, 1.816, -3.955, 1.68),
            new PathNode.QuadTo(-3.91, 1.543, -3.82, 1.41), new PathNode.LineTo(-1.219, -2.375),
            new PathNode.QuadTo(-1.117, -2.523, -0.98, -2.637), new PathNode.QuadTo(-0.844, -2.75, -0.686, -2.826),
            new PathNode.QuadTo(-0.527, -2.902, -0.352, -2.941), new PathNode.QuadTo(-0.176, -2.98, 0, -2.98),
            new PathNode.QuadTo(0.176, -2.98, 0.352, -2.941), new PathNode.QuadTo(0.527, -2.902, 0.686, -2.826),
            new PathNode.QuadTo(0.844, -2.75, 0.98, -2.637), new PathNode.QuadTo(1.117, -2.523, 1.219, -2.375),
            new PathNode.LineTo(3.82, 1.41), new PathNode.QuadTo(3.91, 1.543, 3.955, 1.68),
            new PathNode.QuadTo(4, 1.816, 4, 1.98), new PathNode.QuadTo(4, 2.188, 3.922, 2.369),
            new PathNode.QuadTo(3.844, 2.551, 3.711, 2.686), new PathNode.QuadTo(3.578, 2.82, 3.396, 2.9),
            new PathNode.QuadTo(3.215, 2.98, 3.012, 2.98), new PathNode.LineTo(-3.008, 2.98),
            PathNode.Close.Instance,
        };

        private static readonly PathNode[] ChevronDownGlyph =
        {
            new PathNode.MoveTo(-4, -2), new PathNode.QuadTo(-4, -2.203, -3.922, -2.387),
            new PathNode.QuadTo(-3.844, -2.57, -3.709, -2.705), new PathNode.QuadTo(-3.574, -2.84, -3.395, -2.92),
            new PathNode.QuadTo(-3.215, -3, -3.008, -3), new PathNode.LineTo(3.012, -3),
            new PathNode.QuadTo(3.215, -3, 3.396, -2.922), new PathNode.QuadTo(3.578, -2.844, 3.711, -2.707),
            new PathNode.QuadTo(3.844, -2.57, 3.922, -2.389), new PathNode.QuadTo(4, -2.207, 4, -2.004),
            new PathNode.QuadTo(4, -1.84, 3.955, -1.703), new PathNode.QuadTo(3.91, -1.566, 3.82, -1.43),
            new PathNode.LineTo(1.219, 2.355), new PathNode.QuadTo(1.012, 2.656, 0.689, 2.828),
            new PathNode.QuadTo(0.367, 3, 0, 3), new PathNode.QuadTo(-0.367, 3, -0.689, 2.828),
            new PathNode.QuadTo(-1.012, 2.656, -1.219, 2.355), new PathNode.LineTo(-3.82, -1.43),
            new PathNode.QuadTo(-3.91, -1.563, -3.955, -1.699), new PathNode.QuadTo(-4, -1.836, -4, -2),
            PathNode.Close.Instance,
        };

        private static readonly PathNode[] ChevronLeftGlyph =
        {
            new PathNode.MoveTo(-3, 0), new PathNode.QuadTo(-3, -0.367, -2.828, -0.689),
            new PathNode.QuadTo(-2.656, -1.012, -2.355, -1.219), new PathNode.LineTo(1.43, -3.82),
            new PathNode.QuadTo(1.563, -3.91, 1.699, -3.955), new PathNode.QuadTo(1.836, -4, 2, -4),
            new PathNode.QuadTo(2.203, -4, 2.387, -3.922), new PathNode.QuadTo(2.57, -3.844, 2.705, -3.709),
            new PathNode.QuadTo(2.84, -3.574, 2.92, -3.395), new PathNode.QuadTo(3, -3.215, 3, -3.008),
            new PathNode.LineTo(3, 3.008), new PathNode.QuadTo(3, 3.215, 2.92, 3.395),
            new PathNode.QuadTo(2.84, 3.574, 2.705, 3.709), new PathNode.QuadTo(2.57, 3.844, 2.387, 3.922),
            new PathNode.QuadTo(2.203, 4, 2, 4), new PathNode.QuadTo(1.691, 4, 1.43, 3.82),
            new PathNode.LineTo(-2.355, 1.219), new PathNode.QuadTo(-2.656, 1.012, -2.828, 0.689),
            new PathNode.QuadTo(-3, 0.367, -3, 0), PathNode.Close.Instance,
        };

        private static readonly PathNode[] ChevronRightGlyph =
        {
            new PathNode.MoveTo(-3, 3.008), new PathNode.LineTo(-3, -3.008),
            new PathNode.QuadTo(-3, -3.215, -2.92, -3.395), new PathNode.QuadTo(-2.84, -3.574, -2.705, -3.709),
            new PathNode.QuadTo(-2.57, -3.844, -2.389, -3.922), new PathNode.QuadTo(-2.207, -4, -2, -4),
            new PathNode.QuadTo(-1.691, -4, -1.43, -3.82), new PathNode.LineTo(2.355, -1.219),
            new PathNode.QuadTo(2.66, -1.008, 2.83, -0.688), new PathNode.QuadTo(3, -0.367, 3, 0),
            new PathNode.QuadTo(3, 0.367, 2.83, 0.688), new PathNode.QuadTo(2.66, 1.008, 2.355, 1.219),
            new PathNode.LineTo(-1.43, 3.82), new PathNode.QuadTo(-1.691, 4, -2, 4),
            new PathNode.QuadTo(-2.207, 4, -2.389, 3.922), new PathNode.QuadTo(-2.84, 3.574, -2.705, 3.709),
            new PathNode.QuadTo(-2.57, 3.844, -2.389, 3.922), new PathNode.QuadTo(-3, 3.215, -3, 3.008),
            PathNode.Close.Instance,
        };

        private static PathNode[] Transformed(PathNode[] glyph, Point center, double scale)
        {
            var result = new PathNode[glyph.Length];
            for (int i = 0; i < glyph.Length; i++)
            {
                result[i] = glyph[i] switch
                {
                    PathNode.MoveTo m => new PathNode.MoveTo(center.X + (m.X * scale), center.Y + (m.Y * scale)),
                    PathNode.LineTo l => new PathNode.LineTo(center.X + (l.X * scale), center.Y + (l.Y * scale)),
                    PathNode.QuadTo q => new PathNode.QuadTo(
                        center.X + (q.X1 * scale), center.Y + (q.Y1 * scale),
                        center.X + (q.X2 * scale), center.Y + (q.Y2 * scale)),
                    PathNode.Close => PathNode.Close.Instance,
                    var other => other,
                };
            }
            return result;
        }

        public override void Draw(DrawScope scope, DrawNext next)
        {
            if (owner.Visibility == ScrollbarVisibility.Hidden)
            {
                next(scope);
                return;
            }

            owner.UpdateAutoVisibility();
            var fraction = owner.ExpandFraction;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var vertical = owner.Orientation == ScrollOrientation.Vertical;
            var axisLength = vertical ? bounds.Height : bounds.Width;
            // 轨道圆角：模板 TrackRect 用 2x 转换器（ScrollBarCornerRadius=3 ×2 = 6，见 CornerRadiusFilterConverter.cpp:58）。
            var radius = CornerRadius.All(6);

            if (fraction > 0.01f)
            {
                scope.Fill(bounds, radius, WithOpacity(owner.EffectiveTrackColor(theme), fraction));
                DrawButton(scope, theme, bounds, vertical, axisLength, button: 0, fraction);
                DrawButton(scope, theme, bounds, vertical, axisLength, button: 1, fraction);
            }

            var (start, length) = owner.GetThumbGeometry(axisLength);
            if (length > 0)
            {
                var crossSize = vertical ? bounds.Width : bounds.Height;
                // 收缩（TouchIndicator 的 PanningThumb）：宽 2、距外侧边 2（Margin 2,0,2,0），不贴边；
                // 展开：宽 = 轴宽 − 两侧内缩 2（12 时为 8），两头圆头（半径 = 宽/2 的圆头胶囊形）。
                var contractedCross = Math.Min(ContractedThumbWidth, crossSize);
                var expandedCross = Math.Max(0, crossSize - (2 * ThumbInset));
                var thumbCross = contractedCross + ((expandedCross - contractedCross) * fraction);
                var contractedPos = crossSize - 2 - contractedCross;
                var expandedPos = (crossSize - expandedCross) / 2;
                var crossPos = contractedPos + ((expandedPos - contractedPos) * fraction);
                var thumbRect = vertical
                    ? new Rect(bounds.X + crossPos, bounds.Y + start, thumbCross, length)
                    : new Rect(bounds.X + start, bounds.Y + crossPos, length, thumbCross);
                scope.Fill(
                    thumbRect,
                    CornerRadius.All(thumbCross / 2),
                    owner.EffectiveThumbColor(theme));
            }

            next(scope);
        }

        void DrawButton(
            DrawScope scope, UiTheme theme, Rect bounds, bool vertical, double axisLength, int button, float fraction)
        {
            var size = owner.ButtonSize;
            var rect = vertical
                ? new Rect(bounds.X, button == 0 ? bounds.Y : bounds.Bottom - size, bounds.Width, size)
                : new Rect(button == 0 ? bounds.X : bounds.Right - size, bounds.Y, size, bounds.Height);

            // 模板按钮无背景填充：PointerOver/Pressed 只变箭头前景色，Pressed 另把箭头缩到 0.875。
            var disabled = button == 0 ? owner.State.Offset <= 0f : owner.State.Offset >= owner.State.MaxValue;
            var arrow = disabled ? theme.ControlStrongFillColorDisabled
                : owner._hoverButton == button || owner._pressedButton == button
                    ? theme.TextFillColorSecondary
                    : theme.ControlStrongFillColorDefault;

            // 箭头中心按模板 Padding 内缩 4 后的内容区中心（竖向 0,4,0,0 / 0,0,0,4，横向 4,0,0,0 / 0,0,4,0）。
            const double glyphInset = 4;
            var center = vertical
                ? new Point(
                    rect.X + (rect.Width / 2),
                    rect.Y + (button == 0
                        ? glyphInset + ((rect.Height - glyphInset) / 2)
                        : (rect.Height - glyphInset) / 2))
                : new Point(
                    rect.X + (button == 0
                        ? glyphInset + ((rect.Width - glyphInset) / 2)
                        : (rect.Width - glyphInset) / 2),
                    rect.Y + (rect.Height / 2));

            var glyph = vertical
                ? button == 0 ? ChevronUpGlyph : ChevronDownGlyph
                : button == 0 ? ChevronLeftGlyph : ChevronRightGlyph;
            var scale = owner._pressedButton == button ? PressedArrowScale : 1.0;
            scope.FillPath(Transformed(glyph, center, scale), WithOpacity(arrow, fraction));
        }
    }

    /// <summary>
    /// 滚动条指针输入：箭头按钮（点按步进、按住连发）、滑块拖动（按 总量/有效轴长 比例换算像素位移）
    /// 与轨道翻页；按下即停掉状态上的在途动画（飞行/滚轮补间由手指接管）。
    /// </summary>
    private sealed class ScrollbarPointerNode(ScrollbarNode owner) : PointerInputModifierNode
    {
        private bool _draggingThumb;
        private long _trackedId;
        private double _lastAxisPos;

        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            var vertical = owner.Orientation == ScrollOrientation.Vertical;
            var axisPos = vertical ? change.Position.Y : change.Position.X;
            var axisLength = vertical ? size.Height : size.Width;

            switch (pointerEvent.Type)
            {
                case PointerEventType.Enter:
                    owner.SetHovered(true);
                    owner.SetHoverButton(owner.ButtonAt(axisPos, axisLength));
                    break;

                case PointerEventType.Exit:
                    owner.SetHovered(false);
                    owner.SetHoverButton(-1);
                    break;

                case PointerEventType.Press:
                {
                    if (change.IsConsumed)
                        break;

                    var button = owner.ButtonAt(axisPos, axisLength);
                    if (button >= 0)
                    {
                        owner.State.Animatable.Stop();
                        owner.PressButton(button);
                        _trackedId = change.Id;
                        change.Consume();
                        break;
                    }

                    owner.State.Animatable.Stop();
                    var (thumbStart, thumbLength) = owner.GetThumbGeometry(axisLength);
                    if (axisPos >= thumbStart && axisPos <= thumbStart + thumbLength)
                    {
                        _draggingThumb = true;
                        owner.SetDraggingThumb(true);
                        _trackedId = change.Id;
                        _lastAxisPos = axisPos;
                    }
                    else
                    {
                        owner.PageBy(axisPos < thumbStart ? -1 : 1, axisLength);
                    }

                    change.Consume();
                    break;
                }

                case PointerEventType.Move:
                {
                    if (_draggingThumb && change.Id == _trackedId)
                    {
                        var delta = axisPos - _lastAxisPos;
                        _lastAxisPos = axisPos;

                        var effective = owner.EffectiveAxisLength(axisLength);
                        var total = effective + owner.State.MaxValue;
                        if (effective > 0 && total > 0)
                            owner.State.ScrollBy((float)(delta * total / effective));

                        change.Consume();
                    }
                    else
                    {
                        owner.SetHoverButton(owner.ButtonAt(axisPos, axisLength));
                    }

                    break;
                }

                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    _draggingThumb = false;
                    owner.SetDraggingThumb(false);
                    owner.ReleaseButton();
                    break;
            }
        }

        public override void OnCancelPointerInput()
        {
            _draggingThumb = false;
            owner.SetDraggingThumb(false);
            owner.ReleaseButton();
        }
    }
}
