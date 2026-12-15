using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative;

/// <summary>容器元素基类：只保留所有排列共有的部分（子项集合与最小约束透传）。
/// 具体排列由派生元素表达（<see cref="Box"/>/<see cref="Row"/>/<see cref="Column"/>/
/// <see cref="Grid"/>/<see cref="Canvas"/>/<see cref="FlexBox"/>），各自只带本排列相关的属性；
/// 内边距不是容器属性，属修饰器链（PaddingElement 装饰内容，见 ElementFluentExtensions.Padding）。</summary>
public abstract record Container : Element, IPropagateMinConstraints
{
    /// <summary>把量测最小宽/高透传给子层（组件包装与菜单行包装用：外层定宽时行根同步顶满，不断链在中间 Box）。
    /// 同时满足 <see cref="IPropagateMinConstraints"/>。</summary>
    public bool PropagateMinConstraints { get; init; }

    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
}

/// <summary>叠放容器（对应 Compose <c>Box</c>）：子项按各自对齐修饰器在盒内摆放，
/// 未给出自身对齐的子项回退到这里的内容对齐。</summary>
public sealed record Box : Container
{
    /// <summary>子项缺省水平对齐（内容对齐）：Left/Center/Right 按期望宽摆放、Stretch 拉满盒宽。</summary>
    public HorizontalAlignment HorizontalContentAlignment { get; init; } = HorizontalAlignment.Left;

    /// <summary>子项缺省垂直对齐（内容对齐）：Top/Center/Bottom 按期望高摆放、Stretch 拉满盒高。</summary>
    public VerticalAlignment VerticalContentAlignment { get; init; } = VerticalAlignment.Top;
}

/// <summary>横排容器（对应 Compose <c>Row</c>）：子项按声明序自左向右（RTL 镜像）排布，
/// 主轴由 Weight 修饰器/Spacer 分配，交叉轴按子项自身对齐或本内容对齐摆放。</summary>
public sealed record Row : Container
{
    /// <summary>相邻子项主轴间距（像素）。</summary>
    public double Spacing { get; init; }

    /// <summary>子项缺省垂直对齐（交叉轴内容对齐）。</summary>
    public VerticalAlignment VerticalContentAlignment { get; init; } = VerticalAlignment.Top;
}

/// <summary>竖排容器（对应 Compose <c>Column</c>）：子项按声明序自上而下排布，
/// 主轴由 Weight 修饰器/Spacer 分配，交叉轴按子项自身对齐或本内容对齐摆放。</summary>
public sealed record Column : Container
{
    /// <summary>相邻子项主轴间距（像素）。</summary>
    public double Spacing { get; init; }

    /// <summary>子项缺省水平对齐（交叉轴内容对齐）。</summary>
    public HorizontalAlignment HorizontalContentAlignment { get; init; } = HorizontalAlignment.Left;
}

/// <summary>网格容器（对应 Avalonia/WinUI <c>Grid</c>）：轨道由 <see cref="RowDefinitions"/>/
/// <see cref="ColumnDefinitions"/> 定义，子项经 GridCell 修饰器定位、经对齐修饰器在格内摆放（缺失默认拉满）。</summary>
public sealed record Grid : Container
{
    /// <summary>行轨道定义（空表示单条默认星号行）。</summary>
    public IReadOnlyList<GridTrack> RowDefinitions { get; init; } = Array.Empty<GridTrack>();

    /// <summary>列轨道定义（空表示单条默认星号列）。</summary>
    public IReadOnlyList<GridTrack> ColumnDefinitions { get; init; } = Array.Empty<GridTrack>();

    /// <summary>行间距（像素）。</summary>
    public double RowSpacing { get; init; }

    /// <summary>列间距（像素）。</summary>
    public double ColumnSpacing { get; init; }
}

/// <summary>画布容器（对应 WinUI <c>Canvas</c>）：子项经 CanvasPlacement 修饰器绝对定位，
/// 子项对齐修饰器在此忽略（位置优先）。</summary>
public sealed record Canvas : Container
{
}

/// <summary>弹性容器（对应 Compose 的 Flex 因子集）：方向/换行/主轴分布由本元素属性定义，
/// 子项经 FlexItem 修饰器附加权重与交叉轴自对齐。</summary>
public sealed record FlexBox : Container
{
    /// <summary>主轴方向。</summary>
    public FlexDirection FlexDirection { get; init; } = FlexDirection.Row;

    /// <summary>是否换行（Row+Wrap 即 FlowRow）。</summary>
    public bool FlexWrap { get; init; }

