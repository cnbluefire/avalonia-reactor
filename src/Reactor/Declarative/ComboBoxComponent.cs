using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 下拉框参数（对应 WinUI3 <c>ComboBox</c>）：选项集合 + 选中索引（受控，-1 为无选中）+
/// 展开态由组件内部持有（点击选择头切换、外点/Escape 收起）；
/// <see cref="IsEditable"/> 为 true 时选择头内嵌可编辑文本框（贴边下落、放不下翻上，见研究笔记），
/// 否则展开时选中项居中压住选择头中心原地展开（无选中回落首项）。</summary>
public sealed record ComboBoxProps(
    IReadOnlyList<string> Options,
    int SelectedIndex,
    Action<int>? OnSelectedIndexChange,
    bool IsEditable = false,
    string? Text = null,
    Action<string>? OnTextChange = null,
    bool Enabled = true,
    double Width = 200,
    double MaxPopupHeight = double.PositiveInfinity,
    int MaxVisibleItems = 0,
    string? PlaceholderText = null,
    TextStyle Style = default);

/// <summary>
/// 下拉框组件（对应 WinUI3 <c>ComboBox</c>）：选择头为通用元素合成（文本/字段 + 箭头 + 点击/聚焦/键盘件），
/// 浮层经锚点修饰器（<see cref="PopupAnchorElement"/>）直挂选择头，面板内容为虚拟化列表。
/// 只读形态是文本选择头 + 居中对齐的菜单面板，可编辑形态是文本选择头 + 贴边下落的过滤菜单。
/// 内部只持有展开态与虚拟列表状态，选择与文本均受控回写。
/// </summary>
public class ComboBoxComponent : Component<ComboBoxProps>
{
    private static readonly TweenSpec<float> ExitFadeSpec = new(120);

    private readonly LazyListState _lazyState = new();
    private readonly InteractionSource _headerSource = new();
    private readonly Focusable _headerFocusable;
    private readonly ComboBoxPopupBridge _bridge = new();
    private readonly Dictionary<int, ComboBoxItemComponent> _itemComponents = new();

    private readonly Action _toggle;
    private readonly Action _close;
    private readonly Action _handleClosed;

    private SnapshotState<bool>? _expandedState;
    private Action<int>? _setClosedTick;
    private int _closedTickNow;
    private bool _wasExpanded;
    private int _lastKnownFocusIndex = -1;

    private SplitClipState? _splitState;
    private ShadowFadeState? _shadowFade;

    private string _displayTextNow = string.Empty;
    private string _currentText = string.Empty;
    private IReadOnlyList<string> _currentDisplay = Array.Empty<string>();

    private Action<DrawScope>? _headerDraw;
    private Action<DrawScope>? _chevronDraw;
    private Action<DrawScope>? _editableChevronDraw;
    private Func<KeyEvent, KeyEventPass, bool>? _headerKeyHandler;
    private Func<KeyEvent, KeyEventPass, bool>? _panelKeyHandler;
    private Func<KeyEvent, KeyEventPass, bool>? _editableAnchorKeyHandler;
    private Action<string>? _editTextHandler;
    private Action? _submitHandler;

    public ComboBoxComponent()
    {
        _headerFocusable = new Focusable { InteractionSource = _headerSource };
        _toggle = Toggle;
        _close = Close;
        _handleClosed = HandleClosed;
    }

    void Toggle()
    {
        if (_expandedState is { } state)
            state.Value = !state.Value;
    }

    void Close()
    {
        if (_expandedState is { } state)
            state.Value = false;
    }

    void HandleClosed() => _setClosedTick?.Invoke(_closedTickNow + 1);

    void SelectOption(string option)
    {
        var options = Props.Options;
        var index = -1;
        for (var i = 0; i < options.Count; i++)
        {
            if (options[i] == option)
            {
                index = i;
                break;
            }
        }

        if (index >= 0)
            Props.OnSelectedIndexChange?.Invoke(index);

        if (Props.IsEditable)
            Props.OnTextChange?.Invoke(option);

        Close();
    }

