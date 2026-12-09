using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 标签页节点（对应 Compose Material3 <c>Tab</c>）：受控 <see cref="Selected"/>（由行状态持有）、
/// 点击或焦点后 Space/Enter 触发 <see cref="OnClick"/>；内容子节点居中（内边距 16×12），
/// 选中时底部 accent 指示条，聚焦时描边；语义角色 Tab + Selected，经 SelectableGroup 组成选择组。
/// </summary>
public sealed class TabNode : Node
{
    private const double PaddingX = 16;
    private const double PaddingY = 12;
    private const double IndicatorHeight = 3;

    private static readonly Color Accent = Color.FromRgb(0x00, 0x78, 0xD4);

    private readonly Clickable _clickable = new();
    private readonly Focusable _focusable = new();
    private readonly Semantics _semantics = new();

    private bool _selected;
    private bool _enabled = true;

    public TabNode(bool selected = false, Action? onClick = null, bool enabled = true)
        : base(NodeKind.Custom)
    {
        _selected = selected;
        OnClick = onClick;
        _enabled = enabled;

        _clickable.Enabled = enabled;
        _clickable.OnClick = Activate;
        _semantics.Role = SemanticsRole.Tab;
        _semantics.Configuration.Set(SemanticsProperties.Selected, selected);
        _focusable.FocusStateChanged += _ => InvalidateDraw();

        Modifiers.AddPinned(_clickable);
        Modifiers.AddPinned(_focusable);
        Modifiers.AddPinned(new TabKeyNode(this));
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>是否被选中（受控：由外部赋值，语义与指示条同步）。</summary>
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;

            _selected = value;
            _semantics.Configuration.Set(SemanticsProperties.Selected, value);
            InvalidateDraw();
        }
    }

    /// <summary>激活回调（点击/键盘触发；调用方据此切换选中行与面板）。</summary>
    public Action? OnClick { get; set; }

    /// <summary>是否可操作（禁用时不响应并灰显指示条）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            _enabled = value;
            _clickable.Enabled = value;
            InvalidateDraw();
        }
    }

    internal void Activate()
    {
        if (!_enabled)
            return;

        OnClick?.Invoke();
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var contentConstraints = constraints.Deflate(new Thickness(PaddingX, PaddingY, PaddingX, PaddingY));
        var placeables = new List<Placeable>(Children.Count);
        double maxWidth = 0;
        double maxHeight = 0;
        foreach (var child in Children)
        {
            var placeable = scope.Measure(child, contentConstraints);
            placeables.Add(placeable);
            maxWidth = Math.Max(maxWidth, placeable.Width);
            maxHeight = Math.Max(maxHeight, placeable.Height);
        }

        var size = constraints.Constrain(new Size(maxWidth + PaddingX * 2, maxHeight + PaddingY * 2));
        return scope.Layout(size.Width, size.Height, s =>
        {
            foreach (var placeable in placeables)
            {
                s.Place(
                    placeable,
                    (size.Width - placeable.Width) / 2,
                    (size.Height - placeable.Height) / 2);
            }
        });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;

        if (_selected)
        {
            var color = _enabled
                ? Accent
                : Color.FromArgb((byte)(Accent.A * 0.45), Accent.R, Accent.G, Accent.B);
            scope.Fill(
                new Rect(bounds.X, bounds.Bottom - IndicatorHeight, bounds.Width, IndicatorHeight),
                CornerRadius.All(IndicatorHeight / 2),
                color);
        }

        if (_focusable.IsFocused)
        {
            scope.Stroke(bounds, CornerRadius.All(4), Accent, 2);
        }
    }

    /// <summary>键盘激活节点：焦点后 Space/Enter 触发 OnClick。</summary>
    private sealed class TabKeyNode(TabNode owner) : KeyInputModifierNode
    {
        public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (pass != KeyEventPass.Main ||
                keyEvent.Type != KeyEventType.KeyDown ||
                keyEvent.Key is not (Key.Space or Key.Enter) ||
                !owner.Enabled)
            {
                return false;
            }

            owner.Activate();
            return true;
        }
    }
}

/// <summary>
/// 标签行节点（对应 Compose Material3 <c>TabRow</c>）：行排标签并标记 SelectableGroup，
/// 使子标签在语义/UIA 上组成单选组；指示条由各 Tab 自绘（无行级滑动指示动画）。
/// </summary>
public sealed class TabRowNode : Node
{
    private readonly Semantics _semantics = new() { SelectableGroup = true };
    private double _spacing;

    public TabRowNode(double spacing = 0)
        : base(NodeKind.Custom)
    {
        _spacing = spacing;
        MeasurePolicy = new RowLayout(spacing);
        Modifiers.AddPinned(_semantics);
    }

    /// <summary>标签间距。</summary>
    public double Spacing
    {
        get => _spacing;
        set
        {
            if (_spacing == value)
                return;

            _spacing = value;
            MeasurePolicy = new RowLayout(value);
            InvalidateMeasure();
        }
    }
}
