using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 把某种 Element 翻译成对应的 Node 和默认布局。它是唯一知道
/// “TextElement 对应 TextNode”的地方；不做新旧对比。
/// </summary>
internal sealed class NodeFactory
{
    private readonly AvaloniaTextShaper _textShaper;
    private readonly MonotonicFrameClock? _frameClock;
    private readonly Func<IClipboard?>? _clipboardProvider;
    private readonly ComponentRegistry _components;

    public NodeFactory(
        AvaloniaTextShaper? textShaper = null,
        MonotonicFrameClock? frameClock = null,
        Func<IClipboard?>? clipboardProvider = null,
        ComponentRegistry? components = null)
    {
        _textShaper = textShaper ?? new AvaloniaTextShaper();
        _frameClock = frameClock;
        _clipboardProvider = clipboardProvider;
        _components = components ?? new ComponentRegistry(frameClock, _ => { });
    }

    /// <summary>子组件登记表（协调器读上次渲染产物、引擎按脏记录做子树重渲染时用）。</summary>
    internal ComponentRegistry Components => _components;

    public Node Create(Element element)
    {
        Node node = element switch
        {
            TextElement text => new TextNode(_textShaper, text.Text, text.Style, text.MaxWidth),
            TextFieldElement field => new TextFieldNode(
                _textShaper, field.Value, field.OnValueChange, field.Placeholder, field.Style, _frameClock, field.Enabled, field.SingleLine, field.Password, field.OnDone),
            ImageElement image => new ImageNode(image.Image, image.ContentDescription)
            {
                Stretch = image.Stretch,
                DesiredSize = image.DesiredSize,
            },
            VectorImageElement vector => new VectorImageNode(vector.Image, vector.ContentDescription)
            {
                Stretch = vector.Stretch,
                TintColor = vector.TintColor,
                DesiredSize = vector.DesiredSize,
            },
            SwitchElement sw => ToggleControl.Create(ToggleKind.Switch, sw.Checked, false, sw.Enabled, sw.OnCheckedChange, _frameClock),
            CheckboxElement cb => ToggleControl.Create(ToggleKind.Checkbox, cb.Checked, cb.Indeterminate, cb.Enabled, cb.OnCheckedChange, _frameClock),
            RadioButtonElement radio => ToggleControl.Create(ToggleKind.RadioButton, radio.Selected, false, radio.Enabled, radio.OnSelectedChange, _frameClock),
            SliderElement slider => SliderControl.Create(slider.Value, slider.OnValueChange, slider.Min, slider.Max, slider.Steps, slider.OnValueChangeFinished, slider.Enabled, _frameClock),
            RangeSliderElement range => RangeSliderControl.Create(range.StartValue, range.EndValue, range.OnValueChange, range.Min, range.Max, range.Steps, range.OnValueChangeFinished, range.Enabled, _frameClock),
            LinearProgressElement linear => ProgressControl.Create(ProgressKind.Linear, linear.Progress, _frameClock),
            CircularProgressElement circular => ProgressControl.Create(ProgressKind.Circular, circular.Progress, _frameClock),
            TabElement tab => TabControl.Create(tab.Selected, tab.OnClick, tab.Enabled),
            TabRowElement tabRow => TabRowControl.Create(tabRow.Spacing),
            ButtonElement button => ButtonControl.Create(button.Variant, button.OnClick, button.Enabled, button.IsDefault),
            MenuItemElement item => MenuItemControl.Create(item.OnClick, item.Enabled),
            ExposedDropdownAnchorElement anchor => new ExposedDropdownAnchorNode(_textShaper, anchor.Text, anchor.Expanded, anchor.OnClick, anchor.Enabled, anchor.Width, anchor.Style),
            EditableExposedDropdownAnchorElement editableAnchor => new EditableDropdownAnchorNode(_textShaper, editableAnchor.Value, editableAnchor.OnValueChange, editableAnchor.Expanded, editableAnchor.OnToggleExpand, editableAnchor.Enabled, editableAnchor.Width, editableAnchor.Style, _frameClock) { OnDone = editableAnchor.OnDone },
            EditableExposedDropdownElement editable => new DropdownMenuNode(),
            NumericUpDownElement numeric => new NumericUpDownNode(_textShaper, numeric.Value, numeric.OnValueChange, numeric.Min, numeric.Max, numeric.Step, numeric.Enabled, numeric.Width, numeric.Style, _frameClock),
            DatePickerElement datePicker => new DatePickerNode(),
            TimePickerElement timePicker => new TimePickerNode(),
            TimePickerPanelElement panel => new TimePickerPanelNode(_textShaper, panel.Value, panel.OnValueChange, panel.MinuteStep, panel.Enabled, panel.Style),
            CalendarGridElement calendar => new CalendarGridNode(_textShaper, calendar.SelectedDate, calendar.Today ?? DateOnly.FromDateTime(DateTime.Today), calendar.OnDateSelected, calendar.Enabled, calendar.Style),
            ExposedDropdownElement exposed => new DropdownMenuNode(),
            DropdownMenuElement dropdown => new DropdownMenuNode(),
            ScrollElement scroll => new ScrollNode(scroll.State, scroll.Orientation, _frameClock, scroll.OverscrollEffect, scroll.NestedScrollConnection),
            LazyListElement lazy => new LazyListNode(
                lazy.State,
                new LazyListMaterializer(this, lazy),
                lazy.Orientation,
                lazy.Spacing,
                lazy.BeyondBoundsItemCount,
                _frameClock,
                lazy.OverscrollEffect,
                lazy.NestedScrollConnection,
                lazy.AnimateItems),
            LazyGridElement grid => new LazyGridNode(
                grid.State,
                new LazyGridMaterializer(this, grid),
                grid.Cells,
                grid.Orientation,
                grid.Spacing,
                grid.CrossSpacing,
                grid.BeyondBoundsItemCount,
                _frameClock,
                grid.OverscrollEffect,
                grid.NestedScrollConnection,
                grid.SpanSelector),
            LazyStaggeredGridElement staggered => new LazyStaggeredGridNode(
                staggered.State,
                new LazyStaggeredGridMaterializer(this, staggered),
                staggered.Cells,
                staggered.Orientation,
                staggered.Spacing,
                staggered.CrossSpacing,
                staggered.BeyondBoundsItemCount,
                _frameClock,
                staggered.OverscrollEffect,
                staggered.NestedScrollConnection,
                staggered.SpanSelector),
            PagerElement pager => new PagerNode(
                pager.State,
                new PagerMaterializer(this, pager),
                pager.Orientation,
                pager.PageSize,
                pager.PageSpacing,
                pager.BeyondBoundsPageCount,
                pager.SnapPositionalThreshold,
                pager.SnapDistance,
                _frameClock,
                pager.OverscrollEffect,
                pager.NestedScrollConnection),
            PopupElement popup => CreatePopup(popup),
            ScrollbarElement scrollbar => ScrollbarControl.Create(
                scrollbar.State,
                scrollbar.Orientation,
                _frameClock,
                scrollbar.Thickness,
                scrollbar.ThumbColor,
                scrollbar.TrackColor,
                scrollbar.Visibility),
            ContainerElement container => new ContainerNode(CreateLayout(container)),
            IComponentElementAccess componentElement => CreateComponentWrapper(componentElement),
            _ => throw new NotSupportedException($"Unsupported element type: {element.GetType().Name}"),
        };

        node.Tag = element.Key?.Value;
        // 剪贴板供给在组装尾部按节点类型接线（引擎层是唯一替换点，不再穿构造器）。
        if (node is TextFieldNode directField)
            directField.ClipboardProvider = _clipboardProvider;
        else if (node is EditableDropdownAnchorNode editableAnchorNode)
            editableAnchorNode.Field.ClipboardProvider = _clipboardProvider;
        else if (node is NumericUpDownNode numericNode)
            numericNode.Field.ClipboardProvider = _clipboardProvider;
        node.Modifiers.Set(element.Modifier);
        return node;
    }