    public override Element Render()
    {
        var expandedState = UseSnapshotState(false);
        _expandedState = expandedState;
        var expanded = expandedState.Value;

        var (closedTick, setClosedTick) = UseState(0);
        _closedTickNow = closedTick;
        _setClosedTick = setClosedTick;

        var options = Props.Options;
        // 高度封顶：显式 MaxPopupHeight 优先；MaxVisibleItems>0 时按菜单项最小高 36 折算（面板内滚）；
        // 都未给时用 WinUI MaxDropDownHeight 默认 504（再长也只滚、不无限长高）。
        var maxPopupHeight = double.IsFinite(Props.MaxPopupHeight)
            ? Props.MaxPopupHeight
            : Props.MaxVisibleItems > 0
                ? Props.MaxVisibleItems * 36.0
                : 504.0;
        var style = Props.Style.Equals(default(TextStyle)) ? TextStyle.Default : Props.Style;
        var valid = Props.SelectedIndex >= 0 && Props.SelectedIndex < options.Count;

        int centerIndex;
        IReadOnlyList<string> displayOptions;
        if (Props.IsEditable)
        {
            _currentText = Props.Text ?? (valid ? options[Props.SelectedIndex] : string.Empty);
            _displayTextNow = _currentText;
            var filter = _currentText;
            displayOptions = filter.Length == 0
                ? options
                : FilterOptions(options, filter);
            centerIndex = -1;
        }
        else
        {
            _currentText = string.Empty;
            _displayTextNow = valid ? options[Props.SelectedIndex] : (Props.PlaceholderText ?? string.Empty);
            displayOptions = options;
            // WinUI 非编辑形态无选中时中心项回落首项（研究笔记 :4789）。
            centerIndex = valid ? Props.SelectedIndex : (options.Count > 0 ? 0 : -1);
        }

        _currentDisplay = displayOptions;

        // 真正关闭收尾：浮层退场播完并关窗后经 OnClosed 计数到此，展开态以其为准同步为关。
        UseEffect(() =>
        {
            if (closedTick > 0)
                expandedState.Value = false;
        }, closedTick);

        // 打开沿居中（提交后、量测前）：与窗口内列表同一机制——项锚在首测按当时尺寸知识解析
        //（面板不需在量测尾写偏移；摆放冻结由呈现器持有）。面板高以封顶值为估算（短列表由列表钳制吸收）。
        UseEffect(() =>
        {
            if (expanded && !Props.IsEditable && centerIndex >= 0)
                _lazyState.ScrollToItem(centerIndex, (float)(4 + 18 - maxPopupHeight / 2));
        }, expanded);


        // 打开沿：新建裂开/阴影淡入状态（会话内复用保描述符稳定，与协调器合成路径同沿语义）。
        if (expanded && !_wasExpanded)
        {
            var clock = FrameClock;
            _splitState = !Props.IsEditable && centerIndex >= 0 && displayOptions.Count > 0
                ? new SplitClipState(clock, centerIndex)
                : null;
            _shadowFade = _splitState is not null ? new ShadowFadeState(clock) : null;
            _lastKnownFocusIndex = centerIndex;
            if (Props.IsEditable)
                _lazyState.ScrollToItem(0);
        }

        _wasExpanded = expanded;

        var panel = BuildPanel(displayOptions, centerIndex, style);
        var anchor = new PopupAnchorElement
        {
            Content = panel,
            IsOpen = expanded,
            PlacementMode = FlyoutPlacementMode.Top,
            CenterItemIndex = centerIndex,
            MaxPopupHeight = maxPopupHeight,
            DecorationInsets = PopupShadow.Insets,
            MatchAnchorWidth = true,
            IsLightDismissEnabled = true,
            OnDismissRequest = _close,
            OnClosed = _handleClosed,
        };

        return Props.IsEditable
            ? BuildEditableHeader(anchor, style)
            : BuildReadonlyHeader(anchor, expanded, style);
    }

    static List<string> FilterOptions(IReadOnlyList<string> options, string filter)
    {
        var matches = new List<string>();
        foreach (var option in options)
        {
            if (option.Contains(filter, StringComparison.OrdinalIgnoreCase))
                matches.Add(option);
        }

        return matches;
    }