    /// <summary>主轴分布。</summary>
    public FlexJustifyContent FlexJustify { get; init; } = FlexJustifyContent.Start;

    /// <summary>子项缺省水平对齐（列方向 Flex 时作用于交叉轴）。</summary>
    public HorizontalAlignment HorizontalContentAlignment { get; init; } = HorizontalAlignment.Left;

    /// <summary>子项缺省垂直对齐（行方向 Flex 时作用于交叉轴）。</summary>
    public VerticalAlignment VerticalContentAlignment { get; init; } = VerticalAlignment.Top;
}

/// <summary>
/// 子元素在列表里的稳定身份。有 Key 时协调器按 Key 复用节点；
/// 没有 Key 时按位置匹配。
/// </summary>
public readonly record struct ElementKey(string Value)
{
    public static ElementKey? From(string? value) =>
        string.IsNullOrEmpty(value) ? null : new ElementKey(value);

    public override string ToString() => Value;
}

/// <summary>可组合标记：协调器经此接口识别可经 Render 展开的元素类型（生成类型与手工可组合元素实现）。
/// 无成员——能力以类型身份表达，用 <c>is</c> 判定替代旧 ElementTraits.Composable 标志。</summary>
public interface IComposableElement
{
}

/// <summary>携带委托标记：元素参数含委托，树同步的相等短路不适用于它（复用时必须刷新字段）。
/// 无成员——能力以类型身份表达，用 <c>is</c> 判定替代旧 ElementTraits.HasDelegates 标志。</summary>
public interface IHasDelegatesElement
{
}

/// <summary>自定义树同步判等：默认记录相等不适用（委托/集合参数）时由类型显式实现本接口。
/// 经接口调用、不出现在具体类型的公开面上；与记录值相等分离、不参与哈希。</summary>
public interface ITreeMatchableElement
{
    /// <summary>与另一元素在树同步意义下是否等价（决定复用/跳过）。</summary>
    bool MatchesInTree(Element other);
}

/// <summary>最小约束透传能力：量测时把父级最小宽高继续传给子层、不断在中间容器上
///（菜单行/下拉项在定宽环境下须顶满外层宽度，靠它把最小宽送到行根）。
/// 结构元素以自身数据属性满足（Container.PropagateMinConstraints）；生成类型不实现——
/// 协调器从展开根读取本能力，落到包装节点的 BoxLayout 开关上。</summary>
public interface IPropagateMinConstraints
{
    /// <summary>是否把最小约束透传给子层。</summary>
    bool PropagateMinConstraints { get; }
}


/// <summary>
/// 一次渲染的不可变 UI 描述。它便宜、可丢弃、不保存运行时状态。
/// 基类只保留记录数据（Key/Modifier）与 Render 契约；其余能力（可组合/携带委托/自定义判等/最小约束透传）
/// 一律走接口（见本文件上方接口），子类对外只暴露构造函数参数属性与 Render。
/// Key 不入接口：它是实例级数据（构造点写、with 改），函数组件无法声明此种能力——能力只放启发式判定项。
/// </summary>
public abstract record Element
{
    public ElementKey? Key { get; init; }

    /// <summary>
    /// 不可变 modifier 链。声明层只描述“要什么”，由 <see cref="NodeFactory"/> 交给
    /// <c>Node.Modifiers.Set</c> 创建或复用运行时节点。
    /// </summary>
    public Modifier Modifier { get; init; } = global::Reactor.Core.Modifier.Empty;

    /// <summary>展开入口：默认返回透传哨兵（按声明结构同步）；生成类型重写为转发调函数体。
    /// 返回 null 表示展开为空（帧在、子层为空）。</summary>
    public virtual Element? Render(RenderContext ctx) => PassthroughElement.Instance;

    /// <summary>内部哨兵元素：Render 返回它表示不使用展开结果、按声明结构同步。仅框架基类默认产生，
    /// 用户无法构造（私有构造 + internal 类型）。到工厂必抛错（误入工厂的防线）。</summary>
    internal sealed record PassthroughElement : Element
    {
        public static readonly PassthroughElement Instance = new();

        private PassthroughElement()
        {
        }

    }

}

/// <summary>撑位元素（对应 Compose 的 <c>Spacer</c>）：空叶子，只占布局空间、不生成 CompositionVisual。
/// 默认主轴权重 1（在 Row/Column 里把剩余空间撑到本元素为止）；定宽高时把 <see cref="Weight"/> 设 0 即纯固定间隙。
/// 元素上若另挂 Weight 修饰器以修饰器为准。Box/Grid/Flex 内的权重不生效（Box/Grid 无主轴分配、Flex 用 Grow）。</summary>
public sealed record Spacer : Element
{
    /// <summary>定死宽度（像素，null 表示无定宽）。</summary>
    public double? Width { get; init; }

