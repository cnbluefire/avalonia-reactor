using System;
using System.Collections.Generic;

namespace Reactor.Core;

/// <summary>
/// 选择模式。对应 Android <c>AccessibilityNodeInfo.CollectionInfo</c> 的
/// <c>selectionMode</c>；Compose 的 <c>CollectionInfo</c> 没有这个字段，
/// Compose 的 Android 桥固定传 <c>SELECTION_MODE_NONE</c>。
///
/// UIA 的 <c>ISelectionProvider.CanSelectMultiple</c> 必须有来源，所以这里把它
/// 建模成显式语义键 <see cref="SemanticsProperties.SelectionMode"/>。未设置时，
/// 有 <see cref="SemanticsProperties.SelectableGroup"/> 视为单选，否则不可选。
/// </summary>
public enum SelectionMode
{
    /// <summary>集合里的项不可选择。</summary>
    None,

    /// <summary>同一时刻只能选中一项。</summary>
    Single,

    /// <summary>可以同时选中多项。</summary>
    Multiple,
}

/// <summary>
/// 单轴滚动状态。对应 Compose 的 <c>ScrollAxisRange</c>。
///
/// <see cref="Value"/> 是当前滚动偏移，<see cref="MaxValue"/> 是最大偏移，
/// <see cref="ReverseScrolling"/> 表示偏移 0 是否代表右/下。用委托而不是快照值，
/// 因为语义树重建时滚动位置可能已经变化；UIA 查询属性时会重新读取。
/// </summary>
public sealed class ScrollAxisRange
{
    /// <summary>创建一条轴的滚动状态；两个委托都必须非空。</summary>
    public ScrollAxisRange(
        Func<float> value,
        Func<float> maxValue,
        bool reverseScrolling = false)
    {
        ValueProvider = value ?? throw new ArgumentNullException(nameof(value));
        MaxValueProvider = maxValue ?? throw new ArgumentNullException(nameof(maxValue));
        ReverseScrolling = reverseScrolling;
    }

    /// <summary>读取当前滚动偏移。</summary>
    public float Value => ValueProvider();

    /// <summary>读取最大滚动偏移；Compose 允许返回正无穷表示尚未知。</summary>
    public float MaxValue => MaxValueProvider();

    /// <summary>为 true 时，偏移 0 代表右（水平）或下（垂直）。</summary>
    public bool ReverseScrolling { get; }

    /// <summary>当前偏移的委托；保留原始引用，便于桥接层按需重新读取。</summary>
    public Func<float> ValueProvider { get; }

    /// <summary>最大偏移的委托；保留原始引用，便于桥接层按需重新读取。</summary>
    public Func<float> MaxValueProvider { get; }

    public override string ToString() =>
        $"ScrollAxisRange(value={Value}, maxValue={MaxValue}, reverseScrolling={ReverseScrolling})";
}

/// <summary>
/// 滚动动作。对应 Compose 的 <c>SemanticsActions.ScrollBy</c>：
/// 参数是相对当前偏移的像素增量，返回 true 表示动作已处理。
/// </summary>
public delegate bool ScrollByAction(float x, float y);

/// <summary>
/// 按索引滚动。对应 Compose 的 <c>SemanticsActions.ScrollToIndex</c>。
/// UIA 没有对应的 provider，保留该键是为了和 Compose 的语义树对齐，
/// 后续列表控件可以自行消费。
/// </summary>
public delegate bool ScrollToIndexAction(int index);

/// <summary>
/// 设置可编辑文本。对应 Compose 的 <c>SemanticsActions.SetText</c>：
/// 参数是新文本，返回 true 表示已处理（通常经受控回调回写）。
/// </summary>
public delegate bool SetTextAction(string text);

/// <summary>
/// 设置范围进度。对应 Compose 的 <c>SemanticsActions.SetProgress</c>：
/// 参数是新值（节点内部钳制/吸附），返回 true 表示已处理。
/// </summary>
public delegate bool SetProgressAction(float value);

/// <summary>
/// 集合的行列信息。对应 Compose 的 <c>CollectionInfo</c>。
/// <see cref="RowCount"/> / <see cref="ColumnCount"/> 为 -1 表示数量未知
/// （例如懒加载列表只知道可见项）。
/// </summary>
public sealed record CollectionInfo(int RowCount, int ColumnCount);

/// <summary>
/// 集合项在集合里的位置。对应 Compose 的 <c>CollectionItemInfo</c>。
/// 索引从 0 开始，span 为占用的行/列数。
/// </summary>
public sealed record CollectionItemInfo(
    int RowIndex,
    int RowSpan,
    int ColumnIndex,
    int ColumnSpan);

/// <summary>
/// 范围进度信息。对应 Compose 的 <c>ProgressBarRangeInfo</c>（滑杆/进度条）；
/// <see cref="Steps"/> 为内部离散档位数（0 表示连续），&lt;see cref="SmallStep"/&gt; 为数值框步长
///（0 表示未设、桥接按范围百分之一），供桥接层换算 SmallChange。
/// </summary>
public sealed record ProgressBarRangeInfo(float Value, float Min, float Max, int Steps = 0, float SmallStep = 0);

/// <summary>
/// 滚动、集合与选择相关的语义键。和 <see cref="SemanticsProperties"/> 的其余键
/// 放在同一个 partial 类里，调用方仍然只看到 <c>SemanticsProperties</c>。
///
/// 合并策略沿用项目约定：
/// <list type="bullet">
/// <item>动作类（<c>ScrollBy</c>/<c>ScrollToIndex</c>/多选动作）容器优先；</item>
/// <item><c>SelectableGroup</c> 父子任一为 true 即 true；</item>
/// <item>滚动状态和集合信息没有显式合并策略，父子重复时报错，避免静默丢失。</item>
/// </list>
/// </summary>
public static partial class SemanticsProperties
{
    /// <summary>水平滚动状态；对应 Compose 的 <c>HorizontalScrollAxisRange</c>。</summary>
    public static readonly SemanticsPropertyKey<ScrollAxisRange> HorizontalScrollAxisRange =
        new("HorizontalScrollAxisRange");