    /// <summary>
    /// 组件包装节点：渲染组件一次（产物登记在组件记录里供协调器取用），
    /// 包装本身是单子透传容器（Box 左上对齐、尺寸随子）。
    /// </summary>
    private ContainerNode CreateComponentWrapper(IComponentElementAccess element)
    {
        var record = _components.GetOrCreate(element.ComponentCore);
        _components.RenderComponent(record, element);
        var wrapper = new ContainerNode(new BoxLayout(), NodeKind.Component);
        record.WrapperNode = wrapper;
        return wrapper;
    }

    /// <summary>浮层节点：打开时把内容元素建成唯一子节点（关闭时不建、节点尺寸为 0）；后续开闭由协调器按 ChildrenOf 增删子节点。</summary>
    private PopupNode CreatePopup(PopupElement popup)
    {
        var node = new PopupNode
        {
            Placement = popup.Placement,
            OffsetX = popup.OffsetX,
            OffsetY = popup.OffsetY,
            DismissOnOutsideClick = popup.DismissOnOutsideClick,
            OnDismissRequest = popup.OnDismissRequest,
            FocusTrapping = popup.FocusTrapping,
        };

        if (popup.IsOpen)
        {
            node.Add(Create(popup.Content));
            node.DefaultButton = ResolveDefaultButton(node, popup.DefaultButton);
        }

        return node;
    }