    /// <summary>定死高度（像素，null 表示无定高）。</summary>
    public double? Height { get; init; }

    /// <summary>主轴权重（默认 1；0 表示纯固定间隙，不参与分配）。</summary>
    public float Weight { get; init; } = 1;
}

/// <summary>环境文本样式作用域（对应 Compose 的 <c>LocalTextStyle</c> 提供者）：
/// Style 为部分样式，子树同步期间压栈与外层合并，子孙文本逐字段继承（更近者胜）。
/// 构建器面为 TextStyleProvider。</summary>
public sealed record TextStyleScope : Element
{
    /// <summary>要压栈的部分样式（未指定字段透传外层/回落）。</summary>
    public required TextStyle Style { get; init; }

    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
}

/// <summary>文本元素：只描述文本和样式，不包含整形结果。
/// 值属性名 Value：与类型同名 Text 的属性无法声明（CS0542）；Compose 的对应参数为 text。</summary>
public sealed record Text : Element
{

    public string Value { get; init; } = string.Empty;

    /// <summary>文本样式（未指定字段继承环境样式，最终回落见 TextStyle.ResolveFallbacks）。</summary>
    public TextStyle Style { get; init; }

    public double MaxWidth { get; init; } = double.PositiveInfinity;
}

/// <summary>
/// 纯文本输入元素（对应 Compose 的 <c>BasicTextField</c> 受控模型）：只负责排版/光标/选区/编辑，
/// 不带边框、底色、占位符与内边距（那些归样式壳 TextBox 函数组件组装）；Value 由调用方持有，
/// 编辑经 <see cref="OnValueChange"/> 回写；光标/选区在节点内。单行（Enter 不插入换行）。
/// </summary>
public sealed record EditableText : Element
{

    /// <summary>当前文本（受控）。</summary>
    public required string Value { get; init; }

    /// <summary>文本变化回调（通常据此更新持有状态并回写 Value）。</summary>
    public required Action<string> OnValueChange { get; init; }

    /// <summary>文本样式（未指定字段继承环境样式，最终回落见 TextStyle.ResolveFallbacks）。</summary>
    public TextStyle Style { get; init; }

    /// <summary>是否可编辑（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>是否单行（默认是；多行时 Enter 插入换行、按宽换行并内部纵滚）。</summary>
    public bool SingleLine { get; init; } = true;

    /// <summary>密码模式（默认关）：显示掩码、复制/剪切禁用、语义只暴露掩码。</summary>
    public bool Password { get; init; }

    /// <summary>单行时按 Enter 的回调（为空时 Enter 不消费）。</summary>
    public Action? OnDone { get; init; }

    /// <summary>外部注入的交互源（样式壳与输入共用同一焦点/悬停快照以画边框；为空时节点自建）。</summary>
    public InteractionSource? InteractionSource { get; init; }

    /// <summary>外部滚动状态（样式壳 TextBox 持有以挂滚动条；单行模式为横向滚动、多行为纵向滚动）。
    /// 为空时节点内部自持滚动偏移（滚轮仍可滚、仅无可见滚动条）。</summary>
    public ScrollState? ScrollState { get; init; }
}

/// <summary>
/// 图片元素（对应 Compose 的 <c>Image</c>）：持有后端图片句柄（Core 只认尺寸），
/// Stretch 决定在节点内的摆放；尺寸缺省取图片自然尺寸（DesiredSize 可覆盖）。
/// </summary>
public sealed record Image : Element
{

    /// <summary>后端图片句柄（尺寸由它决定；业务侧用后端包构造，如 AvaloniaImage）。
    /// 属性名 Value：与类型同名 Image 的属性无法声明（CS0542），与 Text 属性同口径改 Value。</summary>
    public required IImage Value { get; init; }

    /// <summary>摆放方式（默认 Uniform 等比居中）。</summary>
    public Stretch Stretch { get; init; } = Stretch.Uniform;

    /// <summary>期望尺寸（含 Modifier 的 SizeElement 时由约束决定，此为自然尺寸替代）。</summary>
    public Size? DesiredSize { get; init; }

    /// <summary>无障碍内容描述。</summary>
    public string? ContentDescription { get; init; }
}

/// <summary>
/// 矢量图元素（对应 Compose 的 <c>Icon(ImageVector)</c>）：持有 <see cref="VectorImage"/>（Core 数据），
/// 固有尺寸为它自带的自然尺寸，Stretch 决定摆放，TintColor 非空时整体染色。
/// </summary>
public sealed record VectorImageElement : Element
{

