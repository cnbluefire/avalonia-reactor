using System;
using Reactor.Core;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative;

/// <summary>
/// 把某种 Element 翻译成对应的 Node 和默认布局。它是唯一知道
/// “Text 对应 TextNode”的地方；不做新旧对比。
/// </summary>
internal sealed class NodeFactory
{
    private readonly AvaloniaTextShaper _textShaper;
    private readonly MonotonicFrameClock? _frameClock;

    /// <summary>引擎帧钟（同程序集接缝：协调器合成面板的状态对象需要绑定同一时钟）。</summary>
    internal MonotonicFrameClock? FrameClock => _frameClock;
    private readonly Func<IClipboard?>? _clipboardProvider;
    private readonly Func<string, bool>? _urlLauncher;
    private readonly FrameRegistry _frames;

    public NodeFactory(
        AvaloniaTextShaper? textShaper = null,
        MonotonicFrameClock? frameClock = null,
        Func<IClipboard?>? clipboardProvider = null,
        FrameRegistry? frames = null,
        Func<string, bool>? urlLauncher = null)
    {
        _textShaper = textShaper ?? new AvaloniaTextShaper();
        _frameClock = frameClock;
        _clipboardProvider = clipboardProvider;
        _urlLauncher = urlLauncher;
        _frames = frames ?? new FrameRegistry(frameClock, _ => { });
    }


    /// <summary>函数组件帧注册表（协调器展开时取帧、引擎按脏帧做子树重渲染时用）。</summary>
    internal FrameRegistry Frames => _frames;

    /// <summary>元素样式与当前环境样式（LocalTextStyle）字段级合并：元素已指定字段胜出，其余继承环境。</summary>
    static TextStyle Inherited(TextStyle style) => style.MergeOver(LocalTextStyle.Current);

