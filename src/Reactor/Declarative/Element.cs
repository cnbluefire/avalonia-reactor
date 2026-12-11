using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>元素类型。协调器用它判断“还是不是同一类东西”。</summary>
public enum ElementKind
{
    Container,
    Text,
    TextField,
    Image,
    VectorImage,
    DropdownMenu,
    ExposedDropdown,
    ExposedDropdownAnchor,
    EditableExposedDropdown,
    EditableExposedDropdownAnchor,
    NumericUpDown,
    DatePicker,
    CalendarGrid,
    TimePicker,
    TimePickerPanel,
    Scroll,
    LazyList,
    Grid,
    StaggeredGrid,
    Pager,
    Popup,

    /// <summary>有状态组件元素（子树边界：状态写只重渲染该组件子树，不触发整树重组合）。</summary>
    Component,
}

/// <summary>容器排列方式的声明式描述。</summary>
public enum LayoutKind
{
    None,
    Column,
    Row,
    Box,

    /// <summary>网格（轨道由 <see cref="ContainerElement.GridRows"/>/<see cref="ContainerElement.GridColumns"/> 定义，子项经 GridCell 修饰器定位）。</summary>
    Grid,

    /// <summary>画布绝对定位（子项经 CanvasPlacement 修饰器定位）。</summary>
    Canvas,

    /// <summary>Flex 弹性布局（方向/换行/主轴分布由 Flex* 属性定义，子项经 FlexItem 修饰器附加权重；FlowRow 即 Row+Wrap）。</summary>
    FlexBox,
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

/// <summary>
/// 一次渲染的不可变 UI 描述。它便宜、可丢弃、不保存运行时状态。
/// </summary>
public abstract record Element
{
    public ElementKey? Key { get; init; }

    /// <summary>
    /// 不可变 modifier 链。声明层只描述“要什么”，由 <see cref="NodeFactory"/> 交给
    /// <c>Node.Modifiers.Set</c> 创建或复用运行时节点。
    /// </summary>
    public Modifier Modifier { get; init; } = global::Reactor.Core.Modifier.Empty;

    public abstract ElementKind Kind { get; }
}

/// <summary>容器元素：声明排列方式、间距、内边距和对齐。</summary>
public sealed record ContainerElement : Element
{
    public override ElementKind Kind => ElementKind.Container;

    public LayoutKind Layout { get; init; } = LayoutKind.Box;

    public double Spacing { get; init; }

    public Thickness Padding { get; init; } = Thickness.Zero;

    public HorizontalAlignment HorizontalAlignment { get; init; } = HorizontalAlignment.Left;

    /// <summary>把量测最小宽/高透传给子层（组件包装与菜单行包装用：外层定宽时行根同步顶满，不断链在中间 Box）。</summary>
    public bool PropagateMinConstraints { get; init; }

    public VerticalAlignment VerticalAlignment { get; init; } = VerticalAlignment.Top;

    /// <summary>网格行轨道（仅 Layout=Grid 时用；空表示按子项放置推导全 Auto 行）。</summary>
    public IReadOnlyList<GridTrack> GridRows { get; init; } = Array.Empty<GridTrack>();

    /// <summary>网格列轨道（仅 Layout=Grid 时用；空表示按子项放置推导全 Auto 列）。</summary>
    public IReadOnlyList<GridTrack> GridColumns { get; init; } = Array.Empty<GridTrack>();

    /// <summary>Flex 主轴方向（仅 Layout=FlexBox 时用）。</summary>
    public FlexDirection FlexDirection { get; init; } = FlexDirection.Row;

    /// <summary>Flex 是否换行（仅 Layout=FlexBox 时用；Row+Wrap 即 FlowRow）。</summary>
    public bool FlexWrap { get; init; }

    /// <summary>Flex 主轴分布（仅 Layout=FlexBox 时用）。</summary>
    public FlexJustifyContent FlexJustify { get; init; } = FlexJustifyContent.Start;

    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
}

/// <summary>文本元素：只描述文本和样式，不包含整形结果。</summary>
public sealed record TextElement : Element
{
    public override ElementKind Kind => ElementKind.Text;