    /// <summary>矢量图数据（不可变，跨帧复用同一引用）。</summary>
    public required VectorImage Image { get; init; }

    /// <summary>摆放方式（默认 Uniform 等比居中）。</summary>
    public Stretch Stretch { get; init; } = Stretch.Uniform;

    /// <summary>整体染色（为空时用矢量图自带的着色）。</summary>
    public Color? TintColor { get; init; }

    /// <summary>期望尺寸（缺省取矢量图固有尺寸）。</summary>
    public Size? DesiredSize { get; init; }

    /// <summary>无障碍内容描述。</summary>
    public string? ContentDescription { get; init; }
}


/// <summary>
/// 数值步进框元素（对应 WinUI <c>NumberBox</c>）：文本可直接编辑，
/// 右侧双箭头与 ↑/↓ 步进，Value 受控并钳到 [Min, Max]。
/// 仅供 <see cref="NumberBox"/> 壳内部使用，不再作为公开控件面暴露（§7 去重：只保留 NumberBox）。
/// </summary>
internal sealed record NumericUpDown : Element
{

    /// <summary>当前值（受控）。</summary>
    public required float Value { get; init; }

    /// <summary>值变化回调（参数为期望的新值）。</summary>
    public required Action<float> OnValueChange { get; init; }

    /// <summary>最小值（默认 0；须小于 Max）。</summary>
    public float Min { get; init; }

    /// <summary>最大值（默认 100；须大于 Min）。</summary>
    public float Max { get; init; } = 100f;

    /// <summary>步长（默认 1；须大于 0）。</summary>
    public float Step { get; init; } = 1f;

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>期望宽度（默认 160）。</summary>
    public double Width { get; init; } = 160;

    /// <summary>文本样式（未指定字段继承环境样式，最终回落见 TextStyle.ResolveFallbacks）。</summary>
    public TextStyle Style { get; init; }

    /// <summary>步进按钮放置模式（默认 Compact；Inline/Hidden 见 <see cref="NumberBoxSpinButtonPlacementMode"/>）。</summary>
    public NumberBoxSpinButtonPlacementMode SpinButtonPlacementMode { get; init; } =
        NumberBoxSpinButtonPlacementMode.Compact;
}


/// <summary>
/// 月历网格元素（对应 WinUI <c>CalendarView</c> 单月视图）：42 格由节点自持生成，
/// 协调器跳过其子层；一般经 <see cref="DatePicker"/> 的 Popup 内容使用。
/// </summary>
public sealed record CalendarGrid : Element
{

    /// <summary>当前选中日期（受控）。</summary>
    public required DateOnly? SelectedDate { get; init; }

    /// <summary>今天（默认取系统当天）。</summary>
    public DateOnly? Today { get; init; }

    /// <summary>日期选定回调（参数为所选日期）。</summary>
    public required Action<DateOnly> OnDateSelected { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（未指定字段继承环境样式，最终回落见 TextStyle.ResolveFallbacks）。</summary>
    public TextStyle Style { get; init; }
}


/// <summary>
/// Date/Time 双钮飞层面元素（对应 WinUI <c>DatePickerFlyoutPresenter</c>/<c>TimePickerFlyoutPresenter</c>）：
/// 三列回绕轮选 + Accept/Dismiss 行；滚动只改待选值，Accept 才提交、Dismiss 只关闭。
/// 列子层由节点自持，协调器跳过其子层；一般经 <see cref="DatePicker"/>/<see cref="TimePicker"/> 的 Popup 内容使用。
/// </summary>
public sealed record DateTimePickerFlyoutPanel : Element
{
    /// <summary>日期模式（ true：日/月/年三轮；false：时/分/AM-PM 三轮）。</summary>
    public required bool IsDate { get; init; }

    /// <summary>日期模式初始待选日期（null 时取 <see cref="Today"/> 或系统当天）。</summary>
    public DateOnly? DateValue { get; init; }

    /// <summary>日期模式的「今天」参照（默认取系统当天）。</summary>
    public DateOnly? Today { get; init; }

    /// <summary>时间模式初始待选时刻。</summary>
    public TimeOnly TimeValue { get; init; }

    /// <summary>分钟步长（默认 1；须为正且整除 60）。</summary>
    public int MinuteStep { get; init; } = 1;

    /// <summary>Accept 提交回调（日期模式，参数为待选日期；时间模式忽略）。</summary>
    public required Action<DateOnly> OnDateAccepted { get; init; }

