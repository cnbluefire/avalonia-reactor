using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// ComboBox 专属内部桥接（不公开）：选择头元素上的内部修饰器节点找到同元素上的
/// <see cref="PopupAnchorModifierNode"/>，把共享 <see cref="PopupState"/> 交回组件侧持有者，
/// 并置位内部开关（打开居中焦）。组件侧据此登记待落焦索引（打字跳转跨窗寻址）。
/// 时序约定：桥接描述符必须排在 PopupAnchorElement 之前、且恒不等（每次链重建都走 Update）——
/// 链重建循环中描述符按序 Update，桥接先行在锚的 IsOpen 更新前解析状态并置位开关；
/// 挂载当趟旧链为空解析不到属预期，开关在首次打开前的任意一趟更新即就位。
/// </summary>
internal sealed class ComboBoxPopupBridge
{
    internal ComboBoxPopupModifierNode? Node;

    /// <summary>共享浮层状态（节点挂载后可达；未挂载时为 null）。</summary>
    internal PopupState? State => Node?.ResolveState();

    /// <summary>登记待落焦数据索引（下一趟内容根量测物化到该项时落焦；状态未达时无操作）。</summary>
    internal void SetPendingFocus(int index)
    {
        if (State is { } state)
            state.PendingFocusIndex = index;
    }
}

/// <summary>
/// ComboBox 内部桥接修饰器节点：只做“找到同宿主浮层修饰器并回填共享状态”一件事，
/// 不参与量测/绘制/命中；必须排在 <see cref="PopupAnchorElement"/> 之前（见桥接类时序约定）。
/// </summary>
internal sealed class ComboBoxPopupModifierNode : ModifierNode
{
    private readonly ComboBoxPopupBridge _bridge;
    private PopupState? _state;

    internal ComboBoxPopupModifierNode(ComboBoxPopupBridge bridge)
    {
        _bridge = bridge;
        bridge.Node = this;
    }

    protected override void OnAttach() => ResolveState();

    /// <summary>解析（并缓存）同宿主浮层修饰器的共享状态；找到时置位打开居中焦。</summary>
    internal PopupState? ResolveState()
    {
        if (_state is not null)
            return _state;

        if (Host?.Modifiers.Find<PopupAnchorModifierNode>() is { } anchor)
        {
            _state = anchor.State;
            _state.FocusCenterItemOnOpen = true;
        }

        return _state;
    }
}

/// <summary>ComboBox 内部桥接修饰器描述符（仅供 ComboBox 槽位内部使用，不在公开 fluent 面）。</summary>
internal sealed class ComboBoxPopupModifierElement : ModifierNodeElement<ComboBoxPopupModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    private readonly ComboBoxPopupBridge _bridge;

    internal ComboBoxPopupModifierElement(ComboBoxPopupBridge bridge) => _bridge = bridge;

    protected override ComboBoxPopupModifierNode Create() => new(_bridge);

    protected override void Update(ComboBoxPopupModifierNode node) => node.ResolveState();

    // 恒不等：每次链重建都走 UpdateNode（在锚的 IsOpen 更新之前解析状态，见桥接类时序约定）。
    public override bool Equals(object? obj) => false;

    public override int GetHashCode() => 0;
}

/// <summary>
/// 面板宽度钉位节点（内部）：量测期把内容宽收紧为锚点宿主的排列宽（未排列时回退声明宽），
/// 供虚拟列表横轴填满有界约束时面板不按可用宽长大；与 MatchAnchorWidth 的最小宽同源同值。
/// </summary>
internal sealed class ComboBoxPanelWidthPinNode : LayoutModifierNode
{
    /// <summary>锚未排列时的回退宽（声明宽；描述符更新时写入）。</summary>
    internal double FallbackWidth { get; set; }

    public override MeasureResult Measure(MeasureScope scope, Measurable content, Constraints constraints)
    {
        var anchorWidth = FindAnchorWidth();
        var target = anchorWidth > 0 ? anchorWidth : FallbackWidth;
        var width = double.IsInfinity(constraints.MaxWidth)
            ? Math.Max(target, constraints.MinWidth)
            : Math.Clamp(target, constraints.MinWidth, constraints.MaxWidth);
        var placeable = content.Measure(constraints with { MinWidth = width, MaxWidth = width });
        return scope.Layout(width, placeable.Height, s =>
            s.Arrange(placeable, 0, 0, new Size(s.ParentWidth, placeable.Height)));
    }

