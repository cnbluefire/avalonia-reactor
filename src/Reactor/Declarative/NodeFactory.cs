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

    /// <summary>引擎帧钟（同程序集接缝：协调器合成面板的状态对象需要绑定同一时钟）。</summary>
    internal MonotonicFrameClock? FrameClock => _frameClock;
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
            ExposedDropdownAnchorElement anchor => new ExposedDropdownAnchorNode(_textShaper, anchor.Text, anchor.Expanded, anchor.OnClick, anchor.Enabled, anchor.Width, anchor.Style)
            {
                TypeAheadOptions = anchor.TypeAheadOptions,
                TypeAheadOnSelect = anchor.TypeAheadOnSelect,
            },
            EditableExposedDropdownAnchorElement editableAnchor => new EditableDropdownAnchorNode(_textShaper, editableAnchor.Value, editableAnchor.OnValueChange, editableAnchor.Expanded, editableAnchor.OnToggleExpand, editableAnchor.Enabled, editableAnchor.Width, editableAnchor.Style, _frameClock) { OnDone = editableAnchor.OnDone },
            EditableExposedDropdownElement editable => new DropdownMenuNode(),
            NumericUpDownElement numeric => new NumericUpDownNode(_textShaper, numeric.Value, numeric.OnValueChange, numeric.Min, numeric.Max, numeric.Step, numeric.Enabled, numeric.Width, numeric.Style, _frameClock),
            DatePickerElement datePicker => new DatePickerNode(),
            TimePickerElement timePicker => new TimePickerNode(),
            TimePickerPanelElement panel => new TimePickerPanelNode(_textShaper, panel.Value, panel.OnValueChange, panel.MinuteStep, panel.Enabled, panel.Style),
            CalendarGridElement calendar => new CalendarGridNode(_textShaper, calendar.SelectedDate, calendar.Today ?? DateOnly.FromDateTime(DateTime.Today), calendar.OnDateSelected, calendar.Enabled, calendar.Style),
            ExposedDropdownElement exposed => new DropdownMenuNode(),
            DropdownMenuElement dropdown => new DropdownMenuNode(),
            ScrollElement scroll => new ScrollNode(scroll.State, scroll.Orientation, _frameClock, scroll.OverscrollEffect, scroll.NestedScrollConnection)
            {
                FillCrossAxis = scroll.FillCrossAxis,
            },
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
            PopupElement popup => CreatePopupSugar(popup),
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
    /// 包装本身是单子透传容器。双轴 Stretch：父级排列给的槽尺寸全额透传给组件根
    /// （WinUI ContentPresenter 语义；槽宽于期望时根按槽排布，槽等于期望时无变化）。
    /// </summary>
    private ContainerNode CreateComponentWrapper(IComponentElementAccess element)
    {
        var record = _components.GetOrCreate(element.ComponentCore);
        _components.RenderComponent(record, element);
        var wrapper = new ContainerNode(
            new BoxLayout
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                PropagateMinConstraints = element.ComponentCore.PropagateMinConstraints,
            },
            NodeKind.Component);
        record.WrapperNode = wrapper;
        return wrapper;
    }

    /// <summary>
    /// 糖形态浮层：零尺寸占位容器节点 + 钉住的 popup anchor modifier 节点（锚回落父级）；
    /// 内容由协调器按糖元素字段同步进 modifier 的内容根（见 Reconciler.ReconcilePopupContent）。
    /// </summary>
    private ContainerNode CreatePopupSugar(PopupElement popup)
    {
        var node = new ContainerNode(new BoxLayout());
        var anchor = new PopupAnchorModifierNode();
        node.Modifiers.AddPinned(anchor);
        ApplyPopupDefinition(anchor, popup);
        return node;
    }

    /// <summary>把糖元素定义写进 modifier 节点共享状态（锚回落父级）。</summary>
    static void ApplyPopupDefinition(PopupAnchorModifierNode anchor, PopupElement popup)
    {
        anchor.IsOpen = popup.IsOpen;
        var state = anchor.State;
        state.PlacementMode = popup.PlacementMode;
        state.PlacementStrategy = popup.PlacementStrategy;
        state.OffsetX = popup.OffsetX;
        state.OffsetY = popup.OffsetY;
        state.CenterItemIndex = popup.CenterItemIndex;
        state.MaxPopupHeight = popup.MaxPopupHeight;
        state.DecorationInsets = popup.DecorationInsets;
        state.AnchorPointLocal = popup.AnchorPoint;
        state.AnchorToParent = true;
        state.IsLightDismissEnabled = popup.IsLightDismissEnabled;
        state.OnDismissRequest = popup.OnDismissRequest;
        state.OnClosed = popup.OnClosed;
        state.FocusTrapping = popup.FocusTrapping;
    }

    /// <summary>
    /// 在浮层子树中按已同步的 <see cref="ButtonProps.IsDefault"/> 找到默认按钮组件并取样成目标；
    /// 找不到返回 null（调用方未标默认或误配时退化为无默认）。
    /// 不按元素引用比较：每帧 Render 都会新建元素实例，引用在更新路径不可靠。
    /// </summary>
    internal static PopupDefaultButton? ResolveDefaultButton(Node root, Element? element)
    {
        if (element is null)
            return null;

        return FindDefaultButton(root);
    }

    static PopupDefaultButton? FindDefaultButton(Node node)
    {
        if (node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ButtonComponent { Props.IsDefault: true } component)
            return new PopupDefaultButton(component.FocusableNode, component.Activate, component.Props.Enabled);

        foreach (var child in node.Children)
        {
            if (FindDefaultButton(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// 判断节点类型能否代表元素继续用（仅类型层面）。身份级复用（Key/位置）由协调器按身份路径决定，
    /// 本方法只回答“具体种类对不对”——按创建分支对应的节点 CLR 类型精确比较，
    /// 避免 15 个塌缩为 Custom 的种类在同身份位置互相误复用。
    /// </summary>
    public bool CanReuse(Node node, Element element) =>
        node.GetType() == ExpectedNodeType(element.Kind);

    /// <summary>元素种类在 <see cref="Create"/> 中对应的具体节点类型（与创建分支一一对应）。</summary>
    internal static Type ExpectedNodeType(ElementKind kind) => kind switch
    {
        ElementKind.Text => typeof(TextNode),
        ElementKind.TextField => typeof(TextFieldNode),
        ElementKind.Image => typeof(ImageNode),
        ElementKind.VectorImage => typeof(VectorImageNode),
        ElementKind.DropdownMenu => typeof(DropdownMenuNode),
        ElementKind.ExposedDropdown => typeof(DropdownMenuNode),
        ElementKind.EditableExposedDropdown => typeof(DropdownMenuNode),
        ElementKind.ExposedDropdownAnchor => typeof(ExposedDropdownAnchorNode),
        ElementKind.EditableExposedDropdownAnchor => typeof(EditableDropdownAnchorNode),
        ElementKind.NumericUpDown => typeof(NumericUpDownNode),
        ElementKind.DatePicker => typeof(DatePickerNode),
        ElementKind.CalendarGrid => typeof(CalendarGridNode),
        ElementKind.TimePicker => typeof(TimePickerNode),
        ElementKind.TimePickerPanel => typeof(TimePickerPanelNode),
        ElementKind.Scroll => typeof(ScrollNode),
        ElementKind.LazyList => typeof(LazyListNode),
        ElementKind.Grid => typeof(LazyGridNode),
        ElementKind.StaggeredGrid => typeof(LazyStaggeredGridNode),
        ElementKind.Pager => typeof(PagerNode),
        _ => typeof(ContainerNode),
    };

    internal static NodeKind ExpectedKind(ElementKind kind) => kind switch
    {
        ElementKind.Text => NodeKind.Text,
        ElementKind.TextField => NodeKind.Custom,
        ElementKind.Image => NodeKind.Image,
        ElementKind.VectorImage => NodeKind.Image,
        ElementKind.DropdownMenu => NodeKind.Custom,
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

            case PopupElement popup when node is ContainerNode popupNode:
                // 糖形态：定义刷新进钉住的 modifier 节点（内容同步在协调器收尾）。
                if (popupNode.Modifiers.Find<PopupAnchorModifierNode>() is { } popupAnchor)
                    ApplyPopupDefinition(popupAnchor, popup);
                popupNode.InvalidateMeasure();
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

            case DropdownMenuElement:
                // 无标量属性：展开与否经 ChildrenOf 合成的锚 modifier 定义驱动。
                break;

            case ExposedDropdownAnchorElement anchor when node is ExposedDropdownAnchorNode anchorNode:
                anchorNode.Text = anchor.Text;
                anchorNode.Expanded = anchor.Expanded;
                anchorNode.OnToggleExpand = anchor.OnClick;
                anchorNode.Enabled = anchor.Enabled;
                anchorNode.DesiredWidth = anchor.Width;
                anchorNode.Style = anchor.Style;
                anchorNode.TypeAheadOptions = anchor.TypeAheadOptions;
                anchorNode.TypeAheadOnSelect = anchor.TypeAheadOnSelect;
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

                if (scrollNode.FillCrossAxis != scroll.FillCrossAxis)
                {
                    scrollNode.FillCrossAxis = scroll.FillCrossAxis;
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
            LayoutKind.Column => new ColumnLayout(element.Spacing)
            {
                HorizontalAlignment = element.HorizontalAlignment,
            },
            LayoutKind.Row => new RowLayout(element.Spacing)
            {
                VerticalAlignment = element.VerticalAlignment,
            },
            LayoutKind.Box => new BoxLayout
            {
                HorizontalAlignment = element.HorizontalAlignment,
                VerticalAlignment = element.VerticalAlignment,
                PropagateMinConstraints = element.PropagateMinConstraints,
            },
            LayoutKind.Grid => new GridLayout(element.GridRows, element.GridColumns, element.Spacing),
            LayoutKind.Canvas => new CanvasLayout(),
            LayoutKind.FlexBox => new FlexLayout(
                element.FlexDirection,
                element.FlexWrap,
                element.FlexJustify,
                element.HorizontalAlignment,
                element.VerticalAlignment),
            LayoutKind.None => element.Children.Count == 0
                ? LeafMeasurePolicy.Instance
                : new BoxLayout
                {
                    HorizontalAlignment = element.HorizontalAlignment,
                    VerticalAlignment = element.VerticalAlignment,
                    PropagateMinConstraints = element.PropagateMinConstraints,
                },
            _ => throw new ArgumentOutOfRangeException(nameof(element.Layout)),
        };

        if (element.Padding != Thickness.Zero)
            layout = new Padding(element.Padding, layout);

        return layout;
    }
}