    /// <summary>Accept 提交回调（时间模式，参数为待选时刻；日期模式忽略）。</summary>
    public required Action<TimeOnly> OnTimeAccepted { get; init; }

    /// <summary>Dismiss 回调（只关闭、不提交）。</summary>
    public required Action OnDismissed { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（未指定字段继承环境样式，最终回落见 TextStyle.ResolveFallbacks）。</summary>
    public TextStyle Style { get; init; }

    /// <summary>打开沿计数（每次展开 +1）：变化即重置待选值并重播 ComboBox 式展开动画。</summary>
    public int OpenTick { get; init; }

    /// <summary>面板目标宽（选择头实际宽，0 表示模板默认宽）：节点内钳制到模板 Min/Max 区。</summary>
    public double PanelWidth { get; init; }

    /// <summary>共享打开进度动画（与飞层呈现器外层动画裁剪共用同一进度，背景/阴影/内容一同裁剪展开）。</summary>
    public Animatable<float, AnimationVector1D>? OpenAnimation { get; init; }
}

/// <summary>
/// 富文本行内元素（对应 Avalonia TextBlock 的 Inline 家族）：
/// <see cref="Run"/>（带样式文本）、<see cref="Span"/>（嵌套样式组）、<see cref="LineBreak"/>（强制换行）、
/// <see cref="InlineUIContainer"/>（行内容器）。样式为可选覆盖（SpanStyle：null 字段继承），
/// 与 <see cref="TextStyle"/> 的字段一一对应（字族/字重/字形/字号/颜色另有背景与装饰）。
/// </summary>
public abstract record RichInline;

/// <summary>一段带样式覆盖的文本（Style 缺省=继承上下文样式）。</summary>
public sealed record Run(string Text, SpanStyle Style = default, TextDecoration Decoration = TextDecoration.None) : RichInline;

/// <summary>给子行内统一施加样式覆盖的分组（嵌套语义：后代覆盖前代同字段）。</summary>
public sealed record Span(SpanStyle Style, IReadOnlyList<RichInline> Children, TextDecoration Decoration = TextDecoration.None) : RichInline;

/// <summary>强制换行。</summary>
public sealed record LineBreak : RichInline;

/// <summary>
/// 行内容器：Child 按量测尺寸占位参与排版（对应 Avalonia InlineUIContainer），
/// BaselineAlignment 决定占位框在行内的纵向对齐（缺省 TextCenter：对齐相邻文字中心）。
/// </summary>
public sealed record InlineUIContainer(Element Child, PlaceholderVerticalAlign BaselineAlignment = PlaceholderVerticalAlign.TextCenter) : RichInline;

/// <summary>
/// 行内超链接（对应 WinUI <c>Hyperlink</c> 内联）：默认强调色文字 + 下划线，Style 为其上叠加的增量覆盖。
/// 单击（按下未拖动）激活：<see cref="OnClick"/> 返回 true 视为已处理而不再导航；未处理且声明了
/// <see cref="NavigateUri"/> 时经宿主 URL 打开面导航。拖动越过阈值则转为选区拖选（点击不激活）。
/// </summary>
public sealed record Hyperlink(
    IReadOnlyList<RichInline> Children,
    string? NavigateUri = null,
    Func<bool>? OnClick = null,
    SpanStyle Style = default) : RichInline;

/// <summary>选区快照（范围 + 纯文本，行内容器贡献空文本）：供声明层刷新右键菜单复制态与执行复制。</summary>
public sealed record RichSelection(TextRange Range, string Text);

/// <summary>
/// 富文本面元素（<see cref="RichText"/> 函数组件的底层叶子）：行内模型 + 基础样式经工厂转入 RichTextNode，
/// 行内容器子元素由工厂按序物化为节点自持子层（协调器不接管，见 Reconciler 自持子层名单）。
/// </summary>
public sealed record RichTextSurface : Element
{
    /// <summary>行内内容序列。</summary>
    public required IReadOnlyList<RichInline> Inlines { get; init; }

    /// <summary>基础文本样式（已与环境样式合并；逐 Run/Span 覆盖在其上）。</summary>
    public TextStyle Style { get; init; }

    /// <summary>是否可选中（拖选/双击选词/Ctrl+A；关时节点不进 Tab 序也不响应选区手势）。</summary>
    public bool Selectable { get; init; } = true;

    /// <summary>选区变化回调（拖选过程每次变更都通知，含折叠为空时）。</summary>
    public Action<TextRange>? OnSelectionChanged { get; init; }

