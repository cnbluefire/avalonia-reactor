using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（日期时间分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
    [Composable]
    public static Element DatePickerControlPage_Render(RenderContext ctx)
    {
        var (dateOpen, setDateOpen) = ctx.UseState(false);
        var (pickedDate, setPickedDate) = ctx.UseState<DateOnly?>(DateOnly.FromDateTime(DateTime.Today));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("DatePicker（CalendarDatePicker）", 28, bold: true),
                        Muted("点选择头展开日/月/年滚轮飞层：滚动只改待选，Accept（勾）提交并关闭、Dismiss（叉）取消。"),
                    }},
                new Section(null, null,
            "new DatePicker(pickedDate, dateOpen, () => setDateOpen(!dateOpen), date =>\n    {\n        setPickedDate(date);\n        setDateOpen(false);\n    },\n    OnDismissRequest: () => setDateOpen(false),\n    Placeholder: \"选择日期\")",
            new DatePicker(pickedDate, dateOpen, () => setDateOpen(!dateOpen), date =>
                {
                    setPickedDate(date);
                    setDateOpen(false);
                },
                OnDismissRequest: () => setDateOpen(false),
                Placeholder: "选择日期")),
            }};
    }

    [Composable]
    public static Element CalendarDatePickerControlPage_Render(RenderContext ctx)
    {
        var (calOpen, setCalOpen) = ctx.UseState(false);
        var (calPicked, setCalPicked) = ctx.UseState<DateOnly?>(null);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("CalendarDatePicker", 28, bold: true),
                        Muted("日历日期选择：选中即回写并收起浮层。"),
                    }},
                new Section(null, null,
            "new CalendarDatePicker(calPicked, calOpen, () => setCalOpen(!calOpen),\n    date =>\n    {\n        setCalPicked(date);\n        setCalOpen(false);\n    },\n    OnDismissRequest: () => setCalOpen(false),\n    Placeholder: \"选择日期\")",
            new CalendarDatePicker(calPicked, calOpen, () => setCalOpen(!calOpen),
                date =>
                {
                    setCalPicked(date);
                    setCalOpen(false);
                },
                OnDismissRequest: () => setCalOpen(false),
                Placeholder: "选择日期")),
            }};
    }

    [Composable]
    public static Element TimePickerControlPage_Render(RenderContext ctx)
    {
        var (timeOpen, setTimeOpen) = ctx.UseState(false);
        var (pickedTime, setPickedTime) = ctx.UseState(new TimeOnly(10, 30));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TimePicker", 28, bold: true),
                        Muted("点选择头展开时/分/AM-PM 滚轮：连续滚动不关闭，Accept（勾）提交并关闭；方向键按列步进、Enter 确认。"),
                    }},
                new Section(null, null,
            "new TimePicker(pickedTime, timeOpen, () => setTimeOpen(!timeOpen), value =>\n    {\n        setPickedTime(value);\n        setTimeOpen(false);\n    },\n    OnDismissRequest: () => setTimeOpen(false),\n    MinuteStep: 15)",
            new TimePicker(pickedTime, timeOpen, () => setTimeOpen(!timeOpen), value =>
                {
                    setPickedTime(value);
                    setTimeOpen(false);
                },
                OnDismissRequest: () => setTimeOpen(false),
                MinuteStep: 15)),
            }};
    }

    [Composable]
    public static Element CalendarViewControlPage_Render(RenderContext ctx)
    {
        var (calSelected, setCalSelected) = ctx.UseState<DateOnly?>(DateOnly.FromDateTime(DateTime.Today));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("CalendarView", 28, bold: true),
                        Muted("月历视图元素面：选中日回写，打开行为由宿主（Popup 锚点）承担。"),
                    }},
                new Section(null, null,
            "new CalendarView(calSelected, d => setCalSelected(d))",
            DemoRow(new CalendarView(calSelected, d => setCalSelected(d)))),
            }};
    }
}
