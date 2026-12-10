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
    Switch,
    Checkbox,
    RadioButton,
    Slider,
    RangeSlider,
    LinearProgress,
    CircularProgress,
    Tab,
    TabRow,
    Button,
    DropdownMenu,
    MenuItem,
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
    Scrollbar,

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

    public VerticalAlignment VerticalAlignment { get; init; } = VerticalAlignment.Top;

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
/// 开关元素（对应 Compose Material3 <c>Switch</c>）：受控选中态 + 切换回调。
/// </summary>
public sealed record SwitchElement : Element
{
    public override ElementKind Kind => ElementKind.Switch;

    /// <summary>当前选中状态（受控）。</summary>
    public required bool Checked { get; init; }

    /// <summary>切换回调（参数为期望的新状态）。</summary>
    public required Action<bool> OnCheckedChange { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// 复选框元素（对应 Compose Material3 <c>Checkbox</c>）：受控选中态 + 切换回调。
/// </summary>
public sealed record CheckboxElement : Element
{
    public override ElementKind Kind => ElementKind.Checkbox;

    /// <summary>当前选中状态（受控）。</summary>
    public required bool Checked { get; init; }

    /// <summary>切换回调（参数为期望的新状态）。</summary>
    public required Action<bool> OnCheckedChange { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>中间态（部分选中；默认否，激活时报告 true）。</summary>
    public bool Indeterminate { get; init; }
}

/// <summary>
/// 单选按钮元素（对应 Compose Material3 <c>RadioButton</c>）：受控选中态 + 选择回调；
/// 分组互斥由调用方状态管理（同 Compose）。
/// </summary>
public sealed record RadioButtonElement : Element
{
    public override ElementKind Kind => ElementKind.RadioButton;

    /// <summary>当前是否选中（受控）。</summary>
    public required bool Selected { get; init; }

    /// <summary>选择回调（点中时报告切换后状态；分组互斥由调用方据此切换）。</summary>
    public required Action<bool> OnSelectedChange { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// 滑杆元素（对应 Compose Material3 <c>Slider</c>）：受控值 + 变化/完成回调，
/// Steps 大于 0 时值吸附到等分档位。
/// </summary>
public sealed record SliderElement : Element
{
    public override ElementKind Kind => ElementKind.Slider;

    /// <summary>当前值（受控）。</summary>
    public required float Value { get; init; }

    /// <summary>值变化回调（参数为期望的新值）。</summary>
    public required Action<float> OnValueChange { get; init; }

    /// <summary>最小值（默认 0）。</summary>
    public float Min { get; init; }

    /// <summary>最大值（默认 1；须大于 Min）。</summary>
    public float Max { get; init; } = 1f;

    /// <summary>内部离散档位数（默认 0=连续）。</summary>
    public int Steps { get; init; }

    /// <summary>拖动结束/步进后的完成回调（可空）。</summary>
    public Action? OnValueChangeFinished { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// 双端滑杆元素（对应 Compose Material3 <c>RangeSlider</c>）：受控区间两端 + 变化/完成回调，
/// Steps 大于 0 时两端吸附等分档位、不得交叉。
/// </summary>
public sealed record RangeSliderElement : Element
{
    public override ElementKind Kind => ElementKind.RangeSlider;

    /// <summary>区间起始值（受控）。</summary>
    public required float StartValue { get; init; }

    /// <summary>区间结束值（受控）。</summary>
    public required float EndValue { get; init; }

    /// <summary>区间变化回调（参数为期望的 (start, end)）。</summary>
    public required Action<float, float> OnValueChange { get; init; }

    /// <summary>最小值（默认 0）。</summary>
    public float Min { get; init; }

    /// <summary>最大值（默认 1；须大于 Min）。</summary>
    public float Max { get; init; } = 1f;

    /// <summary>内部离散档位数（默认 0=连续）。</summary>
    public int Steps { get; init; }

    /// <summary>拖动结束/步进后的完成回调（可空）。</summary>
    public Action? OnValueChangeFinished { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;
}

/// <summary>
/// 线性进度元素（对应 Compose Material3 <c>LinearProgressIndicator</c>）：
/// Progress 为 0..1 的确定型分数，null 为不确定型动画。
/// </summary>
public sealed record LinearProgressElement : Element
{
    public override ElementKind Kind => ElementKind.LinearProgress;

    /// <summary>进度分数（null=不确定型）。</summary>
    public float? Progress { get; init; }
}

/// <summary>
/// 圆形进度元素（对应 Compose Material3 <c>CircularProgressIndicator</c>）：
/// Progress 为 0..1 的确定型分数，null 为不确定型动画。
/// </summary>
public sealed record CircularProgressElement : Element
{
    public override ElementKind Kind => ElementKind.CircularProgress;

    /// <summary>进度分数（null=不确定型）。</summary>
    public float? Progress { get; init; }
}

/// <summary>
/// 标签元素（对应 Compose Material3 <c>Tab</c>）：受控选中态 + 点击激活回调，
/// Children 为标签内容（通常单个文本）。
/// </summary>
public sealed record TabElement : Element
{
    public override ElementKind Kind => ElementKind.Tab;

    /// <summary>是否被选中（受控）。</summary>
    public required bool Selected { get; init; }

    /// <summary>激活回调（点击或聚焦后 Space/Enter 触发；可空）。</summary>
    public Action? OnClick { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>标签内容。</summary>
    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
}

/// <summary>
/// 标签行元素（对应 Compose Material3 <c>TabRow</c>）：行排 Tab 并组成选择组，
/// Children 应为 Tab 元素；选中状态由应用持有并分发给各 Tab。
/// </summary>
public sealed record TabRowElement : Element
{
    public override ElementKind Kind => ElementKind.TabRow;

    /// <summary>标签间距。</summary>
    public double Spacing { get; init; }

    /// <summary>行内标签。</summary>
    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
}

/// <summary>
/// 按钮元素（对应 Compose Material3 <c>Button</c>）：变体 + 点击回调 + 内容子节点。
/// </summary>
public sealed record ButtonElement : Element
{
    public override ElementKind Kind => ElementKind.Button;

    /// <summary>按钮变体（默认 Filled）。</summary>
    public ButtonVariant Variant { get; init; } = ButtonVariant.Filled;

    /// <summary>激活回调（可空）。</summary>
    public Action? OnClick { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>是否默认按钮（对话框语义；默认否）：双描边绘制，浮层陷阱开启时 Enter 优先触发本按钮。</summary>
    public bool IsDefault { get; init; }

    /// <summary>按钮内容（通常单个文本）。</summary>
    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
}

/// <summary>
/// 菜单项元素（对应 Compose Material3 <c>DropdownMenuItem</c>）：点击激活回调 + 内容。
/// </summary>
public sealed record MenuItemElement : Element
{
    public override ElementKind Kind => ElementKind.MenuItem;

    /// <summary>激活回调（可空；通常选值并关闭菜单）。</summary>
    public Action? OnClick { get; init; }

    /// <summary>是否可操作（默认是）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>项内容（通常单个文本）。</summary>
    public IReadOnlyList<Element> Children { get; init; } = Array.Empty<Element>();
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

    /// <summary>菜单项（MenuItemElement 列表）。</summary>
    public IReadOnlyList<Element> Items { get; init; } = Array.Empty<Element>();

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }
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

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }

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

    /// <summary>请求关闭回调（外点/Escape；通常置 Expanded 为 false）。</summary>
    public Action? OnDismissRequest { get; init; }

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
/// 浮层元素（对应 Compose 的 <c>Popup</c>）：打开时在宿主内叠层显示 Content；须置于 Box 类叠层宿主中
/// （靠后子节点层级更高）。关闭由 <see cref="OnDismissRequest"/> 翻转 <see cref="IsOpen"/> 驱动。
/// </summary>
public sealed record PopupElement : Element
{
    public override ElementKind Kind => ElementKind.Popup;

    /// <summary>是否打开（关闭时不测量、不拦截输入）。</summary>
    public required bool IsOpen { get; init; }

    /// <summary>浮层内容（打开时才进入节点树）。</summary>
    public required Element Content { get; init; }

    /// <summary>内容摆放角（默认左上）。</summary>
    public PopupPlacement Placement { get; init; } = PopupPlacement.TopLeft;

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetX { get; init; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY { get; init; }

    /// <summary>点击内容外是否请求关闭（默认是）。</summary>
    public bool DismissOnOutsideClick { get; init; } = true;

    /// <summary>请求关闭回调（外点/Escape；通常翻转 IsOpen）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>焦点陷阱（对话框语义；默认关）：打开聚焦首项、Tab 内循环、关闭恢复原焦点。</summary>
    public bool FocusTrapping { get; init; }

    /// <summary>
    /// 默认按钮元素（对话框语义；可空）：须为 <see cref="Content"/> 子树内的 ButtonElement，
    /// 焦点陷阱开启时 Enter 优先触发它，打开沿优先聚焦它。
    /// </summary>
    public ButtonElement? DefaultButton { get; init; }
}

/// <summary>
/// 滚动条元素（对应 Compose Desktop 的 `VerticalScrollbar`/`HorizontalScrollbar`，样式取 WinUI ScrollBar）：
/// 与滚动容器并排放置并共享同一份 <see cref="State"/>，支持滑块拖动与轨道翻页。
/// 布局约定：沿滚动轴的长度应等于容器视口长度（同高/同宽），几何据此换算。
/// </summary>
public sealed record ScrollbarElement : Element
{
    public override ElementKind Kind => ElementKind.Scrollbar;

    /// <summary>绑定的滚动状态（与容器共用同一份；虚拟列表传其 LazyListState）。</summary>
    public required ScrollState State { get; init; }

    /// <summary>滚动条朝向。</summary>
    public ScrollOrientation Orientation { get; init; } = ScrollOrientation.Vertical;

    /// <summary>轴宽（像素，默认 12）；滑块在其内缩 2px。</summary>
    public double Thickness { get; init; } = 12;

    /// <summary>滑块颜色；null 用默认中灰。</summary>
    public Color? ThumbColor { get; init; }

    /// <summary>轨道颜色；null 用默认半透明。</summary>
    public Color? TrackColor { get; init; }

    /// <summary>可见性（默认 Visible 常显；Auto 滚动/悬停时显示，Hidden 隐藏且不占位）。</summary>
    public ScrollbarVisibility Visibility { get; init; } = ScrollbarVisibility.Visible;
}