    /// <summary>节点就绪回调（工厂创建/更新时以 RichTextNode 实例调用，供菜单动作反查宿主节点）。</summary>
    internal Action<Node>? NodeCreated { get; init; }
}

/// <summary>
/// 富文本选区组：同一 MarkdownTextBlock 的多块 RichText 共享一个组——任意块上主按钮按下时
/// 组内其他块的选区被清除（单块 RichTextBlock 语义：整篇至多一处选区）。
/// 由 MarkdownText 渲染层经 UseMemo 创建并传给每块 RichText 的 SelectionGroup 参数。
/// </summary>
public sealed class RichTextSelectionGroup
{
    private readonly System.Collections.Generic.HashSet<RichTextNode> _nodes = new();

    internal void Register(RichTextNode node)
    {
        _nodes.Add(node);
        node.PressHandler = () => ClearExcept(node);
    }

    private void ClearExcept(RichTextNode keep)
    {
        foreach (var node in _nodes)
        {
            if (!ReferenceEquals(node, keep))
                node.ClearSelection();
        }
    }
}

/// <summary>
/// 滚动元素：单子节点可滚动视口。滚动状态必须长期持有（经钩子保存后传入），
/// 元素本身可丢弃；状态实例变化时按新状态重绑。
/// </summary>
public sealed record Scroll : Element
{

    public required ScrollState State { get; init; }

    public ScrollOrientation Orientation { get; init; } = ScrollOrientation.Vertical;

    /// <summary>横轴是否填满有界约束（默认 true；菜单面板等内容自适应宽场景设 false）。</summary>
    public bool FillCrossAxis { get; init; } = true;

    /// <summary>越界回弹效果；null 用内置弹簧效果，<c>IOverscrollEffect.None</c> 为硬钳制。</summary>
    public IOverscrollEffect? OverscrollEffect { get; init; }

    /// <summary>嵌套滚动连接（包裹本容器的逻辑滚动/飞行派发；null 无拦截）。</summary>
    public INestedScrollConnection? NestedScrollConnection { get; init; }

    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
}

/// <summary>
/// 虚拟列表元素（对应 Compose 的 <c>LazyColumn</c>/<c>LazyRow</c>）：
/// 只提供“第 i 项是什么”的工厂与项数读取，运行时只物化视口窗口内的项，
/// 窗口外不生成元素、不建节点。与滚动元素一样须长期持有 <see cref="State"/>。
/// 视口模式（M77）：主轴有界时自带滚动视口（独立）；主轴无界时借祖先滚动器/窗口的
/// 可见切片物化（内嵌，自身不滚动、定位委托祖先），任意层级套在滚动容器里都虚拟化。
/// </summary>
public sealed record LazyList : Element
{

    /// <summary>滚动状态（长期持有；窗口与尺寸缓存都挂在它上面）。</summary>
    public required LazyListState State { get; init; }

    /// <summary>当前项数。每次测量时读取，变化时尺寸缓存清空。</summary>
    public required Func<int> ItemCount { get; init; }

    /// <summary>按绝对索引生成第 i 项元素（仅窗口内的索引会被调用）。</summary>
    public required Func<int, Element> ItemFactory { get; init; }

    /// <summary>可选的项身份键（须跨重排稳定）：给了就写进项元素 Key，窗口滑动与数据重排时按 Key 复用节点；不给按绝对索引对位。</summary>
    public Func<int, object?>? KeySelector { get; init; }

    /// <summary>滚动方向。</summary>
    public ScrollOrientation Orientation { get; init; } = ScrollOrientation.Vertical;

    /// <summary>相邻项间距（像素）。</summary>
    public double Spacing { get; init; }

    /// <summary>可见区前后各额外物化并摆放的项数（对应 Compose 的 beyondBoundsItemCount，默认 0）；运动方向另有缓存窗口预取（见 LazyListNode）。</summary>
    public int BeyondBoundsItemCount { get; init; }

    /// <summary>越界回弹效果；null 用内置弹簧效果，<c>IOverscrollEffect.None</c> 为硬钳制。</summary>
    public IOverscrollEffect? OverscrollEffect { get; init; }

    /// <summary>嵌套滚动连接（包裹本容器的逻辑滚动/飞行派发；null 无拦截）。</summary>
    public INestedScrollConnection? NestedScrollConnection { get; init; }

