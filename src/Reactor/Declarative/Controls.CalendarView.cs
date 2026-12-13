using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>日历视图（函数组件）：月历网格的元素面（打开行为由宿主 Popup 承担，见 DatePicker）。</summary>
public static partial class Controls
{
    [Composable]
    public static Element CalendarView_Render(
        RenderContext ctx, DateOnly? selectedDate, Action<DateOnly>? onDateSelected = null,
        DateOnly? today = null, bool enabled = true, TextStyle style = default)
    {
        return new CalendarGrid
        {
            SelectedDate = selectedDate,
            Today = today,
            OnDateSelected = date => onDateSelected?.Invoke(date),
            Enabled = enabled,
            Style = style,
        };
    }
}
