using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 滚动条节点（对应 Compose Desktop 的 `VerticalScrollbar`/`HorizontalScrollbar`，样式取 WinUI ScrollBar）：
/// 与滚动容器并排放置、共享同一份 <see cref="ScrollState"/>（适配器模式同 Compose 的 ScrollbarAdapter），
/// 布局约定：滚动条的轴向长度等于容器视口长度（同高/同宽），滑块几何据此换算：
/// 总量 = 轴长 + MaxValue，滑块长 = max(30, 轴长²/总量)，滑块起点 = 偏移/总量×轴长。
/// 交互：拖滑块按比例改偏移（无飞行尾巴）、点轨道向该方向翻一页（动画补间）、悬停高亮。
/// 滚轮事件不在此消费（穿过落到下方容器）。默认尺寸/配色取 WinUI ScrollBar 主题资源：
/// 轴宽 12、滑块最小长 30、圆角 3、轨道半透明、滑块中灰（ControlStrongFillColorDefault 近似）。
/// </summary>
public sealed class ScrollbarNode : Node
{
    private const double DefaultThickness = 12;
    private const double MinThumbLength = 30;
    private const double ThumbInset = 2;

    private static readonly Color DefaultThumbColor = Color.FromRgb(0x9E, 0x9E, 0x9E);
    private static readonly Color HoverThumbColor = Color.FromRgb(0xC4, 0xC4, 0xC4);
    private static readonly Color DefaultTrackColor = Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF);

    private static readonly TweenSpec<float> PageTween = new(200, easing: EasingFunctions.EaseOut);

    private readonly MonotonicFrameClock? _clock;

    public ScrollbarNode(
        ScrollState state,
        ScrollOrientation orientation = ScrollOrientation.Vertical,
        MonotonicFrameClock? clock = null,
        double thickness = DefaultThickness,
        Color? thumbColor = null,
        Color? trackColor = null)
        : base(NodeKind.Custom)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        Orientation = orientation;
        _clock = clock;
        Thickness = thickness > 0 ? thickness : DefaultThickness;
        ThumbColor = thumbColor ?? DefaultThumbColor;
        TrackColor = trackColor ?? DefaultTrackColor;

        Modifiers.AddPinned(new ScrollbarDrawNode(this));
        Modifiers.AddPinned(new ScrollbarPointerNode(this));
    }

    public ScrollState State { get; internal set; }

    public ScrollOrientation Orientation { get; internal set; }

    internal double Thickness { get; private set; }

    internal Color ThumbColor { get; private set; }

    internal Color TrackColor { get; private set; }

    internal bool Hovered { get; private set; }

    /// <summary>滑块几何（沿滚动轴的起点与长度）。无可滚量时滑块铺满轨道。</summary>
    internal (double Start, double Length) GetThumbGeometry(double axisLength)
    {
        if (axisLength <= 0)
            return (0, 0);

        var max = State.MaxValue;
        if (max <= 0f)
            return (0, axisLength);

        var total = axisLength + max;
        var length = Math.Min(axisLength, Math.Max(MinThumbLength, axisLength * axisLength / total));
        var start = Math.Clamp(axisLength * (State.Offset / total), 0, axisLength - length);
        return (start, length);
    }

    /// <summary>声明层更新配置时调用：换状态/朝向/尺寸/配色。</summary>
    internal void ApplyConfig(
        ScrollState state,
        ScrollOrientation orientation,
        double thickness,
        Color? thumbColor,
        Color? trackColor)
    {
        ArgumentNullException.ThrowIfNull(state);
        var changed = !ReferenceEquals(State, state) || Orientation != orientation;
        State = state;
        Orientation = orientation;
        Thickness = thickness > 0 ? thickness : DefaultThickness;
        ThumbColor = thumbColor ?? DefaultThumbColor;
        TrackColor = trackColor ?? DefaultTrackColor;
        if (changed)
            InvalidateMeasure();
        InvalidateDraw();
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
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
        InvalidateDraw();
    }

    internal Color EffectiveThumbColor => Hovered ? HoverThumbColor : ThumbColor;

    /// <summary>滑块绘制（钉住的 DrawModifierNode）：先轨道后滑块，圆角取 WinUI 的 3。</summary>
    private sealed class ScrollbarDrawNode(ScrollbarNode owner) : DrawModifierNode
    {
        public override void Draw(DrawScope scope, DrawNext next)
        {
            var bounds = scope.SpaceBounds;
            var vertical = owner.Orientation == ScrollOrientation.Vertical;
            var axisLength = vertical ? bounds.Height : bounds.Width;
            var (start, length) = owner.GetThumbGeometry(axisLength);
            var radius = CornerRadius.All(3);

            scope.Fill(bounds, radius, owner.TrackColor);

            var thumbCross = Math.Max(0, (vertical ? bounds.Width : bounds.Height) - ThumbInset * 2);
            var thumbRect = vertical
                ? new Rect(bounds.X + ThumbInset, bounds.Y + start, thumbCross, length)
                : new Rect(bounds.X + start, bounds.Y + ThumbInset, length, thumbCross);
            scope.Fill(thumbRect, radius, owner.EffectiveThumbColor);

            next(scope);
        }
    }

    /// <summary>
    /// 滚动条指针输入：滑块拖动（按 总量/轴长 比例换算像素位移）与轨道翻页；
    /// 按下即停掉状态上的在途动画（飞行/滚轮补间由手指接管）。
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
                    break;

                case PointerEventType.Exit:
                    owner.SetHovered(false);
                    break;

                case PointerEventType.Press:
                {
                    if (change.IsConsumed)
                        break;

                    owner.State.Animatable.Stop();
                    var (thumbStart, thumbLength) = owner.GetThumbGeometry(axisLength);
                    if (axisPos >= thumbStart && axisPos <= thumbStart + thumbLength)
                    {
                        _draggingThumb = true;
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
                    if (!_draggingThumb || change.Id != _trackedId)
                        break;

                    var delta = axisPos - _lastAxisPos;
                    _lastAxisPos = axisPos;

                    var total = axisLength + owner.State.MaxValue;
                    if (axisLength > 0 && total > 0)
                        owner.State.ScrollBy((float)(delta * total / axisLength));

                    change.Consume();
                    break;
                }

                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    _draggingThumb = false;
                    break;
            }
        }

        public override void OnCancelPointerInput() => _draggingThumb = false;
    }
}