    public Node Create(Element element)
    {
        Node node = element switch
        {
            Text text => new TextNode(_textShaper, text.Value, Inherited(text.Style), text.MaxWidth),
            EditableText field => new TextInputNode(
                _textShaper, field.Value, field.OnValueChange, Inherited(field.Style), field.Enabled, field.SingleLine, field.Password, field.OnDone,
                interactionSource: field.InteractionSource, scrollState: field.ScrollState),
            Image image => new ImageNode(image.Value, image.ContentDescription)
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
            NumericUpDown numeric => new NumericUpDownNode(_textShaper, numeric.Value, numeric.OnValueChange, numeric.Min, numeric.Max, numeric.Step, numeric.Enabled, numeric.Width, Inherited(numeric.Style), numeric.SpinButtonPlacementMode),
            DateTimePickerFlyoutPanel flyout => CreateFlyoutPanel(flyout),
            RichTextSurface rich => CreateRichText(rich),
            CalendarGrid calendar => new CalendarGridNode(_textShaper, calendar.SelectedDate, calendar.Today ?? DateOnly.FromDateTime(DateTime.Today), calendar.OnDateSelected, calendar.Enabled, Inherited(calendar.Style)),
            Scroll scroll => new ScrollNode(scroll.State, scroll.Orientation, _frameClock, scroll.OverscrollEffect, scroll.NestedScrollConnection)
            {
                FillCrossAxis = scroll.FillCrossAxis,
            },
            LazyList lazy => new LazyListNode(
                lazy.State,
                new LazyListMaterializer(this, lazy),
                lazy.Orientation,
                lazy.Spacing,
                lazy.BeyondBoundsItemCount,
                _frameClock,
                lazy.OverscrollEffect,
                lazy.NestedScrollConnection,
                lazy.AnimateItems),
            LazyGrid grid => new LazyGridNode(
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
            LazyStaggeredGrid staggered => new LazyStaggeredGridNode(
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
            Pager pager => new PagerNode(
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
            PopupContainer popup => CreatePopupSugar(popup),
            Spacer spacer => new SpacerNode(SpacerPolicy(spacer)) { Weight = spacer.Weight },
            TextStyleScope => new ContainerNode(new BoxLayout
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
            }),
            Container container => new ContainerNode(CreateLayout(container)),
            _ => throw new NotSupportedException($"Unsupported element type: {element.GetType().Name}"),
        };

        node.Tag = element.Key?.Value;
        // 剪贴板供给在组装尾部按节点类型接线（引擎层是唯一替换点，不再穿构造器）。
        if (node is TextInputNode directField)
            directField.ClipboardProvider = _clipboardProvider;
        else if (node is RichTextNode richNode)
            richNode.ClipboardProvider = _clipboardProvider;
        else if (node is NumericUpDownNode numericNode)
            numericNode.Field.ClipboardProvider = _clipboardProvider;
        node.Modifiers.Set(element.Modifier);
        return node;
    }

    /// <summary>Date/Time 双钮飞层面节点组装（初始配置经 ApplyConfig 落入）。</summary>
    private DateTimeFlyoutPanelNode CreateFlyoutPanel(DateTimePickerFlyoutPanel flyout)
    {
        var node = new DateTimeFlyoutPanelNode(_textShaper, _frameClock);
        ApplyFlyoutConfig(node, flyout);
        return node;
    }

    void ApplyFlyoutConfig(DateTimeFlyoutPanelNode node, DateTimePickerFlyoutPanel flyout) =>
        node.ApplyConfig(
            flyout.IsDate,
            flyout.DateValue,
            flyout.Today ?? DateOnly.FromDateTime(DateTime.Today),
            flyout.TimeValue,
            flyout.MinuteStep,
            flyout.Enabled,
            Inherited(flyout.Style),
            flyout.OnDateAccepted,
            flyout.OnTimeAccepted,
            flyout.OnDismissed,
            flyout.OpenTick,
            flyout.PanelWidth,
            flyout.OpenAnimation);

    /// <summary>富文本节点组装：行内模型转换 + 行内容器宿主同步（复用同位同型宿主、其余新建）。</summary>
    private RichTextNode CreateRichText(RichTextSurface surface)
    {
        var node = new RichTextNode(_textShaper) { UrlLauncher = _urlLauncher };
        ApplyRichText(node, surface);
        return node;
    }

    void ApplyRichText(RichTextNode node, RichTextSurface surface)
    {
        var baseStyle = Inherited(surface.Style);
        node.Style = baseStyle;
        node.Selectable = surface.Selectable;
        node.OnSelectionChanged = surface.OnSelectionChanged;
        surface.NodeCreated?.Invoke(node);

        var previousHosts = new System.Collections.Generic.List<Node>(node.Children);
        var hosts = new System.Collections.Generic.List<Node>();
        var coreInlines = ConvertInlines(surface.Inlines, default, hosts, previousHosts, node);
        node.Inlines = coreInlines;

        var unchanged = hosts.Count == previousHosts.Count;
        if (unchanged)
        {
            for (var i = 0; i < hosts.Count; i++)
            {
                if (!ReferenceEquals(hosts[i], previousHosts[i]))
                {
                    unchanged = false;
                    break;
                }
            }
        }

        if (!unchanged)
            node.SetInlineHosts(hosts);
    }

    /// <summary>声明层行内 → 核心行内模型：样式随嵌套累积合并（Span/Run 的覆盖后代优先），
    /// 行内容器按文档序登记宿主（同位同型复用并 Update，其余新建包装）。</summary>
    private Reconciler? _richReconciler;
    private readonly NodeMutator _richMutator = new();
    private NodeIdentity? _richFallbackIdentity;

    private System.Collections.Generic.List<Reactor.Core.RichInlineModel> ConvertInlines(
        System.Collections.Generic.IReadOnlyList<RichInline> inlines,
        SpanStyle inherited,
        System.Collections.Generic.List<Node> hosts,
        System.Collections.Generic.List<Node> previousHosts,
        RichTextNode owner)
    {
        var core = new System.Collections.Generic.List<Reactor.Core.RichInlineModel>(inlines.Count);
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                {
                    // 只传增量：节点扁平化时 Builder 栈自然层叠（Span 样式按出现序合并），工厂不再预合并，
                    // 否则同段出现重复范围。装饰线并入增量。
                    var style = run.Style;
                    if (run.Decoration != TextDecoration.None)
                        style = style with { Decoration = run.Decoration };
                    core.Add(new RichTextRun(run.Text, style));
                    break;
                }
                case Span span:
                {
                    var style = span.Style;
                    if (span.Decoration != TextDecoration.None)
                        style = style with { Decoration = span.Decoration };
                    core.Add(new RichTextSpan(style, ConvertInlines(span.Children, style, hosts, previousHosts, owner)));
                    break;
                }
                case Hyperlink link:
                    core.Add(new RichTextHyperlink(
                        link.Style,
                        ConvertInlines(link.Children, link.Style, hosts, previousHosts, owner),
                        link.NavigateUri,
                        link.OnClick));
                    break;
                case LineBreak:
                    core.Add(RichTextLineBreak.Instance);
                    break;
                case InlineUIContainer container:
                {
                    var hostIndex = hosts.Count;
                    hosts.Add(SyncInlineHost(container.Child, hostIndex, previousHosts, owner));
                    core.Add(new RichInlineBox(container.BaselineAlignment, hostIndex));
                    break;
                }
            }
        }

        return core;
    }

