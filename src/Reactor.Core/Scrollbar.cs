using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 滚动条可见性（对应 WinUI ScrollView 的 <c>ScrollingScrollBarVisibility</c>）：
/// Auto 时空闲收缩为贴边的细线滑块（无轨道无箭头），滚动/悬停/拖动时展开出轨道与上下箭头，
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
/// 有效轴长 = 轴长 − 展开态两端箭头按钮各 12（收缩态无按钮，占满轴长）。
/// 两种形态（对齐 WinUI ConsciousStates）：展开态有轨道 + 上下箭头按钮（RepeatButton 式：按住 400ms
/// 后每 50ms 步进 48px）+ 滑块（宽 8、内缩 2）；收缩态无轨道无按钮，滑块缩为贴边 3px 细线；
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

    /// <summary>有效轴长（扣除展开态两端箭头按钮所占长度；展开度动画期间按比例插值）。</summary>
    internal double EffectiveAxisLength(double axisLength) =>
        Math.Max(0, axisLength - 2 * ButtonSize * _expandAnim.Value);

    /// <summary>
    /// 滑块几何（沿滚动轴的起点与长度，含展开态起始按钮偏移）。
    /// 无可滚量时滑块铺满有效轴长（展开态在两按钮之间）。
    /// </summary>
    internal (double Start, double Length) GetThumbGeometry(double axisLength)
    {
        if (axisLength <= 0)
            return (0, 0);

        var buttonOffset = ButtonSize * _expandAnim.Value;
        var effective = EffectiveAxisLength(axisLength);
        if (effective <= 0)
            return (buttonOffset, 0);

        var max = State.MaxValue;
        if (max <= 0f)
            return (buttonOffset, effective);

        var total = effective + max;
        var length = Math.Min(effective, Math.Max(MinThumbLength, effective * effective / total));
        var start = Math.Clamp(effective * (State.Offset / total), 0, effective - length);
        return (start + buttonOffset, length);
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

    /// <summary>当前是否应保持显示：悬停、拖滑块或关联状态有滚动动画在途。</summary>
    internal bool IsShowActive() => Hovered || DraggingThumb || State.IsScrollInProgress;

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
    /// 收缩态只画贴边细线滑块（宽 3）；展开态滑块宽 8 内缩 2，圆角取 WinUI 的 3。
    /// </summary>
    private sealed class ScrollbarDrawNode(ScrollbarNode owner) : DrawModifierNode
    {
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
            var radius = CornerRadius.All(3);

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
                // 展开滑块宽 6（两侧各留 3px，WinUI 模板 StrokeThickness 6 的净视觉宽），收缩为贴边 2px 细线。
                var expandedCross = Math.Max(0, crossSize - 6);
                var thumbCross = ContractedThumbWidth + (expandedCross - ContractedThumbWidth) * fraction;
                var contractedPos = crossSize - 1 - ContractedThumbWidth;
                var crossPos = contractedPos + (3 - contractedPos) * fraction;
                var thumbRect = vertical
                    ? new Rect(bounds.X + crossPos, bounds.Y + start, thumbCross, length)
                    : new Rect(bounds.X + start, bounds.Y + crossPos, length, thumbCross);
                scope.Fill(
                    thumbRect,
                    CornerRadius.All(Math.Min(3.0, thumbCross / 2)),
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
            var radius = CornerRadius.All(3);

            if (owner._pressedButton == button)
                scope.Fill(rect, radius, WithOpacity(theme.ControlStrongFillColorDefault, fraction));
            else if (owner._hoverButton == button)
                scope.Fill(rect, radius, WithOpacity(theme.SubtleFillColorSecondary, fraction));

            var disabled = button == 0 ? owner.State.Offset <= 0f : owner.State.Offset >= owner.State.MaxValue;
            var arrow = disabled ? theme.ControlStrongFillColorDisabled
                : owner._hoverButton == button || owner._pressedButton == button
                    ? theme.TextFillColorSecondary
                    : theme.ControlStrongFillColorDefault;
            var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            // 填充折线箭头（8px 字形近似）：竖向起始端朝上/末端朝下，横向起始端朝左/末端朝右。
            if (vertical)
            {
                scope.FillChevron(center, up: button == 0, WithOpacity(arrow, fraction), size: 7);
            }
            else
            {
                // 横向无现成朝向：旋转语义用点路径手动镜像（FillChevron 仅上下，横向按左右方向构造）。
                var dir = button == 0 ? -1 : 1;
                var halfWidth = 2.0;
                var halfHeight = 3.5;
                var path = new PathNode[]
                {
                    new PathNode.MoveTo(center.X - dir * halfHeight, center.Y - halfWidth),
                    new PathNode.LineTo(center.X + dir * halfHeight, center.Y),
                    new PathNode.LineTo(center.X - dir * halfHeight, center.Y + halfWidth),
                    new PathNode.LineTo(center.X - dir * (halfHeight - 1.4), center.Y + halfWidth - 1.2),
                    new PathNode.LineTo(center.X + dir * (halfHeight - 2.2), center.Y),
                    new PathNode.LineTo(center.X - dir * (halfHeight - 1.4), center.Y - halfWidth + 1.2),
                    PathNode.Close.Instance,
                };
                scope.FillPath(path, WithOpacity(arrow, fraction));
            }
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