    public string Text { get; init; } = string.Empty;

    public TextStyle Style { get; init; } = TextStyle.Default;

    public double MaxWidth { get; init; } = double.PositiveInfinity;
}

/// <summary>
/// 文本输入元素（对应 Compose 的 <c>BasicTextField</c> 受控模型）：Value 由调用方持有，
/// 编辑经 <see cref="OnValueChange"/> 回写；光标/选区在节点内。单行（Enter 不插入换行）。
/// </summary>
public sealed record TextFieldElement : Element
{
    public override ElementKind Kind => ElementKind.TextField;

    /// <summary>当前文本（受控）。</summary>
    public required string Value { get; init; }

    /// <summary>文本变化回调（通常据此更新持有状态并回写 Value）。</summary>
    public required Action<string> OnValueChange { get; init; }

    /// <summary>空文本时的占位符。</summary>
    public string? Placeholder { get; init; }

    /// <summary>文本样式。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;

    /// <summary>是否可编辑（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>是否单行（默认是；多行时 Enter 插入换行、按宽换行并内部纵滚）。</summary>
    public bool SingleLine { get; init; } = true;

    /// <summary>密码模式（默认关）：显示掩码、复制/剪切禁用、语义只暴露掩码。</summary>
    public bool Password { get; init; }

    /// <summary>单行时按 Enter 的回调（为空时 Enter 不消费）。</summary>
    public Action? OnDone { get; init; }
}

/// <summary>
/// 图片元素（对应 Compose 的 <c>Image</c>）：持有后端图片句柄（Core 只认尺寸），
/// Stretch 决定在节点内的摆放；尺寸缺省取图片自然尺寸（DesiredSize 可覆盖）。
/// </summary>
public sealed record ImageElement : Element
{
    public override ElementKind Kind => ElementKind.Image;

    /// <summary>后端图片句柄（尺寸由它决定；业务侧用后端包构造，如 AvaloniaImage）。</summary>
    public required IImage Image { get; init; }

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
    public override ElementKind Kind => ElementKind.VectorImage;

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
/// 下拉菜单元素（对应 Compose Material3 <c>DropdownMenu</c>）：锚点元素 + 展开状态 +
/// 菜单项列表；协调器把它合成为锚点 + PopupElement（菜单容器为竖排面板），
/// 外点/Escape 经 <see cref="OnDismissRequest"/> 上报，展开由 <see cref="Expanded"/> 驱动。
/// </summary>
public sealed record DropdownMenuElement : Element
{
    public override ElementKind Kind => ElementKind.DropdownMenu;

    /// <summary>锚点元素（按钮等，通常自带展开切换逻辑）。</summary>
    public required Element Anchor { get; init; }

    /// <summary>是否展开（受控）。</summary>
    public required bool Expanded { get; init; }

    /// <summary>菜单项元素列表（通常为菜单项组件元素）。</summary>
    public IReadOnlyList<Element> Items { get; init; } = Array.Empty<Element>();

    /// <summary>摆放模式（默认 Top：锚点下方、左边缘对齐）。</summary>
    public FlyoutPlacementMode PlacementMode { get; init; } = FlyoutPlacementMode.Top;

    /// <summary>居中项索引（该项中心压住锚点中心；-1 关闭）。</summary>
    public int CenterItemIndex { get; init; } = -1;

    /// <summary>内容最大高度（像素；无上限为正无穷）。</summary>
    public double MaxPopupHeight { get; init; } = double.PositiveInfinity;

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>关闭完成回调（退场播完、真正关窗后触发一次）。</summary>
    public Action? OnClosed { get; init; }
}

/// <summary>
/// 下拉锚点元素（对应 Compose Material3 <c>ExposedDropdownMenuBox</c> 的选择头）：
/// 显示当前值与展开箭头，点击触发展开意图；一般经 <see cref="ExposedDropdownElement"/> 使用。
/// </summary>
public sealed record ExposedDropdownAnchorElement : Element
{
    public override ElementKind Kind => ElementKind.ExposedDropdownAnchor;