    Element BuildPanel(IReadOnlyList<string> displayOptions, int centerIndex, TextStyle style)
    {
        var theme = ThemeAmbient.Current;

        // 面板本体：阴影同步在链首（DropShadow 之前改规格 alpha），阴影绘制其次（背景之前、不被本层
        // 圆角裁剪裁边），再次静态圆角裁剪；裂开裁剪窗挂在最外装饰层（见下方 decorated），
        // 背景/边框/阴影与内容一起被裁剪窗揭示（对齐 WinUI SplitOpen 作用于整个 PopupBorder）。
        Modifier panelModifier = _shadowFade is not null
            ? new CustomDrawElement(_shadowFade, _shadowFade.SyncAlpha)
            : Modifier.Empty;
        panelModifier = panelModifier.Then(new DropShadowElement(
            CornerRadius.All(8), PopupShadow.ShadowsFor(theme.Variant == ThemeVariant.Dark)));
        panelModifier = panelModifier
            .Then(new ClipElement(radius: CornerRadius.All(8)))
            .Then(new BackgroundElement(theme.SolidBackgroundFillColorQuarternary))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1));
        if (_splitState is not null)
            panelModifier = panelModifier.Then(
                new TransitionElement(Transition.Exit(Transition.Fade), ExitFadeSpec));

        _panelKeyHandler ??= OnPanelKey;
        var lazy = new LazyListElement
        {
            State = _lazyState,
            ItemCount = () => displayOptions.Count,
            ItemFactory = index => ItemElement(index, displayOptions, style),
            BeyondBoundsItemCount = 4,
        };

        // 面板宽钉在声明宽（与选择头同源）：LazyList 横轴填满有界约束，没有钉宽会按可用宽量测；
        // MatchAnchorWidth 的最小宽经三层 PropagateMinConstraints 抵达钉宽点——拉伸槽位下以排列锚宽为准。
        var pinWidth = Props.Width > 0 ? Props.Width : 200;
        var panelBody = new ContainerElement
        {
            Layout = LayoutKind.Box,
            PropagateMinConstraints = true,
            Modifier = panelModifier,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Column,
                    PropagateMinConstraints = true,
                    // 选择器类面板内边距按模板 ItemsPresenter Margin(0,4)（上下 4、左右 0；
                    // 项外边距由项绘制内缩承担）。虚拟列表直接吃剩余视口高（封顶在 MaxPopupHeight）。
                    Padding = new Thickness(0, 4, 0, 4),
                    Modifier = new KeyHandlerElement(_panelKeyHandler)
                        .Then(new ComboBoxPanelWidthPinElement(pinWidth)),
                    Children = new Element[] { lazy },
                },
            },
        };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            PropagateMinConstraints = true,
            Padding = PopupShadow.Insets,
            Modifier = _splitState is not null
                ? new CustomDrawElement(_splitState, _splitState.SyncClip)
                    .Then(new ClipElement(radius: CornerRadius.All(8 + PopupShadow.Insets.Left)))
                    .Then(new TransitionElement(Transition.Exit(Transition.Fade), ExitFadeSpec))
                : Modifier.Empty,
            Children = new Element[] { panelBody },
        };
    }

    Element ItemElement(int index, IReadOnlyList<string> displayOptions, TextStyle style)
    {
        if (!_itemComponents.TryGetValue(index, out var component))
        {
            component = new ComboBoxItemComponent();
            _itemComponents[index] = component;
        }

        var option = displayOptions[index];
        return new ComponentElement<ComboBoxItemProps>(component, new ComboBoxItemProps(
            () => SelectOption(option),
            Props.Enabled,
            new Element[] { new TextElement { Text = option, Style = style } },
            Selected: !Props.IsEditable && index == Props.SelectedIndex));
    }

    Element BuildReadonlyHeader(PopupAnchorElement anchor, bool expanded, TextStyle style)
    {
        _headerDraw ??= DrawHeader;
        _chevronDraw ??= DrawChevron;
        _headerKeyHandler ??= OnHeaderKey;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, expanded);
        semantics.Set(SemanticsProperties.Text, _displayTextNow);
        semantics.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (_expandedState is { Value: false })
                _expandedState.Value = true;
        }));
        semantics.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (_expandedState is { Value: true })
                _expandedState.Value = false;
        }));

        var chevron = new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new CustomDrawElement(this, _chevronDraw)
                .Then(new SizeElement(12, 12)),
        };
        var spacer = new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var row = new ContainerElement
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Center,
            Children = new Element[]
            {
                new TextElement { Text = _displayTextNow, Style = style },
                spacer,
                chevron,
            },
        };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = new ClickableElement(_toggle) { Enabled = Props.Enabled, InteractionSource = _headerSource }
                .Then(new FocusableElement(existingNode: _headerFocusable))
                .Then(new KeyHandlerElement(_headerKeyHandler))
                .Then(new SemanticsElement(semantics))
                .Then(new ComboBoxPopupModifierElement(_bridge))
                .Then(anchor)
                .Then(new SizeElement(Props.Width > 0 ? Props.Width : 200, null))
                .Then(new MinSizeElement(null, 32))
                .Then(new CustomDrawElement(this, _headerDraw))
                .Then(new PaddingElement(new Thickness(12, 8, 10, 8))),
            Children = new Element[] { row },
        };
    }

    Element BuildEditableHeader(PopupAnchorElement anchor, TextStyle style)
    {
        _editableChevronDraw ??= DrawEditableChevron;
        _editableAnchorKeyHandler ??= OnEditableAnchorKey;
        _editTextHandler ??= OnEditText;
        _submitHandler ??= Submit;

        var expanded = _expandedState?.Value ?? false;
        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.DropDownList);
        semantics.Set(SemanticsProperties.Expanded, expanded);
        semantics.Set(SemanticsProperties.OnExpand, (Action)(() =>
        {
            if (_expandedState is { Value: false })
                _expandedState.Value = true;
        }));
        semantics.Set(SemanticsProperties.OnCollapse, (Action)(() =>
        {
            if (_expandedState is { Value: true })
                _expandedState.Value = false;
        }));

        var field = new TextFieldElement
        {
            Value = _currentText,
            OnValueChange = _editTextHandler,
            Enabled = Props.Enabled,
            Style = style,
            SingleLine = true,
            OnDone = _submitHandler,
        };
        var fieldBox = new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { field },
        };
        var chevron = new ContainerElement
        {
            Layout = LayoutKind.Box,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = new ClickableElement(_toggle) { Enabled = Props.Enabled }
                .Then(new CustomDrawElement(this, _editableChevronDraw))
                .Then(new SizeElement(26, null)),
        };
        var row = new ContainerElement
        {
            Layout = LayoutKind.Row,
            VerticalAlignment = VerticalAlignment.Stretch,
            Children = new Element[] { fieldBox, chevron },
        };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = new KeyHandlerElement(_editableAnchorKeyHandler)
                .Then(new SemanticsElement(semantics))
                .Then(new ComboBoxPopupModifierElement(_bridge))
                .Then(anchor)
                .Then(new SizeElement(Props.Width > 0 ? Props.Width : 200, null))
                .Then(new MinSizeElement(null, 32))
                .Then(new ComboBoxEditableShellElement(Props.Enabled))
                .Then(new PaddingElement(new Thickness(12, 0, 0, 0))),
            Children = new Element[] { row },
        };
    }

    void OnEditText(string text)
    {
        Props.OnTextChange?.Invoke(text);
        if (_expandedState is { } state)
            state.Value = true;
        _lazyState.ScrollToItem(0);
    }

    void Submit()
    {
        if (!Props.Enabled)
            return;

        var filter = _currentText ?? string.Empty;
        string? first = null;
        foreach (var option in Props.Options)
        {
            if (option.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                first = option;
                break;
            }
        }

        SelectOption(first ?? filter);
    }

    /// <summary>
    /// 选择头键盘（Main 趟）：Space/Enter 切换展开；↓ 收起时展开；
    /// 关闭态打字跳转循环到下一个同首字选项并回写选中（不展开）。展开时方向键放行给面板导航。
    /// </summary>
    bool OnHeaderKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            !Props.Enabled)
        {
            return false;
        }

        var expanded = _expandedState?.Value ?? false;
        if (!expanded && !Props.IsEditable &&
            keyEvent.Text is { Length: 1 } typed && !char.IsControl(typed[0]))
        {
            var options = Props.Options;
            if (options.Count == 0)
                return false;

            var current = -1;
            for (var i = 0; i < options.Count; i++)
            {
                if (options[i] == _displayTextNow)
                {
                    current = i;
                    break;
                }
            }

            for (var step = 1; step <= options.Count; step++)
            {
                var index = (current + step) % options.Count;
                if (options[index].StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                {
                    if (index != current)
                        SelectOption(options[index]);

                    return true;
                }
            }

            return false;
        }

        switch (keyEvent.Key)
        {
            case Key.Space:
            case Key.Enter:
                Toggle();
                return true;
            case Key.Down when !expanded:
                if (_expandedState is { } state)
                    state.Value = true;
                return true;
            default:
                return false;
        }
    }

    /// <summary>可编辑选择头键盘（Initial 趟，先于内嵌字段）：↓ 收起时展开（Enter 由字段 OnDone 提交）。</summary>
    bool OnEditableAnchorKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (!Props.Enabled ||
            keyEvent.Type != KeyEventType.KeyDown ||
            pass != KeyEventPass.Initial)
        {
            return false;
        }

        if (keyEvent.Key == Key.Down && !(_expandedState?.Value ?? false))
        {
            if (_expandedState is { } state)
                state.Value = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 打开态打字跳转（面板键盘件，Main 趟）：按选项表数据索引寻址（含未物化项），
    /// 先 ScrollToItem 物化再登记待焦（下一趟量测落焦）。仅只读形态（可编辑时字符进字段）。
    /// </summary>
    bool OnPanelKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (Props.IsEditable ||
            pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            keyEvent.Text is not { Length: 1 } typed ||
            char.IsControl(typed[0]))
        {
            return false;
        }

        var display = _currentDisplay;
        if (display.Count == 0)
            return false;

        var from = _bridge.State?.LastFocusedItemIndex ?? _lastKnownFocusIndex;
        for (var step = 1; step <= display.Count; step++)
        {
            var index = (from + step) % display.Count;
            if (!display[index].StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                continue;

            if (index != from)
            {
                _lazyState.ScrollToItem(index, 4f);
                _bridge.SetPendingFocus(index);
                _lastKnownFocusIndex = index;
            }

            return true;
        }

        return false;
    }

    void DrawHeader(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
        var enabled = Props.Enabled;
        var state = _headerSource.CaptureState(theme, enabled);

        // 折叠态按 WinUI ComboBox（按钮样实底，非 TextBox 输入底）——与旧选择头节点同口径。
        var fill = !enabled ? theme.ControlFillColorDisabled
            : state.Pressed ? theme.SolidBackgroundFillColorSecondary
            : state.Hovered ? theme.SolidBackgroundFillColorTertiary
            : theme.SolidBackgroundFillColorBase;
        scope.Fill(bounds, radius, fill);
        scope.Stroke(
            bounds,
            radius,
            enabled ? theme.ControlStrokeColorDefault : theme.ControlFillColorDisabled,
            1);
        if (enabled && state.Focused)
        {
            scope.Fill(
                new Rect(bounds.X + 1, bounds.Bottom - 3, Math.Max(0, bounds.Width - 2), 2),
                CornerRadius.Zero,
                theme.AccentFillColorDefault);
        }
    }

    void DrawChevron(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        scope.FillGlyph(
            (_expandedState?.Value ?? false) ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
            new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
            Props.Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
    }

    void DrawEditableChevron(DrawScope scope)
    {
        var theme = ThemeAmbient.Current;
        var bounds = scope.SpaceBounds;
        // 点击区为整个 26px 箭头盒；字形中心按旧选择头口径距盒左 6（距右边缘 20）。
        scope.FillGlyph(
            (_expandedState?.Value ?? false) ? IconGlyphs.ChevronUp12 : IconGlyphs.ChevronDown12,
            new Point(bounds.X + 6, bounds.Y + bounds.Height / 2),
            Props.Enabled ? theme.TextFillColorSecondary : theme.TextFillColorDisabled);
    }
}