    /// <summary>行内容器宿主同步：经协调器把块内子元素同步进包装节点（同 LazyList 物化器模式，
    /// 支持可组合子元素展开）；同位复用包装、子层按身份增量更新。</summary>
    private Node SyncInlineHost(Element childElement, int index, System.Collections.Generic.List<Node> previousHosts, RichTextNode owner)
    {
        var wrapper = index < previousHosts.Count && previousHosts[index] is ContainerNode existing
            ? existing
            : new ContainerNode(new BoxLayout());
        var parentIdentity = owner.Identity ?? (_richFallbackIdentity ??= new NodeIdentity(null, "__rich_text__"));
        (_richReconciler ??= new Reconciler(this)).ReconcileList(
            wrapper, new[] { childElement }, 0,
            new NodeIdentity(parentIdentity, "$inline" + index), _richMutator);
        return wrapper;
    }

    /// <summary>
    /// 糖形态浮层：零尺寸占位容器节点 + 钉住的 popup anchor modifier 节点（锚回落父级）；
    /// 内容由协调器按糖元素字段同步进 modifier 的内容根（见 Reconciler.ReconcilePopupContent）。
    /// </summary>
    private ContainerNode CreatePopupSugar(PopupContainer popup)
    {
        var node = new ContainerNode(new BoxLayout());
        var anchor = new PopupAnchorModifierNode();
        node.Modifiers.AddPinned(anchor);
        ApplyPopupDefinition(anchor, popup);
        return node;
    }

    /// <summary>把糖元素定义写进 modifier 节点共享状态（锚回落父级）。</summary>
    static void ApplyPopupDefinition(PopupAnchorModifierNode anchor, PopupContainer popup)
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
        if (node.Modifiers.Find<KeyActivateModifierNode>()?.Holder is ControlRenders.ButtonState { IsDefault: true } buttonState)
            return new PopupDefaultButton(buttonState.Focusable, buttonState.Activate, buttonState.Enabled);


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
        node.GetType() == ExpectedNodeTypeFor(element);

    /// <summary>元素的期望节点类型（与创建分支一一对应）。</summary>
    internal static Type ExpectedNodeTypeFor(Element element) => element switch
    {
        Text => typeof(TextNode),
        EditableText => typeof(TextInputNode),
        Image => typeof(ImageNode),
        VectorImageElement => typeof(VectorImageNode),
        NumericUpDown => typeof(NumericUpDownNode),
        CalendarGrid => typeof(CalendarGridNode),
        DateTimePickerFlyoutPanel => typeof(DateTimeFlyoutPanelNode),
        RichTextSurface => typeof(RichTextNode),
        Scroll => typeof(ScrollNode),
        LazyList => typeof(LazyListNode),
        LazyGrid => typeof(LazyGridNode),
        LazyStaggeredGrid => typeof(LazyStaggeredGridNode),
        Pager => typeof(PagerNode),
        Spacer => typeof(SpacerNode),
        _ => typeof(ContainerNode),
    };