    /// <summary>当前显示文本。</summary>
    public required string Text { get; init; }

    /// <summary>是否展开（受控）。</summary>
    public required bool Expanded { get; init; }

    /// <summary>展开意图回调（可空）。</summary>
    public Action? OnClick { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>期望宽度（默认 200）。</summary>
    public double Width { get; init; } = 200;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;

    /// <summary>关闭态打字跳转选项表（协调器从所属选择器元素接线；为空不启用）。</summary>
    internal IReadOnlyList<string>? TypeAheadOptions { get; init; }

    /// <summary>打字跳转选中回写（参数为所选选项原文）。</summary>
    internal Action<string>? TypeAheadOnSelect { get; init; }
}

/// <summary>
/// 只读下拉选择器元素（对应 Compose Material3 <c>ExposedDropdownMenuBox</c> 只读形）：
/// 协调器把它合成为选择头锚点 + Popup 菜单（选项点击经 <see cref="OnSelect"/> 回写，
/// 通常同时收起），外点/Escape 经 <see cref="OnDismissRequest"/> 上报。
/// </summary>
public sealed record ExposedDropdownElement : Element
{
    public override ElementKind Kind => ElementKind.ExposedDropdown;

    /// <summary>当前显示文本（已选值或占位）。</summary>
    public required string Value { get; init; }

    /// <summary>是否展开（受控）。</summary>
    public required bool Expanded { get; init; }

    /// <summary>锚点展开意图回调（点击/键盘/语义动作触发，通常翻转 Expanded）。</summary>
    public required Action OnToggleExpand { get; init; }

    /// <summary>选项列表（字符串，点选后原样经 OnSelect 返回）。</summary>
    public required IReadOnlyList<string> Options { get; init; }

    /// <summary>选项选中回调（参数为所选字符串）。</summary>
    public required Action<string> OnSelect { get; init; }

    /// <summary>已选索引（>=0 时该项高亮；同时作居中对齐项，<see cref="CenterItemIndex"/> 可覆盖）。</summary>
    public int SelectedIndex { get; init; } = -1;

    /// <summary>居中对齐项索引（展开时该项中心压住锚点中心；-1 回落 <see cref="SelectedIndex"/>，仍为 -1 则普通下落）。</summary>
    public int CenterItemIndex { get; init; } = -1;

    /// <summary>内容最大高度（像素；无上限为正无穷）。</summary>
    public double MaxPopupHeight { get; init; } = double.PositiveInfinity;

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>关闭完成回调（退场播完、真正关窗后触发一次）。</summary>
    public Action? OnClosed { get; init; }

    /// <summary>期望宽度（默认 200）。</summary>
    public double Width { get; init; } = 200;

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;
}

/// <summary>
/// 可编辑下拉锚点元素（选择头内嵌文本框）：文本可直接编辑，点击箭头或按 ↓ 触发展开意图；
/// 一般经 <see cref="EditableExposedDropdownElement"/> 使用。
/// </summary>
public sealed record EditableExposedDropdownAnchorElement : Element
{
    public override ElementKind Kind => ElementKind.EditableExposedDropdownAnchor;

    /// <summary>当前文本（受控）。</summary>
    public required string Value { get; init; }

    /// <summary>文本变化回调（参数为新文本）。</summary>
    public required Action<string> OnValueChange { get; init; }

    /// <summary>是否展开（受控）。</summary>
    public required bool Expanded { get; init; }