    /// <summary>垂直滚动状态；对应 Compose 的 <c>VerticalScrollAxisRange</c>。</summary>
    public static readonly SemanticsPropertyKey<ScrollAxisRange> VerticalScrollAxisRange =
        new("VerticalScrollAxisRange");

    /// <summary>滚动动作；对应 Compose 的 <c>SemanticsActions.ScrollBy</c>。容器优先。</summary>
    public static readonly SemanticsPropertyKey<ScrollByAction> ScrollBy =
        new("ScrollBy", (parent, child) => parent ?? child);

    /// <summary>按索引滚动；对应 Compose 的 <c>SemanticsActions.ScrollToIndex</c>。容器优先。</summary>
    public static readonly SemanticsPropertyKey<ScrollToIndexAction> ScrollToIndex =
        new("ScrollToIndex", (parent, child) => parent ?? child);

    /// <summary>可编辑文本（对应 Compose 的 <c>EditableText</c>）；与只读 Text 并存时以本值为准（UIA Value 模式）。</summary>
    public static readonly SemanticsPropertyKey<string> EditableText =
        new("EditableText");

    /// <summary>设置可编辑文本动作（对应 Compose 的 <c>SemanticsActions.SetText</c>）。容器优先。</summary>
    public static readonly SemanticsPropertyKey<SetTextAction> SetText =
        new("SetText", (parent, child) => parent ?? child);

    /// <summary>范围进度信息（对应 Compose 的 <c>ProgressBarRangeInfo</c>）。</summary>
    public static readonly SemanticsPropertyKey<ProgressBarRangeInfo> ProgressBarRangeInfo =
        new("ProgressBarRangeInfo");

    /// <summary>设置范围进度动作（对应 Compose 的 <c>SemanticsActions.SetProgress</c>）。容器优先。</summary>
    public static readonly SemanticsPropertyKey<SetProgressAction> SetProgress =
        new("SetProgress", (parent, child) => parent ?? child);

    /// <summary>集合行列信息；对应 Compose 的 <c>CollectionInfo</c>。</summary>
    public static readonly SemanticsPropertyKey<CollectionInfo> CollectionInfo =
        new("CollectionInfo");

    /// <summary>集合项位置；对应 Compose 的 <c>CollectionItemInfo</c>。</summary>
    public static readonly SemanticsPropertyKey<CollectionItemInfo> CollectionItemInfo =
        new("CollectionItemInfo");

    /// <summary>
    /// 可选组标记；对应 Compose 的 <c>SelectableGroup</c>。
    /// 它只表示“这些子项属于同一个单选组”，不携带选中状态。
    /// </summary>
    public static readonly SemanticsPropertyKey<bool> SelectableGroup =
        new("SelectableGroup", (parent, child) => parent || child);

    /// <summary>
    /// 选择模式；Compose 没有这个键，是 UIA 的补齐扩展。
    /// 未设置时：有 <see cref="SelectableGroup"/> 视为 <see cref="SelectionMode.Single"/>，
    /// 否则视为 <see cref="SelectionMode.None"/>。
    /// </summary>
    public static readonly SemanticsPropertyKey<SelectionMode> SelectionMode =
        new("SelectionMode", (parent, child) => parent);

    /// <summary>
    /// 加入多选的动作；Compose 没有对应键，是 UIA 的补齐扩展。
    /// 只有显式设置后，<c>ISelectionItemProvider.AddToSelection</c> 才会调用它。
    /// </summary>
    public static readonly SemanticsPropertyKey<Action> OnAddToSelection =
        new("OnAddToSelection", (parent, child) => parent ?? child);

    /// <summary>
    /// 移出多选的动作；Compose 没有对应键，是 UIA 的补齐扩展。
    /// 只有显式设置后，<c>ISelectionItemProvider.RemoveFromSelection</c> 才会调用它。
    /// </summary>
    public static readonly SemanticsPropertyKey<Action> OnRemoveFromSelection =
        new("OnRemoveFromSelection", (parent, child) => parent ?? child);
}

/// <summary>
/// 集合项语义的自动赋予跟踪器（虚拟容器内部用）：为物化项维护 <see cref="CollectionItemInfo"/>，
/// 项在窗口间复用时随索引更新；项元素自设的 CollectionItemInfo 视为用户值、永不覆盖。
/// </summary>
internal sealed class CollectionItemSemanticsTracker
{
    private readonly Dictionary<Node, CollectionItemInfo> _ours = new();
    private readonly HashSet<Node> _userOwned = new();

    public void Update(Node item, CollectionItemInfo info)
    {
        if (_userOwned.Contains(item))
            return;

        var semantics = item.Modifiers.Find<Semantics>();
        if (semantics is null)
        {
            semantics = new Semantics();
            // 集合项语义不影响量测：挂钉只失效绘制（量测期挂钉会把刚测好的项打回失效）。
            item.Modifiers.AddPinnedWithoutMeasureInvalidation(semantics);
        }

        var current = semantics.CollectionItemInfo;
        if (current is not null && (!_ours.TryGetValue(item, out var ours) || current != ours))
        {
            _userOwned.Add(item);
            return;
        }

        semantics.CollectionItemInfo = info;
        _ours[item] = info;
    }
}