    /// <summary>
    /// 在浮层子树中按已同步的 <see cref="ButtonHandle.IsDefault"/> 找到默认按钮句柄；
    /// 找不到返回 null（调用方未标默认或误配时退化为无默认）。
    /// 不按元素引用比较：每帧 Render 都会新建元素实例，引用在更新路径不可靠。
    /// </summary>
    internal static ButtonHandle? ResolveDefaultButton(Node root, ButtonElement? element)
    {
        if (element is null)
            return null;

        return FindDefaultButton(root);
    }

    static ButtonHandle? FindDefaultButton(Node node)
    {
        if (node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ButtonHandle { IsDefault: true } handle)
            return handle;

        foreach (var child in node.Children)
        {
            if (FindDefaultButton(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// 判断节点类型能否代表元素继续用（仅类型层面）。身份级复用（Key/位置）由协调器按身份路径决定，
    /// 本方法只回答“种类对不对”。
    /// </summary>
    public bool CanReuse(Node node, Element element) =>
        node.Kind == ExpectedKind(element.Kind);

    internal static NodeKind ExpectedKind(ElementKind kind) => kind switch
    {
        ElementKind.Text => NodeKind.Text,
        ElementKind.TextField => NodeKind.Custom,
        ElementKind.Image => NodeKind.Image,
        ElementKind.VectorImage => NodeKind.Image,
        ElementKind.Switch => NodeKind.Toggle,
        ElementKind.Checkbox => NodeKind.Toggle,
        ElementKind.RadioButton => NodeKind.Toggle,
        ElementKind.Slider => NodeKind.Slider,
        ElementKind.RangeSlider => NodeKind.RangeSlider,
        ElementKind.LinearProgress => NodeKind.Progress,
        ElementKind.CircularProgress => NodeKind.Progress,
        ElementKind.Tab => NodeKind.Tab,
        ElementKind.TabRow => NodeKind.TabRow,
        ElementKind.Button => NodeKind.Button,
        ElementKind.DropdownMenu => NodeKind.Custom,
        ElementKind.MenuItem => NodeKind.MenuItem,
        ElementKind.ExposedDropdown => NodeKind.Custom,
        ElementKind.ExposedDropdownAnchor => NodeKind.Custom,
        ElementKind.EditableExposedDropdown => NodeKind.Custom,
        ElementKind.EditableExposedDropdownAnchor => NodeKind.Custom,
        ElementKind.NumericUpDown => NodeKind.Custom,
        ElementKind.DatePicker => NodeKind.Custom,
        ElementKind.CalendarGrid => NodeKind.Custom,
        ElementKind.TimePicker => NodeKind.Custom,
        ElementKind.TimePickerPanel => NodeKind.Custom,
        ElementKind.Scroll => NodeKind.Custom,
        ElementKind.LazyList => NodeKind.Custom,
        ElementKind.Grid => NodeKind.Custom,
        ElementKind.StaggeredGrid => NodeKind.Custom,
        ElementKind.Pager => NodeKind.Custom,
        ElementKind.Popup => NodeKind.Custom,
        ElementKind.Scrollbar => NodeKind.Scrollbar,
        ElementKind.Component => NodeKind.Component,
        _ => NodeKind.Container,
    };

    /// <summary>更新节点上与结构无关的属性。</summary>
    public void Update(Node node, Element element)
    {
        switch (element)
        {
            case TextElement text when node is TextNode textNode:
                textNode.Text = text.Text;
                textNode.Style = text.Style;
                textNode.MaxWidth = text.MaxWidth;
                break;

            case ContainerElement container when node is ContainerNode containerNode:
                containerNode.MeasurePolicy = CreateLayout(container);
                containerNode.InvalidateMeasure();
                break;

            case TextFieldElement field when node is TextFieldNode fieldNode:
                fieldNode.Value = field.Value;
                fieldNode.Placeholder = field.Placeholder;
                fieldNode.Style = field.Style;
                fieldNode.Enabled = field.Enabled;
                fieldNode.SingleLine = field.SingleLine;
                fieldNode.Password = field.Password;
                fieldNode.OnDone = field.OnDone;
                fieldNode.OnValueChange = field.OnValueChange;
                break;

            case ImageElement image when node is ImageNode imageNode:
                imageNode.Image = image.Image;
                imageNode.Stretch = image.Stretch;
                imageNode.DesiredSize = image.DesiredSize;
                imageNode.SetContentDescription(image.ContentDescription);
                break;

            case VectorImageElement vector when node is VectorImageNode vectorNode:
                vectorNode.Image = vector.Image;
                vectorNode.Stretch = vector.Stretch;
                vectorNode.TintColor = vector.TintColor;
                vectorNode.DesiredSize = vector.DesiredSize;
                vectorNode.SetContentDescription(vector.ContentDescription);
                break;

            case SwitchElement sw when node is ContainerNode toggle
                && toggle.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ToggleState:
                ToggleControl.Update(toggle, ToggleKind.Switch, sw.Checked, false, sw.Enabled, sw.OnCheckedChange);
                break;

            case CheckboxElement cb when node is ContainerNode toggle
                && toggle.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ToggleState:
                ToggleControl.Update(toggle, ToggleKind.Checkbox, cb.Checked, cb.Indeterminate, cb.Enabled, cb.OnCheckedChange);
                break;

            case RadioButtonElement radio when node is ContainerNode toggle
                && toggle.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ToggleState:
                ToggleControl.Update(toggle, ToggleKind.RadioButton, radio.Selected, false, radio.Enabled, radio.OnSelectedChange);
                break;

            case SliderElement slider when node is ContainerNode sliderContainer &&
                sliderContainer.Modifiers.Find<CustomDrawModifierNode>()?.Holder is SliderState:
                SliderControl.Update(sliderContainer, slider.Value, slider.OnValueChange, slider.Min, slider.Max, slider.Steps, slider.OnValueChangeFinished, slider.Enabled);
                break;

            case RangeSliderElement range when node is ContainerNode rangeContainer &&
                rangeContainer.Modifiers.Find<CustomDrawModifierNode>()?.Holder is RangeSliderState:
                RangeSliderControl.Update(rangeContainer, range.StartValue, range.EndValue, range.OnValueChange, range.Min, range.Max, range.Steps, range.OnValueChangeFinished, range.Enabled);
                break;

            case LinearProgressElement linear when node is ContainerNode linearContainer &&
                linearContainer.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ProgressState { Kind: ProgressKind.Linear }:
                ProgressControl.Update(linearContainer, linear.Progress);
                break;

            case CircularProgressElement circular when node is ContainerNode circularContainer &&
                circularContainer.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ProgressState { Kind: ProgressKind.Circular }:
                ProgressControl.Update(circularContainer, circular.Progress);
                break;

            case TabElement tab when node is ContainerNode tabContainer &&
                tabContainer.Modifiers.Find<KeyActivateModifierNode>()?.Holder is TabState:
                TabControl.Update(tabContainer, tab.Selected, tab.OnClick, tab.Enabled);
                break;

            case TabRowElement tabRow when node is ContainerNode tabRowContainer &&
                tabRowContainer.Modifiers.Find<Semantics>() is { SelectableGroup: true }:
                TabRowControl.Update(tabRowContainer, tabRow.Spacing);
                break;

            case ButtonElement button when node is ContainerNode buttonContainer &&
                buttonContainer.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ButtonHandle:
                ButtonControl.Update(buttonContainer, button.Variant, button.OnClick, button.Enabled, button.IsDefault);
                break;

            case MenuItemElement item when node is ContainerNode itemContainer &&
                itemContainer.Modifiers.Find<KeyActivateModifierNode>()?.Holder is MenuItemState:
                MenuItemControl.Update(itemContainer, item.OnClick, item.Enabled);
                break;

            case DropdownMenuElement:
                // 无标量属性：展开与否经 ChildrenOf 合成的 PopupElement 子元素驱动。
                break;

            case ExposedDropdownAnchorElement anchor when node is ExposedDropdownAnchorNode anchorNode:
                anchorNode.Text = anchor.Text;
                anchorNode.Expanded = anchor.Expanded;
                anchorNode.OnToggleExpand = anchor.OnClick;
                anchorNode.Enabled = anchor.Enabled;
                anchorNode.DesiredWidth = anchor.Width;
                anchorNode.Style = anchor.Style;
                anchorNode.InvalidateMeasure();
                break;

            case ExposedDropdownElement:
                // 无标量属性：同 DropdownMenu，经 ChildrenOf 合成驱动。
                break;

            case EditableExposedDropdownAnchorElement editableAnchor when node is EditableDropdownAnchorNode anchorNode:
                anchorNode.Value = editableAnchor.Value;
                anchorNode.OnValueChange = editableAnchor.OnValueChange;
                anchorNode.Expanded = editableAnchor.Expanded;
                anchorNode.OnToggleExpand = editableAnchor.OnToggleExpand;
                anchorNode.OnDone = editableAnchor.OnDone;
                anchorNode.Enabled = editableAnchor.Enabled;
                anchorNode.DesiredWidth = editableAnchor.Width;
                anchorNode.Style = editableAnchor.Style;
                break;

            case EditableExposedDropdownElement:
                // 无标量属性：同 DropdownMenu，经 ChildrenOf 合成驱动。
                break;

            case NumericUpDownElement numeric when node is NumericUpDownNode numericNode:
                numericNode.Min = numeric.Min;
                numericNode.Max = numeric.Max;
                numericNode.Step = numeric.Step;
                numericNode.OnValueChange = numeric.OnValueChange;
                numericNode.Enabled = numeric.Enabled;
                numericNode.DesiredWidth = numeric.Width;
                numericNode.Style = numeric.Style;
                numericNode.Value = numeric.Value;
                break;

            case DatePickerElement:
                // 无标量属性：同 DropdownMenu，经 ChildrenOf 合成驱动。
                break;

            case CalendarGridElement calendar when node is CalendarGridNode calendarNode:
                calendarNode.SelectedDate = calendar.SelectedDate;
                calendarNode.Today = calendar.Today ?? DateOnly.FromDateTime(DateTime.Today);
                calendarNode.OnDateSelected = calendar.OnDateSelected;
                calendarNode.Enabled = calendar.Enabled;
                calendarNode.Style = calendar.Style;
                calendarNode.InvalidateMeasure();
                break;

            case TimePickerElement:
                // 无标量属性：同 DropdownMenu，经 ChildrenOf 合成驱动。
                break;

            case TimePickerPanelElement panel when node is TimePickerPanelNode panelNode:
                panelNode.MinuteStep = panel.MinuteStep;
                panelNode.OnValueChange = panel.OnValueChange;
                panelNode.Enabled = panel.Enabled;
                panelNode.Style = panel.Style;
                panelNode.Value = panel.Value;
                break;

            case ScrollElement scroll when node is ScrollNode scrollNode:
                if (!ReferenceEquals(scrollNode.State, scroll.State) || scrollNode.Orientation != scroll.Orientation)
                {
                    scrollNode.State = scroll.State;
                    scrollNode.Orientation = scroll.Orientation;
                    scrollNode.InvalidateMeasure();
                }

                if (scroll.OverscrollEffect is not null &&
                    !ReferenceEquals(scrollNode.Behavior.OverscrollEffect, scroll.OverscrollEffect))
                {
                    scrollNode.Behavior.OverscrollEffect = scroll.OverscrollEffect;
                    scrollNode.InvalidateMeasure();
                }

                if (!ReferenceEquals(scrollNode.Behavior.Connection, scroll.NestedScrollConnection))
                {
                    scrollNode.Behavior.Connection = scroll.NestedScrollConnection;
                    scrollNode.InvalidateMeasure();
                }

                break;

            case LazyListElement lazy when node is LazyListNode lazyNode:
                lazyNode.ApplyConfig(
                    lazy.State,
                    lazy.Orientation,
                    lazy.Spacing,
                    lazy.BeyondBoundsItemCount,
                    new LazyListMaterializer(this, lazy),
                    lazy.OverscrollEffect,
                    lazy.NestedScrollConnection,
                    lazy.AnimateItems);
                break;

            case LazyGridElement grid when node is LazyGridNode gridNode:
                gridNode.ApplyConfig(
                    grid.State,
                    grid.Cells,
                    grid.Orientation,
                    grid.Spacing,
                    grid.CrossSpacing,
                    grid.BeyondBoundsItemCount,
                    new LazyGridMaterializer(this, grid),
                    grid.OverscrollEffect,
                    grid.NestedScrollConnection,
                    grid.SpanSelector);
                break;

            case LazyStaggeredGridElement staggered when node is LazyStaggeredGridNode staggeredNode:
                staggeredNode.ApplyConfig(
                    staggered.State,
                    staggered.Cells,
                    staggered.Orientation,
                    staggered.Spacing,
                    staggered.CrossSpacing,
                    staggered.BeyondBoundsItemCount,
                    new LazyStaggeredGridMaterializer(this, staggered),
                    staggered.OverscrollEffect,
                    staggered.NestedScrollConnection,
                    staggered.SpanSelector);
                break;

            case PagerElement pager when node is PagerNode pagerNode:
                pagerNode.ApplyConfig(
                    pager.State,
                    pager.Orientation,
                    pager.PageSize,
                    pager.PageSpacing,
                    pager.BeyondBoundsPageCount,
                    pager.SnapPositionalThreshold,
                    pager.SnapDistance,
                    new PagerMaterializer(this, pager),
                    pager.OverscrollEffect,
                    pager.NestedScrollConnection);
                break;

            case PopupElement popup when node is PopupNode popupNode:
                popupNode.Placement = popup.Placement;
                popupNode.OffsetX = popup.OffsetX;
                popupNode.OffsetY = popup.OffsetY;
                popupNode.DismissOnOutsideClick = popup.DismissOnOutsideClick;
                popupNode.OnDismissRequest = popup.OnDismissRequest;
                popupNode.FocusTrapping = popup.FocusTrapping;
                popupNode.DefaultButton = ResolveDefaultButton(popupNode, popup.DefaultButton);
                popupNode.InvalidateMeasure();
                break;

            case ScrollbarElement scrollbar when node is ContainerNode scrollbarContainer &&
                scrollbarContainer.Modifiers.Find<CustomDrawModifierNode>()?.Holder is ScrollbarState:
                ScrollbarControl.ApplyConfig(
                    scrollbarContainer,
                    scrollbar.State,
                    scrollbar.Orientation,
                    scrollbar.Thickness,
                    scrollbar.ThumbColor,
                    scrollbar.TrackColor,
                    scrollbar.Visibility);
                break;

            case IComponentElementAccess componentElement when node is ContainerNode componentWrapper:
                var componentRecord = _components.GetOrCreate(componentElement.ComponentCore);
                // 创建流程紧接着就是一次 Update（同一元素对象）：Create 已渲染过，不再重复渲染。
                if (!ReferenceEquals(componentRecord.LastAccess, componentElement))
                    _components.RenderComponent(componentRecord, componentElement);

                componentRecord.WrapperNode = componentWrapper;
                break;

            default:
                throw new InvalidOperationException(
                    $"Cannot update {node.Kind} with {element.GetType().Name}.");
        }

        node.Modifiers.Set(element.Modifier);
    }

    public MeasurePolicy CreateLayout(ContainerElement element)
    {
        MeasurePolicy layout = element.Layout switch
        {
            LayoutKind.Column => new ColumnLayout(element.Spacing),
            LayoutKind.Row => new RowLayout(element.Spacing),
            LayoutKind.Box => new BoxLayout
            {
                HorizontalAlignment = element.HorizontalAlignment,
                VerticalAlignment = element.VerticalAlignment,
            },
            LayoutKind.None => element.Children.Count == 0
                ? LeafMeasurePolicy.Instance
                : new BoxLayout
                {
                    HorizontalAlignment = element.HorizontalAlignment,
                    VerticalAlignment = element.VerticalAlignment,
                },
            _ => throw new ArgumentOutOfRangeException(nameof(element.Layout)),
        };

        if (element.Padding != Thickness.Zero)
            layout = new Padding(element.Padding, layout);

        return layout;
    }
}