    /// <summary>展开意图回调（可空）。</summary>
    public Action? OnToggleExpand { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>期望宽度（默认 200）。</summary>
    public double Width { get; init; } = 200;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;

    /// <summary>单行 Enter 提交回调（为空时 Enter 不消费）。</summary>
    public Action? OnDone { get; init; }
}

/// <summary>
/// 可编辑下拉选择器元素（对应 Compose Material3 <c>ExposedDropdownMenuBox</c> 可编辑形）：
/// 协调器把它合成为可编辑锚点 + Popup 菜单；菜单选项按当前输入过滤（子串、忽略大小写）；
/// 点击选项或 Enter 提交（有匹配时提交首项，否则提交当前原文），均经 <see cref="OnSelect"/>
/// 回写；外点/Escape 经 <see cref="OnDismissRequest"/> 上报。
/// </summary>
public sealed record EditableExposedDropdownElement : Element
{
    public override ElementKind Kind => ElementKind.EditableExposedDropdown;

    /// <summary>当前文本（受控）。</summary>
    public required string Value { get; init; }

    /// <summary>文本变化回调（参数为新文本，通常直接更新 Value 并展开菜单）。</summary>
    public required Action<string> OnValueChange { get; init; }

    /// <summary>是否展开（受控）。</summary>
    public required bool Expanded { get; init; }

    /// <summary>锚点展开意图回调（点击箭头/↓ 触发，通常翻转 Expanded）。</summary>
    public required Action OnToggleExpand { get; init; }

    /// <summary>选项列表（字符串全量；菜单按 <see cref="Value"/> 过滤显示，点击后原样经 OnSelect 返回）。</summary>
    public required IReadOnlyList<string> Options { get; init; }

    /// <summary>提交回调（参数为所提交字符串）。</summary>
    public required Action<string> OnSelect { get; init; }

    /// <summary>内容最大高度（像素；无上限为正无穷）。</summary>
    public double MaxPopupHeight { get; init; } = double.PositiveInfinity;

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>关闭完成回调（退场播完、真正关窗后触发一次）。</summary>
    public Action? OnClosed { get; init; }

    /// <summary>期望宽度（默认 200）。</summary>
    public double Width { get; init; } = 200;

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;
}

/// <summary>
/// 数值步进框元素（对应 WinUI <c>NumberBox</c>）：文本可直接编辑，
/// 右侧双箭头与 ↑/↓ 步进，Value 受控并钳到 [Min, Max]。
/// </summary>
public sealed record NumericUpDownElement : Element
{
    public override ElementKind Kind => ElementKind.NumericUpDown;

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

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;
}

/// <summary>
/// 日期选择器元素（对应 WinUI <c>CalendarDatePicker</c> 的只读选择形）：
/// 协调器把它合成为只读选择头锚点 + Popup 月历；点选日期经 <see cref="OnDateSelected"/>
/// 回写（通常同时收起），外点/Escape 经 <see cref="OnDismissRequest"/> 上报。
/// </summary>
public sealed record DatePickerElement : Element
{
    public override ElementKind Kind => ElementKind.DatePicker;

    /// <summary>当前选中日期（受控；为空时选择头显示占位文本）。</summary>
    public required DateOnly? SelectedDate { get; init; }

    /// <summary>是否展开（受控）。</summary>
    public required bool Expanded { get; init; }

    /// <summary>选择头展开意图回调（点击/Space/↓ 触发，通常翻转 Expanded）。</summary>
    public required Action OnToggleExpand { get; init; }

    /// <summary>日期选定回调（参数为所选日期）。</summary>
    public required Action<DateOnly> OnDateSelected { get; init; }

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>关闭完成回调（退场播完、真正关窗后触发一次）。</summary>
    public Action? OnClosed { get; init; }

    /// <summary>今天（默认取系统当天；测试可注入固定值）。</summary>
    public DateOnly? Today { get; init; }

    /// <summary>选择头占位文本（无选中时显示；默认空）。</summary>
    public string Placeholder { get; init; } = "";