    /// <summary>是否启用项动画（数据变化位移补间 + 新项淡入；默认关，对应 Compose 的 animateItem 列表级开关）。</summary>
    public bool AnimateItems { get; init; }
}

/// <summary>
/// 虚拟网格元素（对应 Compose 的 <c>LazyVerticalGrid</c>/<c>LazyHorizontalGrid</c>）：
/// 只提供泳道定义与“第 i 项是什么”的工厂，运行时只物化窗口内的项。状态须长期持有。
/// 视口模式同虚拟列表（M77）：主轴有界独立、无界内嵌借祖先切片。
/// </summary>
public sealed record LazyGrid : Element
{

    /// <summary>滚动状态（长期持有）。</summary>
    public required LazyGridState State { get; init; }

    /// <summary>泳道定义（Fixed/Adaptive/FixedSize）。</summary>
    public required GridCells Cells { get; init; }

    /// <summary>当前项数。每次测量时读取，变化时尺寸缓存清空。</summary>
    public required Func<int> ItemCount { get; init; }

    /// <summary>按绝对索引生成第 i 项元素（仅窗口内的索引会被调用）。</summary>
    public required Func<int, Element> ItemFactory { get; init; }

    /// <summary>可选的项身份键（跨重排稳定）：给了就写进项元素 Key。</summary>
    public Func<int, object?>? KeySelector { get; init; }

    /// <summary>滚动方向（Vertical 时泳道沿水平跨轴、行向下滚动）。</summary>
    public ScrollOrientation Orientation { get; init; } = ScrollOrientation.Vertical;

    /// <summary>行间间距（主轴，像素）。</summary>
    public double Spacing { get; init; }

    /// <summary>泳道间距（跨轴，像素）。</summary>
    public double CrossSpacing { get; init; }

    /// <summary>可见区前后额外物化并摆放的项数（默认 0）。</summary>
    public int BeyondBoundsItemCount { get; init; }

    /// <summary>每项跨道数选择器（按索引；null 全 1；超界值钳到当前泳道数）。</summary>
    public Func<int, int>? SpanSelector { get; init; }

    /// <summary>越界回弹效果；null 用内置弹簧效果。</summary>
    public IOverscrollEffect? OverscrollEffect { get; init; }

    /// <summary>嵌套滚动连接（包裹本容器的逻辑滚动/飞行派发；null 无拦截）。</summary>
    public INestedScrollConnection? NestedScrollConnection { get; init; }
}

/// <summary>
/// 瀑布流网格元素（对应 Compose 的 <c>LazyVerticalStaggeredGrid</c>/<c>LazyHorizontalStaggeredGrid</c>）：
/// 项依次装入最短泳道，运行时只物化窗口内的项。状态须长期持有。
/// 视口模式同虚拟列表（M77）：主轴有界独立、无界内嵌借祖先切片。
/// </summary>
public sealed record LazyStaggeredGrid : Element
{

    /// <summary>滚动状态（长期持有）。</summary>
    public required LazyStaggeredGridState State { get; init; }

    /// <summary>泳道定义（各道等宽；Fixed 最常用）。</summary>
    public required GridCells Cells { get; init; }

    /// <summary>当前项数。每次测量时读取，变化时尺寸缓存清空。</summary>
    public required Func<int> ItemCount { get; init; }

    /// <summary>按绝对索引生成第 i 项元素（仅窗口内的索引会被调用）。</summary>
    public required Func<int, Element> ItemFactory { get; init; }

    /// <summary>可选的项身份键（跨重排稳定）：给了就写进项元素 Key。</summary>
    public Func<int, object?>? KeySelector { get; init; }

    /// <summary>排列方向（Vertical 时泳道沿水平、项向下装箱）。</summary>
    public ScrollOrientation Orientation { get; init; } = ScrollOrientation.Vertical;

    /// <summary>同道项间距（主轴，像素）。</summary>
    public double Spacing { get; init; }

    /// <summary>泳道间距（跨轴，像素）。</summary>
    public double CrossSpacing { get; init; }

    /// <summary>可见区前后额外物化并摆放的项数（默认 0）。</summary>
    public int BeyondBoundsItemCount { get; init; }

    /// <summary>每项跨道数选择器（返回泳道数即整行；null 全 1）。</summary>
    public Func<int, int>? SpanSelector { get; init; }

    /// <summary>越界回弹效果；null 用内置弹簧效果。</summary>
    public IOverscrollEffect? OverscrollEffect { get; init; }

    /// <summary>嵌套滚动连接（包裹本容器的逻辑滚动/飞行派发；null 无拦截）。</summary>
    public INestedScrollConnection? NestedScrollConnection { get; init; }
}

/// <summary>
/// 分页元素（对应 Compose 的 <c>HorizontalPager</c>/<c>VerticalPager</c>）：
/// 只提供页数与“第 i 页是什么”的工厂，运行时只物化窗口页；松手/滚轮后吸附到页边界。状态须长期持有。
/// 分页不参与内嵌切片模式（页尺寸以自身视口为准），使用时须给有界主轴尺寸。
/// </summary>
public sealed record Pager : Element
{