    /// <summary>撑位叶子策略：无定宽高走 Leaf（零尺寸），有定宽高走 FixedSize 包 Leaf。</summary>
    static MeasurePolicy SpacerPolicy(Spacer spacer) =>
        spacer.Width is null && spacer.Height is null
            ? LeafMeasurePolicy.Instance
            : new FixedSize(spacer.Width, spacer.Height, LeafMeasurePolicy.Instance);


    /// <summary>
    /// 函数组件展开的包装节点：单子透传容器（与组件包装同形态），
    /// 认领给帧并应用元素自身的 Modifier 链（与 Create 尾部同序）。
    /// </summary>
    internal ContainerNode CreateWrapper(Element element, FrameRecord frame)
    {
        var wrapper = new ContainerNode(
            // 最小约束透传开关不在创建时定：由协调器在展开同步后按展开根能力落上（ApplyWrapperPropagation）。
            new BoxLayout
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
            },
            NodeKind.Component);
        _frames.AdoptWrapper(frame, wrapper);
        wrapper.Tag = element.Key?.Value;
        wrapper.Modifiers.Set(element.Modifier);
        return wrapper;
    }

    /// <summary>恢复包装节点策略为 CreateWrapper 口径（Stretch/Stretch 单子透传）：
    /// 节点被结构元素占用期换过策略时（跨页复用），认领回组合元素须重置为单子透传口径。</summary>
    static void EnsureWrapperPolicy(ContainerNode node)
    {
        if (node.MeasurePolicy is BoxLayout { HorizontalContentAlignment: HorizontalAlignment.Stretch, VerticalContentAlignment: VerticalAlignment.Stretch, PropagateMinConstraints: false })
            return;

        node.MeasurePolicy = new BoxLayout
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
    }

    /// <summary>更新节点上与结构无关的属性。</summary>
    public void Update(Node node, Element element)
    {
        switch (element)
        {
            case Text text when node is TextNode textNode:
                textNode.Text = text.Value;
                textNode.Style = Inherited(text.Style);
                textNode.MaxWidth = text.MaxWidth;
                break;

            case TextStyleScope when node is ContainerNode scopeNode:
                // 作用域节点无自身属性：样式在协调器子层同步期间压栈，子层每趟重新同步即刷新。
                // 量测须失效：节点跨元素复用时单子透传尺寸不得吃旧缓存（同上）。
                EnsureWrapperPolicy(scopeNode);
                node.InvalidateMeasure();
                break;

            case Spacer spacer when node is SpacerNode spacerNode:
                spacerNode.MeasurePolicy = SpacerPolicy(spacer);
                spacerNode.Weight = spacer.Weight;
                spacerNode.InvalidateMeasure();
                break;

            case Container container when node is ContainerNode containerNode:
                containerNode.MeasurePolicy = CreateLayout(container);
                containerNode.InvalidateMeasure();
                break;

            case PopupContainer popup when node is ContainerNode popupNode:
                // 糖形态：定义刷新进钉住的 modifier 节点（内容同步在协调器收尾）。
                if (popupNode.Modifiers.Find<PopupAnchorModifierNode>() is { } popupAnchor)
                    ApplyPopupDefinition(popupAnchor, popup);
                popupNode.InvalidateMeasure();
                break;

            case EditableText field when node is TextInputNode fieldNode:
                fieldNode.Value = field.Value;
                fieldNode.InteractionSource = field.InteractionSource;
                fieldNode.Style = Inherited(field.Style);
                fieldNode.Enabled = field.Enabled;
                fieldNode.SingleLine = field.SingleLine;
                fieldNode.Password = field.Password;
                fieldNode.OnDone = field.OnDone;
                fieldNode.OnValueChange = field.OnValueChange;
                fieldNode.ExternalScrollState = field.ScrollState;
                break;

            case Image image when node is ImageNode imageNode:
                imageNode.Image = image.Value;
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

            case NumericUpDown numeric when node is NumericUpDownNode numericNode:
                numericNode.Min = numeric.Min;
                numericNode.Max = numeric.Max;
                numericNode.Step = numeric.Step;
                numericNode.OnValueChange = numeric.OnValueChange;
                numericNode.Enabled = numeric.Enabled;
                numericNode.DesiredWidth = numeric.Width;
                numericNode.Style = Inherited(numeric.Style);
                numericNode.SpinButtonPlacementMode = numeric.SpinButtonPlacementMode;
                numericNode.Value = numeric.Value;
                break;

            case CalendarGrid calendar when node is CalendarGridNode calendarNode:
                calendarNode.SelectedDate = calendar.SelectedDate;
                calendarNode.Today = calendar.Today ?? DateOnly.FromDateTime(DateTime.Today);
                calendarNode.OnDateSelected = calendar.OnDateSelected;
                calendarNode.Enabled = calendar.Enabled;
                calendarNode.Style = Inherited(calendar.Style);
                calendarNode.InvalidateMeasure();
                break;

            case DateTimePickerFlyoutPanel flyout when node is DateTimeFlyoutPanelNode flyoutNode:
                ApplyFlyoutConfig(flyoutNode, flyout);
                break;

            case RichTextSurface rich when node is RichTextNode richNode:
                ApplyRichText(richNode, rich);
                break;


            case Scroll scroll when node is ScrollNode scrollNode:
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

            case LazyList lazy when node is LazyListNode lazyNode:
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

            case LazyGrid grid when node is LazyGridNode gridNode:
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

            case LazyStaggeredGrid staggered when node is LazyStaggeredGridNode staggeredNode:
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

            case Pager pager when node is PagerNode pagerNode:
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


            case Element composable when composable is IComposableElement
                && node is ContainerNode composableNode:
                // 展开型元素本身无字段可更新; Modifier 链由尾部 Set 应用(委托字段在此刷新)。
                // 但必须失效量测：包装节点跨元素复用（切页同槽位换类型）时旧量测结果
                // （含旧子项的排列闭包）会经缓存原样返回，尺寸/子项全错位——实机切页后控件消失根因。
                // 失效代价低：包装只是单子透传，子层量测缓存仍各自有效。
                // 同步恢复包装策略（CreateWrapper 的 Stretch/Stretch 透传）：复用节点可能
                // 来自结构元素占用期（其策略为那个元素布局），不重置则 RowLayout 拉伸判定
                // （isStretchChild 按策略形态）会把同行控件的剩余宽度全吞给单个子项。
                EnsureWrapperPolicy(composableNode);
                node.InvalidateMeasure();
                break;

            default:
                throw new InvalidOperationException(
                    $"Cannot update {node.Kind} with {element.GetType().Name}.");
        }

        node.Modifiers.Set(element.Modifier);
    }

    public MeasurePolicy CreateLayout(Container element) => element switch
    {
        Column column => new ColumnLayout(column.Spacing)
        {
            HorizontalContentAlignment = column.HorizontalContentAlignment,
        },
        Row row => new RowLayout(row.Spacing)
        {
            VerticalContentAlignment = row.VerticalContentAlignment,
        },
        Box box => new BoxLayout
        {
            HorizontalContentAlignment = box.HorizontalContentAlignment,
            VerticalContentAlignment = box.VerticalContentAlignment,
            PropagateMinConstraints = box.PropagateMinConstraints,
        },
        Grid grid => new GridLayout(grid.RowDefinitions, grid.ColumnDefinitions, grid.RowSpacing, grid.ColumnSpacing),
        Canvas => new CanvasLayout(),
        FlexBox flex => new FlexLayout(
            flex.FlexDirection,
            flex.FlexWrap,
            flex.FlexJustify,
            flex.HorizontalContentAlignment,
            flex.VerticalContentAlignment),
        _ => throw new ArgumentOutOfRangeException(nameof(element), element.GetType().Name),
    };
}