    /// <summary>期望宽度（默认 200）。</summary>
    public double Width { get; init; } = 200;

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;
}

/// <summary>
/// 月历网格元素（对应 WinUI <c>CalendarView</c> 单月视图）：42 格由节点自持生成，
/// 协调器跳过其子层；一般经 <see cref="DatePickerElement"/> 的 Popup 内容使用。
/// </summary>
public sealed record CalendarGridElement : Element
{
    public override ElementKind Kind => ElementKind.CalendarGrid;

    /// <summary>当前选中日期（受控）。</summary>
    public required DateOnly? SelectedDate { get; init; }

    /// <summary>今天（默认取系统当天）。</summary>
    public DateOnly? Today { get; init; }

    /// <summary>日期选定回调（参数为所选日期）。</summary>
    public required Action<DateOnly> OnDateSelected { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;
}

/// <summary>
/// 时间选择器元素（对应 WinUI <c>TimePicker</c> 的只读选择形）：
/// 协调器把它合成为只读选择头锚点 + Popup 时分步进面板；步进/确认经 <see cref="OnValueChange"/>
/// 回写（通常同时收起），外点/Escape 经 <see cref="OnDismissRequest"/> 上报。
/// </summary>
public sealed record TimePickerElement : Element
{
    public override ElementKind Kind => ElementKind.TimePicker;

    /// <summary>当前值（受控）。</summary>
    public required TimeOnly Value { get; init; }

    /// <summary>是否展开（受控）。</summary>
    public required bool Expanded { get; init; }

    /// <summary>选择头展开意图回调（点击/Space/↓ 触发，通常翻转 Expanded）。</summary>
    public required Action OnToggleExpand { get; init; }

    /// <summary>值变化回调（参数为期望的新值；步进与 Space/Enter 确认均经此上报）。</summary>
    public required Action<TimeOnly> OnValueChange { get; init; }

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>关闭完成回调（退场播完、真正关窗后触发一次）。</summary>
    public Action? OnClosed { get; init; }

    /// <summary>分钟步长（默认 1；须为正且整除 60）。</summary>
    public int MinuteStep { get; init; } = 1;

    /// <summary>期望宽度（默认 200）。</summary>
    public double Width { get; init; } = 200;

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;
}

/// <summary>
/// 时间步进面板元素（对应 WinUI <c>TimePicker</c> 展开面板）：时分两列由节点自持生成，
/// 协调器跳过其子层；一般经 <see cref="TimePickerElement"/> 的 Popup 内容使用。
/// </summary>
public sealed record TimePickerPanelElement : Element
{
    public override ElementKind Kind => ElementKind.TimePickerPanel;

    /// <summary>当前值（受控）。</summary>
    public required TimeOnly Value { get; init; }

    /// <summary>值变化回调（参数为期望的新值）。</summary>
    public required Action<TimeOnly> OnValueChange { get; init; }

    /// <summary>分钟步长（默认 1；须为正且整除 60）。</summary>
    public int MinuteStep { get; init; } = 1;

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>文本样式（默认 <see cref="TextStyle.Default"/>）。</summary>
    public TextStyle Style { get; init; } = TextStyle.Default;
}

/// <summary>
/// 滚动元素：单子节点可滚动视口。滚动状态必须长期持有（经钩子保存后传入），
/// 元素本身可丢弃；状态实例变化时按新状态重绑。
/// </summary>
public sealed record ScrollElement : Element
{
    public override ElementKind Kind => ElementKind.Scroll;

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
/// </summary>
public sealed record LazyListElement : Element
{
    public override ElementKind Kind => ElementKind.LazyList;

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
/// </summary>
public sealed record LazyGridElement : Element
{
    public override ElementKind Kind => ElementKind.Grid;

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
/// </summary>
public sealed record LazyStaggeredGridElement : Element
{
    public override ElementKind Kind => ElementKind.StaggeredGrid;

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
/// </summary>
public sealed record PagerElement : Element
{
    public override ElementKind Kind => ElementKind.Pager;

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
public sealed record PopupElement : Element
{
    public override ElementKind Kind => ElementKind.Popup;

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