    /// <summary>沿宿主父链找内容根，读其锚点宿主的（排列）宽；无配对/未排列时为 0。</summary>
    double FindAnchorWidth()
    {
        for (var node = Host; node is not null; node = node.Parent)
        {
            if (node is PopupNode popup)
                return popup.AnchorModifier?.Host?.Size.Width ?? 0;
        }

        return 0;
    }
}

/// <summary>面板宽度钉位描述符（仅供 ComboBox 槽位内部使用）。</summary>
internal sealed class ComboBoxPanelWidthPinElement : ModifierNodeElement<ComboBoxPanelWidthPinNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    internal ComboBoxPanelWidthPinElement(double fallbackWidth) => FallbackWidth = fallbackWidth;

    internal double FallbackWidth { get; }

    protected override ComboBoxPanelWidthPinNode Create() => new() { FallbackWidth = FallbackWidth };

    protected override void Update(ComboBoxPanelWidthPinNode node) => node.FallbackWidth = FallbackWidth;

    public override bool Equals(object? obj) =>
        obj is ComboBoxPanelWidthPinElement other && other.FallbackWidth.Equals(FallbackWidth);

    public override int GetHashCode() => FallbackWidth.GetHashCode();
}

/// <summary>
/// 可编辑选择头的壳绘制节点（内部）：统一绘制内嵌纯输入字段的边框/底色与聚焦下边框
///（字段查找在首次绘制时缓存，节点引用稳定；纯输入本身无边框，不再需要关闭动作）。
/// </summary>
internal sealed class ComboBoxEditableShellNode : DrawModifierNode
{
    private TextInputNode? _field;

    /// <summary>选择头是否可操作（描述符更新时写入；禁用时底/边取禁用令牌）。</summary>
    internal bool Enabled { get; set; } = true;

    public override void Draw(DrawScope scope, DrawNext next)
    {
        var field = _field ??= FindField(scope.Node);

        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
        // 内嵌 TextBox 模板同 TextControl 状态底：聚焦 InputActive、常态 Default、禁用 Disabled（悬停态无源不可得，常态近似）。
        var focused = field is not null && field.IsFocused;
        scope.Fill(
            bounds,
            radius,
            !Enabled ? theme.ControlFillColorDisabled
                : focused ? theme.ControlFillColorInputActive
                : theme.ControlFillColorDefault);
        scope.Stroke(bounds, radius, theme.ControlStrokeColorDefault, 1);

        next(scope);

        if (Enabled && field is not null && field.IsFocused)
        {
            // 聚焦底边随圆角弧收尾（同 TextField 壳：裁底条描内缩圆角路径）。
            var accentRadius = new CornerRadius(
                Math.Max(0, radius.TopLeft - 1),
                Math.Max(0, radius.TopRight - 1),
                Math.Max(0, radius.BottomRight - 1),
                Math.Max(0, radius.BottomLeft - 1));
            scope.PushClip(new Rect(bounds.X, bounds.Bottom - 2, bounds.Width, 2), CornerRadius.Zero);
            try
            {
                scope.Stroke(bounds.Inflate(Thickness.All(-1)), accentRadius, theme.AccentFillColorDefault, 2);
            }
            finally
            {
                scope.Pop();
            }
        }
    }

    static TextInputNode? FindField(Node node)
    {
        if (node is TextInputNode field)
            return field;

        foreach (var child in node.Children)
        {
            if (FindField(child) is { } found)
                return found;
        }

        return null;
    }
}

/// <summary>可编辑选择头壳描述符（仅供 ComboBox 槽位内部使用）。</summary>
internal sealed class ComboBoxEditableShellElement : ModifierNodeElement<ComboBoxEditableShellNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    internal ComboBoxEditableShellElement(bool enabled) => Enabled = enabled;

    internal bool Enabled { get; }

    protected override ComboBoxEditableShellNode Create() => new() { Enabled = Enabled };

    protected override void Update(ComboBoxEditableShellNode node) => node.Enabled = Enabled;

    public override bool Equals(object? obj) =>
        obj is ComboBoxEditableShellElement other && other.Enabled == Enabled;

    public override int GetHashCode() => Enabled.GetHashCode();
}
