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
/// 下拉框组件（对应 WinUI3 <c>ComboBox</c>）：只读形态是选择头 + 居中对齐的菜单面板，
/// 可编辑形态是文本选择头 + 贴边下落的过滤菜单。内部只持有展开态，选择与文本均受控回写，
/// 与 ExposedDropdownElement 的区别是选中索引进 props（驱动居中对齐与选中高亮）且开闭自管。
/// </summary>
public class ComboBoxComponent : Component<ComboBoxProps>
{
    public override Element Render()
    {
        var (expanded, setExpanded) = UseState(false);
        var (closedTick, setClosedTick) = UseState(0);

        // 真正关闭收尾：浮层退场播完并关窗后经 OnClosed 计数到此，展开态以其为准同步为关。
        UseEffect(() =>
        {
            if (closedTick > 0)
                setExpanded(false);
        }, closedTick);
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

        void Select(string option)
        {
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
            setExpanded(false);
        }

        if (Props.IsEditable)
        {
            return new EditableExposedDropdownElement
            {
                Value = Props.Text ?? (valid ? options[Props.SelectedIndex] : string.Empty),
                OnValueChange = text =>
                {
                    Props.OnTextChange?.Invoke(text);
                    setExpanded(true);
                },
                Expanded = expanded,
                OnToggleExpand = () => setExpanded(!expanded),
                Options = options,
                OnSelect = Select,
                OnDismissRequest = () => setExpanded(false),
                OnClosed = () => setClosedTick(closedTick + 1),
                Width = Props.Width,
                Enabled = Props.Enabled,
                Style = style,
                MaxPopupHeight = maxPopupHeight,
            };
        }

        return new ExposedDropdownElement
        {
            Value = valid ? options[Props.SelectedIndex] : (Props.PlaceholderText ?? string.Empty),
            Expanded = expanded,
            OnToggleExpand = () => setExpanded(!expanded),
            Options = options,
            OnSelect = Select,
            OnDismissRequest = () => setExpanded(false),
            OnClosed = () => setClosedTick(closedTick + 1),
            SelectedIndex = valid ? Props.SelectedIndex : -1,
            // WinUI 非编辑形态无选中时中心项回落首项（研究笔记 :4789）。
            CenterItemIndex = valid ? Props.SelectedIndex : (options.Count > 0 ? 0 : -1),
            Width = Props.Width,
            Enabled = Props.Enabled,
            Style = style,
            MaxPopupHeight = maxPopupHeight,
        };
    }
}
