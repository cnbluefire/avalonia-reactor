namespace Reactor.Core;

/// <summary>浮层内容在宿主内的摆放角（对应 Compose Popup 的对齐方式）：内容对应角落在宿主对应角 + 偏移处，再钳进宿主范围。</summary>
public enum PopupPlacement
{
    /// <summary>左上角。</summary>
    TopLeft,

    /// <summary>右上角。</summary>
    TopRight,

    /// <summary>左下角。</summary>
    BottomLeft,

    /// <summary>右下角。</summary>
    BottomRight,

    /// <summary>宿主中心。</summary>
    Center,
}

/// <summary>
/// 窗口内浮层节点（对应 Compose 的 <c>Popup</c> 在本框架的适配形态）：占满宿主范围测量、
/// 内容按 <see cref="Placement"/> 与偏移摆放并钳进宿主，自身不向父布局贡献流尺寸（须置于
/// Box 一类叠层宿主的末子节点以获得最高绘制/命中层级；置于普通 Column/Row 会以宿主大小占位）。
/// 无子内容时尺寸为 0、不拦截任何输入（关闭态）。
///
/// 打开期间模态：本节点占满宿主且不与兄弟共享命中，下层内容收不到指针（与 Compose 桌面端
/// Popup 独立顶层层的效果一致）；外点关闭在 Initial 趟拦截并消费（下层不会同时响应这次点击）。
/// 焦点在浮层内容内时 Escape 关闭。浮层须位于未裁剪的祖先之下——被 Clip 祖先包住时内容会被裁（同 Compose 语义）。
/// </summary>
public sealed class PopupNode : Node
{
    private Rect _contentBounds;

    public PopupNode() : base(NodeKind.Custom)
    {
        var watcher = new PopupPointerInputNode(this);
        Modifiers.AddPinned(watcher);
        Modifiers.AddPinned(new PopupKeyInputNode(this));
    }

    /// <summary>内容摆放角（默认左上）。</summary>
    public PopupPlacement Placement { get; set; } = PopupPlacement.TopLeft;

    /// <summary>摆放偏移（像素，在对应角基础上附加）。</summary>
    public double OffsetX { get; set; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY { get; set; }

    /// <summary>点击内容外是否请求关闭（默认是）；为 false 时外点只被拦截、不关闭。</summary>
    public bool DismissOnOutsideClick { get; set; } = true;

    /// <summary>请求关闭回调（外点/Escape 时调用，通常由声明层翻转打开状态）。</summary>
    public Action? OnDismissRequest { get; set; }

    /// <summary>当前是否有内容（打开态）。</summary>
    internal bool HasContent => Children.Count > 0;

    /// <summary>内容在本地坐标的范围（测量时算出，供外点判定）。</summary>
    internal Rect ContentBounds => _contentBounds;

    internal void RequestDismiss() => OnDismissRequest?.Invoke();

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        if (Children.Count == 0)
        {
            var closed = constraints.Constrain(Size.Zero);
            return scope.Layout(closed.Width, closed.Height, _ => { });
        }

        if (Children.Count != 1)
        {
            throw new InvalidOperationException(
                $"PopupNode 需要至多一个子节点（当前 {Children.Count} 个）。");
        }

        var placeable = scope.Measure(
            Children[0],
            Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
        var contentW = placeable.MeasuredSize.Width;
        var contentH = placeable.MeasuredSize.Height;

        var hasBoundedWidth = !double.IsInfinity(constraints.MaxWidth);
        var hasBoundedHeight = !double.IsInfinity(constraints.MaxHeight);
        var hostW = hasBoundedWidth ? constraints.MaxWidth : contentW;
        var hostH = hasBoundedHeight ? constraints.MaxHeight : contentH;

        var x = Placement switch
        {
            PopupPlacement.TopRight or PopupPlacement.BottomRight => hostW - contentW + OffsetX,
            PopupPlacement.Center => (hostW - contentW) / 2 + OffsetX,
            _ => OffsetX,
        };
        var y = Placement switch
        {
            PopupPlacement.BottomLeft or PopupPlacement.BottomRight => hostH - contentH + OffsetY,
            PopupPlacement.Center => (hostH - contentH) / 2 + OffsetY,
            _ => OffsetY,
        };

        // 钳进宿主（宿主无界时没有可钳范围，按偏移原样落位）。
        if (hasBoundedWidth)
            x = Math.Clamp(x, 0, Math.Max(0, hostW - contentW));
        if (hasBoundedHeight)
            y = Math.Clamp(y, 0, Math.Max(0, hostH - contentH));

        _contentBounds = new Rect(x, y, contentW, contentH);

        var size = constraints.Constrain(new Size(hostW, hostH));
        return scope.Layout(size.Width, size.Height, s => s.Place(placeable, x, y));
    }

    /// <summary>外点监听：Initial 趟观察按下事件，落在内容外且允许关闭时请求关闭并消费事件。</summary>
    private sealed class PopupPointerInputNode(PopupNode popup) : PointerInputModifierNode
    {
        public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Initial || pointerEvent.Type != PointerEventType.Press)
                return;

            if (!popup.HasContent || !popup.DismissOnOutsideClick)
                return;

            var change = pointerEvent.Changes.Count > 0 ? pointerEvent.Changes[0] : null;
            if (change is null)
                return;

            if (!popup.ContentBounds.Contains(change.Position))
            {
                popup.RequestDismiss();
                change.Consume();
            }
        }
    }

    /// <summary>Escape 关闭：焦点位于浮层内时，键盘 Main 趟回到浮层节点时拦截 Escape。</summary>
    private sealed class PopupKeyInputNode(PopupNode popup) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main ||
                keyEvent is not { Type: KeyEventType.KeyDown, Key: Key.Escape } ||
                !popup.HasContent)
            {
                return false;
            }

            popup.RequestDismiss();
            return true;
        }
    }
}
