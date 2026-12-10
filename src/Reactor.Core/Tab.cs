using System;

namespace Reactor.Core;

/// <summary>
/// 标签绘制修饰符（对应 WinUI3 <c>SelectorBarItem</c>/<c>TabViewItem</c>）：持有选中/启用态与
/// 悬停/按下自跟踪状态，绘制悬停/按下 Subtle 底色、选中底部 AccentFill 指示条（高 3）与焦点双环。
/// 参数由 <see cref="TabControl"/> 在创建/更新时写入（语义 Selected 由工厂同步到语义节点）。
/// </summary>
internal sealed class TabDrawModifierNode : DrawModifierNode
{
    private const double IndicatorHeight = 3;

    private bool _selected;
    private bool _enabled;

    internal TabDrawModifierNode(bool selected, bool enabled, Action? onClick, Focusable focusable)
    {
        _selected = selected;
        _enabled = enabled;
        OnClick = onClick;
        Focusable = focusable;
        focusable.FocusStateChanged += _ => Host?.InvalidateDraw();
    }

    /// <summary>激活回调（点击/键盘触发；调用方据此切换选中行与面板）。</summary>
    internal Action? OnClick { get; set; }

    /// <summary>同节点钉住的焦点目标（供绘制读焦点态）。</summary>
    internal Focusable Focusable { get; }

    /// <summary>是否被选中（受控：由外部经更新路径赋值，语义与指示条同步）。</summary>
    internal bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;

            _selected = value;
            Host?.InvalidateDraw();
        }
    }

    /// <summary>是否可操作（禁用时不响应并灰显指示条）。</summary>
    internal bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            Host?.InvalidateDraw();
        }
    }

    /// <summary>指针悬停中（观察节点自跟踪写入）。</summary>
    internal bool PointerHovered { get; set; }

    /// <summary>指针按下中（观察节点自跟踪写入）。</summary>
    internal bool PointerPressed { get; set; }

    internal void Activate()
    {
        if (!_enabled)
            return;

        OnClick?.Invoke();
    }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);

        if (_enabled && PointerPressed)
            scope.Fill(bounds, radius, theme.SubtleFillColorTertiary);
        else if (_enabled && PointerHovered)
            scope.Fill(bounds, radius, theme.SubtleFillColorSecondary);

        if (_selected)
        {
            var color = _enabled ? theme.AccentFillColorDefault : theme.AccentFillColorDisabled;
            scope.Fill(
                new Rect(bounds.X, bounds.Bottom - IndicatorHeight, bounds.Width, IndicatorHeight),
                CornerRadius.All(IndicatorHeight / 2),
                color);
        }

        if (Focusable.IsFocused)
        {
            // WinUI 焦点视觉：外层 1px 外框 + 内层 1px 边框。
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }

        next(scope);
    }
}

/// <summary>标签悬停/按下观察节点（Main 趟）：按事件类型自跟踪并写回绘制节点，不消费事件。</summary>
internal sealed class TabObserveModifierNode(TabDrawModifierNode draw) : PointerInputModifierNode
{
    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Main)
            return;

        switch (pointerEvent.Type)
        {
            case PointerEventType.Enter:
                draw.PointerHovered = true;
                break;
            case PointerEventType.Exit:
                draw.PointerHovered = false;
                draw.PointerPressed = false;
                break;
            case PointerEventType.Press:
                draw.PointerPressed = true;
                break;
            case PointerEventType.Release:
            case PointerEventType.Cancel:
                draw.PointerPressed = false;
                break;
            case PointerEventType.Move:
                if (draw.PointerPressed &&
                    !new Rect(0, 0, size.Width, size.Height).Contains(pointerEvent.Position))
                {
                    draw.PointerPressed = false;
                }

                break;
            default:
                return;
        }

        Host?.InvalidateDraw();
    }

    public override void OnCancelPointerInput()
    {
        draw.PointerPressed = false;
        Host?.InvalidateDraw();
    }
}

/// <summary>标签键盘激活节点：焦点后 Space/Enter 触发绘制节点的激活。</summary>
internal sealed class TabKeyModifierNode(TabDrawModifierNode draw) : KeyInputModifierNode
{
    public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            keyEvent.Key is not (Key.Space or Key.Enter) ||
            !draw.Enabled)
        {
            return false;
        }

        draw.Activate();
        return true;
    }
}

/// <summary>
/// 组合式标签组装工厂（供声明层工厂与测试共用同一套接线）：
/// 通用容器节点（Box 居中，种类 Tab）+ 钉住的绘制/Clickable/Focusable/Semantics/键盘/观察节点
/// + 最小高 32 与内边距 16×12 布局节点；语义角色 Tab + Selected 经 SelectableGroup 组成选择组。
/// </summary>
internal static class TabControl
{
    // WinUI SelectorBarItem：Padding 16,12、MinHeight 32。
    private static readonly Thickness TabPadding = new(16, 12, 16, 12);
    private const double TabMinHeight = 32;

    internal static ContainerNode Create(bool selected, Action? onClick, bool enabled)
    {
        var container = new ContainerNode(
            new BoxLayout
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
            NodeKind.Tab);
        var focusable = new Focusable();
        var draw = new TabDrawModifierNode(selected, enabled, onClick, focusable);
        var clickable = new Clickable
        {
            Enabled = enabled,
            OnClick = draw.Activate,
        };
        var semantics = new Semantics { Role = SemanticsRole.Tab };
        semantics.Configuration.Set(SemanticsProperties.Selected, selected);

        container.Modifiers.AddPinned(draw);
        container.Modifiers.AddPinned(clickable);
        container.Modifiers.AddPinned(focusable);
        container.Modifiers.AddPinned(semantics);
        container.Modifiers.AddPinned(new TabKeyModifierNode(draw));
        container.Modifiers.AddPinned(new TabObserveModifierNode(draw));
        container.Modifiers.AddPinned(new MinSizeModifierNode(null, TabMinHeight));
        container.Modifiers.AddPinned(new PaddingModifierNode(TabPadding));
        return container;
    }

    /// <summary>声明层更新路径：把新参数写入同一组钉住节点（选中态同步语义配置）。</summary>
    internal static void Update(ContainerNode container, bool selected, Action? onClick, bool enabled)
    {
        var draw = container.Modifiers.Find<TabDrawModifierNode>()!;
        draw.Selected = selected;
        draw.OnClick = onClick;
        draw.Enabled = enabled;

        var clickable = container.Modifiers.Find<Clickable>()!;
        clickable.Enabled = enabled;

        var semantics = container.Modifiers.Find<Semantics>()!;
        semantics.Configuration.Set(SemanticsProperties.Selected, selected);
    }
}

/// <summary>
/// 组合式标签行组装工厂（对应 WinUI3 <c>SelectorBar</c>）：通用容器（RowLayout 行排，种类 TabRow），
/// 仅钉一个 SelectableGroup 语义节点；指示条由各标签自绘（无行级滑动指示动画）。
/// </summary>
internal static class TabRowControl
{
    internal static ContainerNode Create(double spacing)
    {
        var container = new ContainerNode(new RowLayout(spacing), NodeKind.TabRow);
        container.Modifiers.AddPinned(new Semantics { SelectableGroup = true });
        return container;
    }

    /// <summary>声明层更新路径：更换行排策略并失效量测。</summary>
    internal static void Update(ContainerNode container, double spacing)
    {
        container.MeasurePolicy = new RowLayout(spacing);
        container.InvalidateMeasure();
    }
}