    /// <summary>滚动状态（长期持有）。</summary>
    public required PagerState State { get; init; }

    /// <summary>当前页数。每次测量时读取。</summary>
    public required Func<int> PageCount { get; init; }

    /// <summary>按绝对索引生成第 i 页元素（仅窗口内的页会被调用）。</summary>
    public required Func<int, Element> PageContent { get; init; }

    /// <summary>可选的页身份键（跨重排稳定）：给了就写进页元素 Key。</summary>
    public Func<int, object?>? KeySelector { get; init; }

    /// <summary>翻页方向（默认水平）。</summary>
    public ScrollOrientation Orientation { get; init; } = ScrollOrientation.Horizontal;

    /// <summary>页尺寸策略（默认 Fill：页填满视口主轴）。</summary>
    public PageSize PageSize { get; init; } = PageSize.Fill;

    /// <summary>页间距（像素）。</summary>
    public double PageSpacing { get; init; }

    /// <summary>可见页前后额外物化并摆放的页数（默认 0）。</summary>
    public int BeyondBoundsPageCount { get; init; }

    /// <summary>低速释放的位置吸附阈值比例（默认 0.5）。</summary>
    public float SnapPositionalThreshold { get; init; } = 0.5f;

    /// <summary>吸附距离限制（null 用默认至多一页）。</summary>
    public IPagerSnapDistance? SnapDistance { get; init; }

    /// <summary>越界回弹效果；null 用内置弹簧效果。</summary>
    public IOverscrollEffect? OverscrollEffect { get; init; }

    /// <summary>嵌套滚动连接（包裹本容器的逻辑滚动/飞行派发；null 无拦截）。</summary>
    public INestedScrollConnection? NestedScrollConnection { get; init; }
}

/// <summary>
/// 浮层糖形态元素（对应 Compose 的 <c>Popup</c>）：零尺寸占位，自身节点挂 popup modifier，
/// 锚回落到**父级节点**矩形——须置于 Box 类裹锚容器内（与 Flyout 组装形态一致），与锚点内容同为父级子元素。
/// 精确到任意元素的场景请直接给元素挂 <see cref="PopupAnchorElement"/> modifier。
/// </summary>
public sealed record PopupContainer : Element
{

    /// <summary>是否打开（关闭时不测量、不拦截输入）。</summary>
    public required bool IsOpen { get; init; }

    /// <summary>浮层内容（打开时才进入弹窗树；装饰与阴影空间由内容自身提供）。</summary>
    public required Element Content { get; init; }

    /// <summary>放置模式（默认 Top：锚点下方、左边缘对齐）。</summary>
    public FlyoutPlacementMode PlacementMode { get; init; } = FlyoutPlacementMode.Top;

    /// <summary>自定义放置策略（可空）：返回内容左上角，系统不钳制。</summary>
    public PopupPlacementStrategy? PlacementStrategy { get; init; }

    /// <summary>居中项索引（ComboBox 非编辑原地展开对齐用；-1 关闭）。</summary>
    public int CenterItemIndex { get; init; } = -1;

    /// <summary>内容最大高度（像素；无上限为正无穷；口径为排除装饰的面板高度）。</summary>
    public double MaxPopupHeight { get; init; } = double.PositiveInfinity;

    /// <summary>装饰边距（默认零）：定位只按排除装饰的尺寸计算（装饰层由内容自带）。</summary>
    public Thickness DecorationInsets { get; init; } = Thickness.Zero;

    /// <summary>点锚点（父级本地坐标，右键菜单点击点；为空回落父级矩形）。</summary>
    public Point? AnchorPoint { get; init; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetX { get; init; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY { get; init; }

    /// <summary>轻触关闭（默认开，同时管外点与 Escape，对齐 WinUI `IsLightDismissEnabled`）。</summary>
    public bool IsLightDismissEnabled { get; init; } = true;

    /// <summary>请求关闭回调（外点/Escape，轻触关闭开启时）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>关闭完成回调（退场播完、真正关窗后触发一次）。</summary>
    public Action? OnClosed { get; init; }

    /// <summary>焦点陷阱（对话框语义；默认关）。</summary>
    public bool FocusTrapping { get; init; }

    /// <summary>默认按钮元素（对话框语义；可空，须为 Content 子树内的按钮组件元素）。</summary>
    public Element? DefaultButton { get; init; }
}
