using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>Gallery 页面（函数组件）：每页一类控件的交互样例 + 代码片段。</summary>
public static partial class GalleryPages
{
    static Element Txt(string value, double size = 13, Color? color = null, bool bold = false) =>
        new Text
        {
            Value = value,
            Style = TextStyle.Default with
            {
                FontSize = size,
                Weight = bold ? FontWeight.SemiBold : FontWeight.Normal,
                Color = color ?? ThemeAmbient.Peek.TextFillColorPrimary,
            },
        };

    static Element Muted(string value) =>
        Txt(value, 12, ThemeAmbient.Peek.TextFillColorSecondary);

    [Composable]
    public static Element Section_Render(
        RenderContext ctx, string? title, string? description, string code, Element content)
    {
        var theme = ThemeAmbient.Peek;
        var children = new List<Element>();
        if (!string.IsNullOrEmpty(title))
            children.Add(Txt(title, 15, bold: true));

        // 样例盒（对照 reactor Gallery）：边框 + 圆角 + 内边距的活样例区。
        children.Add(new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                .Then(new PaddingElement(new Thickness(24, 24, 24, 24))),
            Children = new Element[] { content },
        });
        if (!string.IsNullOrEmpty(description))
            children.Add(Muted(description));
        children.Add(new GalleryPages.CodeBlock(code));

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 8,
            Children = children,
        };
    }

    /// <summary>源码折叠块（对照 reactor Gallery 的 Source code 区）：标题行 + Copy + 展开行号代码。</summary>
    [Composable]
    public static Element CodeBlock_Render(RenderContext ctx, string code)
    {
        var (expanded, setExpanded) = ctx.UseState(true);
        var scroll = ctx.UseMemo(() => new ScrollState());
        var theme = ThemeAmbient.Current;
        var lines = code.Split('\n');

        var rows = new List<Element>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var lineNo = i + 1;
            var line = lines[i];
            rows.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 12,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Modifier = Modifier.Empty.Then(new SizeElement(28, null)),
                        Children = new Element[] { Muted(lineNo.ToString()) },
                    },
                    new Text
                    {
                        Value = line.Length == 0 ? " " : line,
                        Style = TextStyle.Default with
                        {
                            FontFamily = "Consolas",
                            FontSize = 12,
                            Color = theme.TextFillColorPrimary,
                        },
                    },
                },
            });
        }

        var children = new List<Element>
        {
            new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Center,
                Children = new Element[]
                {
                    Txt("Source code", 13, bold: true),
                    new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch },
                    ctx.Button(ButtonVariant.Text, () => ctx.TrySetClipboardText(code), true, false, Txt("Copy", 12)),
                    ctx.IconButton(() => setExpanded(!expanded), true,
                        children: new Element[]
                        {
                            new Controls.Icon(expanded ? IconImages.ChevronDown8 : IconImages.ChevronRight8,
                                8, theme.TextFillColorSecondary, true),
                        }),
                },
            },
        };
        if (expanded)
        {
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty
                    .Then(new ClipElement(radius: CornerRadius.All(4)))
                    .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                    .Then(new PaddingElement(new Thickness(12, 8, 12, 8))),
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = scroll,
                        Orientation = ScrollOrientation.Horizontal,
                        Children = new Element[]
                        {
                            new Container { Layout = LayoutKind.Column, Spacing = 2, Children = rows },
                        },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 6,
            Children = children,
        };
    }

    static Element DemoRow(params Element[] children) =>
        new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = children,
        };

    [Composable]
    public static Element BasicsPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);
        var (toggleOn, setToggleOn) = ctx.UseState(false);
        var (repeatCount, setRepeatCount) = ctx.UseState(0);
        var (switchOn, setSwitchOn) = ctx.UseState(true);
        var (checkOn, setCheckOn) = ctx.UseState(false);
        var (radioSel, setRadioSel) = ctx.UseState(0);
        var (groupSel, setGroupSel) = ctx.UseState(1);
        var (sliderVal, setSliderVal) = ctx.UseState(40f);
        var (rangeStart, setRangeStart) = ctx.UseState(20f);
        var (rangeEnd, setRangeEnd) = ctx.UseState(80f);
        var (comboSel, setComboSel) = ctx.UseState(0);
        var (textVal, setTextVal) = ctx.UseState("Hello");
        var (passVal, setPassVal) = ctx.UseState("");
        var (ratingVal, setRatingVal) = ctx.UseState(3f);
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");
        var (numberVal, setNumberVal) = ctx.UseState(42f);
        var (chipSel, setChipSel) = ctx.UseState(false);
        var (inputChipText, setInputChipText) = ctx.UseState("标记已选");
        var (pickerColor, setPickerColor) = ctx.UseState(Color.FromRgb(0x2E, 0x7D, 0x32));

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 22,
            Children = new Element[]
            {
                Txt("基础输入", 22, bold: true),
                new GalleryPages.Section("Button",
                    "强调 / 标准 / 微妙三变体，支持默认按钮（回车触发）与键盘空格激活。",
                    "ctx.Button(ButtonVariant.Filled, onClick, true, false, Text(\"保存\"))",
                    DemoRow(
                        ctx.Button(ButtonVariant.Filled, () => setClicks(clicks + 1), true, false, Txt($"点我 +1 ({clicks})")) ,
                        ctx.Button(ButtonVariant.Outlined, () => setClicks(0), true, false, Txt("重置")),
                        ctx.Button(ButtonVariant.Text, () => setClicks(clicks + 10), true, false, Txt("微妙 +10")))),
                new GalleryPages.Section("HyperlinkButton / Hyperlink",
                    "超链接按钮悬停显示下划线；内联链接带常下划线强调色文本。",
                    "ctx.HyperlinkButton(onClick, children: Text(\"帮助\"))",
                    DemoRow(
                        ctx.HyperlinkButton(() => setClicks(clicks + 1), true, Txt("超链接按钮")),
                        ctx.Hyperlink("内联链接", () => setClicks(clicks + 1)))),
                new GalleryPages.Section("ToggleButton / RepeatButton",
                    "切换按钮保持选中态；重复按钮按住后按延迟+间隔连发。",
                    "ctx.ToggleButton(checked, v => setChecked(v), children: ...)",
                    DemoRow(
                        ctx.ToggleButton(toggleOn, v => setToggleOn(v), true, Txt(toggleOn ? "已开" : "已关")),
                        ctx.RepeatButton(() => setRepeatCount(repeatCount + 1), true, 400, 50, Txt($"连发 {repeatCount}")))),
                new GalleryPages.Section("DropDownButton / SplitButton",
                    "点击展开浮层内容；分离按钮主段执行、箭头段展开（内容选择后由调用方处理）。",
                    "ctx.DropDownButton(content: panel, children: Text(\"菜单\"))",
                    DemoRow(
                        ctx.DropDownButton(content: new Container
                        {
                            Layout = LayoutKind.Column,
                            Children = new Element[]
                            {
                                new Controls.DropdownMenuItem(() => setMenuChoice("选项甲"), true, Children: new Element[] { Txt("选项甲") }),
                                new Controls.DropdownMenuItem(() => setMenuChoice("选项乙"), true, Children: new Element[] { Txt("选项乙") }),
                            },
                        }, true, null, Txt("下拉")),
                        ctx.SplitButton(() => setClicks(clicks + 1), Txt("分离菜单内容"), true, Txt("主操作")),
                        Muted($"菜单选择：{menuChoice}"))),
                new GalleryPages.Section("IconButton",
                    "透明底方形图标按钮，悬停/按下显示微妙底色。",
                    "ctx.IconButton(onClick, children: icon)",
                    DemoRow(
                        ctx.IconButton(() => setClicks(clicks + 1), true, Txt("★", 18)),
                        ctx.IconButton(() => setClicks(clicks + 1), true, Txt("♥", 18)))),
                new GalleryPages.Section("Switch / CheckBox / RadioButton / RadioButtons",
                    "开关三件套（受控）与单选组（组头 + 纵向排列）。",
                    "ctx.Switch(on, v => ...) / ctx.Checkbox(...) / ctx.RadioButtons(options, sel, cb)",
                    DemoRow(
                        ctx.Switch(switchOn, v => setSwitchOn(v)),
                        ctx.Checkbox(checkOn, v => setCheckOn(v)),
                        ctx.RadioButton(radioSel == 0, _ => setRadioSel(0)),
                        ctx.RadioButton(radioSel == 1, _ => setRadioSel(1)),
                        ctx.RadioButtons(new[] { "甲", "乙", "丙" }, groupSel, i => setGroupSel(i), header: "单选组"))),
                new GalleryPages.Section("Slider / RangeSlider / RatingControl",
                    "滑杆拖动即回写；评分点击星位设分，方向键增减。",
                    "ctx.Slider(value, v => ..., min: 0f, max: 100f)",
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Spacing = 8,
                        Children = new Element[]
                        {
                            DemoRow(ctx.Slider(sliderVal, v => setSliderVal(v), min: 0f, max: 100f), Txt($"{sliderVal:0}")),
                            DemoRow(ctx.RangeSlider(rangeStart, rangeEnd, (a, b) =>
                            {
                                setRangeStart(a);
                                setRangeEnd(b);
                            }, min: 0f, max: 100f), Txt($"{rangeStart:0}–{rangeEnd:0}")),
                            DemoRow(ctx.RatingControl(ratingVal, v => setRatingVal(v)), Txt($"评分 {ratingVal:0}")),
                        },
                    }),
                new GalleryPages.Section("ComboBox",
                    "点选择头展开面板，选中项居中对齐展开；支持键盘方向与打字跳转。",
                    "ctx.ComboBox(options, selected, i => ...)",
                    DemoRow(ctx.ComboBox(
                        new[] { "苹果", "香蕉", "橙子", "葡萄", "芒果", "草莓" },
                        comboSel, i => setComboSel(i)))),
                new GalleryPages.Section("TextField / PasswordBox",
                    "样式壳文本字段（边框/占位/密码掩码），Enter 回调经 onDone。",
                    "ctx.TextField(value, v => ..., placeholder: \"输入…\")",
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Spacing = 8,
                        Children = new Element[]
                        {
                            ctx.TextField(textVal, v => setTextVal(v), placeholder: "输入文本…")
                                .Size(320, 34),
                            ctx.PasswordBox(passVal, v => setPassVal(v), placeholder: "密码（掩码显示）")
                                .Size(320, 34),
                        },
                    }),
                new GalleryPages.Section("NumberBox",
                    "数值框：步进钮三模式（紧凑并排常驻 / 内嵌竖排序时浮现），文本可编辑提交。",
                    "ctx.NumberBox(value, v => ..., spinButtonPlacementMode: ...)",
                    DemoRow(
                        ctx.NumberBox(numberVal, v => setNumberVal(v), header: "紧凑 Compact", width: 180),
                        ctx.NumberBox(numberVal, v => setNumberVal(v),
                            spinButtonPlacementMode: NumberBoxSpinButtonPlacementMode.Inline, width: 150),
                        Muted($"值：{numberVal:0}"))),
                new GalleryPages.Section("Chip（芯片家族）",
                    "筛选芯片切换选中（对勾 + 强调底）；输入芯片带关闭钮，关闭后换恢复钮。",
                    "ctx.FilterChip(label, sel, v => ...) / ctx.InputChip(...)",
                    DemoRow(
                        ctx.FilterChip("筛选", chipSel, v => setChipSel(v)),
                        ctx.AssistChip("辅助", () => setChipSel(false)),
                        ctx.SuggestionChip("建议", () => setChipSel(true)),
                        inputChipText == "标记已选"
                            ? ctx.InputChip(inputChipText, onClose: () => setInputChipText("已移除"))
                            : ctx.AssistChip("恢复标签", () => setInputChipText("标记已选")))),
                new GalleryPages.Section("ColorPicker",
                    "光谱拖动选饱和/明度 + 色相条 + 通道字段（Hex/R/G/B）同步回写。",
                    "ctx.ColorPicker(color, c => ...)",
                    DemoRow(
                        ctx.ColorPicker(pickerColor, c => setPickerColor(c)),
                        Muted($"当前：{pickerColor}"))),
                new GalleryPages.Section("LocalTextStyle（环境样式）",
                    "作用域内未指定字段逐级继承（Consolas 20)，自身指定胜出。",
                    "ctx.TextStyleProvider(new TextStyle(\"Consolas\", 20), children)",
                    ctx.TextStyleProvider(new TextStyle("Consolas", 20), new Element[]
                    {
                        DemoRow(
                            ctx.Button(ButtonVariant.Filled, () => { }, true, false, Txt("继承字体按钮")),
                            Txt("本行亦为继承字体字号")),
                    })),
            },
        };
    }

    static Element LazyRow(string text) =>
        new Container
        {
            Layout = LayoutKind.Box,
            Children = new Element[] { Txt(text) },
        }.Padding(8);

    [Composable]
    public static Element CollectionsPage_Render(RenderContext ctx)
    {
        var (gridSel, setGridSel) = ctx.UseState(0);
        var (listSel, setListSel) = ctx.UseState(0);
        var (treeHit, setTreeHit) = ctx.UseState("未选择");
        var lazyState = ctx.UseMemo(() => new LazyListState());
        var gridState = ctx.UseMemo(() => new LazyGridState());
        var pagerState = ctx.UseMemo(() => new PagerState());
        var fixedPagerState = ctx.UseMemo(() => new PagerState());

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 22,
            Children = new Element[]
            {
                Txt("集合", 22, bold: true),
                new GalleryPages.Section("LazyList（虚拟列表）",
                    "只物化视口窗口行；任意层级嵌套自动借祖先可视区切片（内嵌模式）。",
                    "new LazyList { State = state, ItemCount = () => 1000, ItemFactory = i => Row(i) }",
                    new Container
                    {
                        Layout = LayoutKind.Row,
                        Modifier = Modifier.Empty.Then(new SizeElement(332, 180)),
                        Children = new Element[]
                        {
                            new Container
                            {
                                Layout = LayoutKind.Box,
                                Modifier = Modifier.Empty.Then(new SizeElement(320, 180)).Then(new ClipElement(radius: CornerRadius.All(8))),
                                Children = new Element[]
                                {
                                    new LazyList
                                    {
                                        State = lazyState,
                                        ItemCount = () => 1000,
                                        ItemFactory = i => LazyRow($"虚拟行 {i + 1}"),
                                        KeySelector = i => i,
                                    },
                                },
                            },
                            ctx.Scrollbar(lazyState, visibility: ScrollbarVisibility.Auto),
                        },
                    }),
                new GalleryPages.Section("LazyGrid（虚拟网格）",
                    "固定泳道虚拟网格，窗口外不建节点。",
                    "new LazyGrid { Cells = GridCells.Fixed(3), ... }",
                    new Container
                    {
                        Layout = LayoutKind.Row,
                        Modifier = Modifier.Empty.Then(new SizeElement(332, 180)),
                        Children = new Element[]
                        {
                            new Container
                            {
                                Layout = LayoutKind.Box,
                                Modifier = Modifier.Empty.Then(new SizeElement(320, 180)).Then(new ClipElement(radius: CornerRadius.All(8))),
                                Children = new Element[]
                                {
                                    new LazyGrid
                                    {
                                        State = gridState,
                                        Cells = GridCells.Fixed(3),
                                        ItemCount = () => 1000,
                                        ItemFactory = i => LazyRow($"格 {i + 1}"),
                                        KeySelector = i => i,
                                    },
                                },
                            },
                            ctx.Scrollbar(gridState, visibility: ScrollbarVisibility.Auto),
                        },
                    }),
                new GalleryPages.Section("Pager + PipsPager",
                    "分页吸附滚动（Fill 页填满 / Fixed 固定页宽多浏览），指示点点击跳页；翻页与轮播统一走 Pager。",
                    "new Pager { State = pagerState, PageCount = ..., PageContent = ..., PageSize = PageSize.Fixed(180) }",
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Spacing = 8,
                        Children = new Element[]
                        {
                            new Container
                            {
                                Layout = LayoutKind.Box,
                                Modifier = Modifier.Empty.Then(new SizeElement(320, 120)).Then(new ClipElement(radius: CornerRadius.All(8))),
                                Children = new Element[]
                                {
                                    new Pager
                                    {
                                        State = pagerState,
                                        PageCount = () => 3,
                                        PageContent = i => new Container
                                        {
                                            Layout = LayoutKind.Box,
                                            HorizontalAlignment = HorizontalAlignment.Center,
                                            VerticalAlignment = VerticalAlignment.Center,
                                            Children = new Element[] { Txt($"第 {i + 1} 页", 18, bold: true) },
                                        },
                                    },
                                },
                            },
                            ctx.PipsPager(pagerState, pageCount: 3),
                            new Container
                            {
                                Layout = LayoutKind.Box,
                                Modifier = Modifier.Empty.Then(new SizeElement(420, 130)).Then(new ClipElement(radius: CornerRadius.All(8))),
                                Children = new Element[]
                                {
                                    new Pager
                                    {
                                        State = fixedPagerState,
                                        PageCount = () => 4,
                                        PageContent = i => new Container
                                        {
                                            Layout = LayoutKind.Box,
                                            HorizontalAlignment = HorizontalAlignment.Center,
                                            VerticalAlignment = VerticalAlignment.Center,
                                            Children = new Element[] { Txt($"页 {i + 1}", 18, bold: true) },
                                        },
                                        PageSize = PageSize.Fixed(180),
                                    },
                                },
                            },
                            ctx.PipsPager(fixedPagerState, pageCount: 4),
                        },
                    }),
                new GalleryPages.Section("GridView",
                    "虚拟网格 + 选中同步与方向键导航（行列按 columns 走）。",
                    "ctx.GridView(items, sel, i => ..., columns: 3)",
                    DemoRow(
                        ctx.GridView(new Element[]
                        {
                            Txt("格一"), Txt("格二"), Txt("格三"),
                            Txt("格四"), Txt("格五"), Txt("格六"),
                            Txt("格七"), Txt("格八"), Txt("格九"),
                        }, gridSel, i => setGridSel(i), columns: 3).Size(320, 240),
                        Muted($"选中：{gridSel}"))),
                new GalleryPages.Section("ListView / ListBox",
                    "虚拟化列表 + 选中行同步与方向键选择（ListView 带行强调条，ListBox 为纯底选中）。",
                    "ctx.ListView(items, sel, i => ...)",
                    DemoRow(
                        ctx.ListView(new Element[]
                        {
                            Txt("行甲"),
                            Txt("行乙"),
                            Txt("行丙"),
                            Txt("行丁"),
                        }, listSel, i => setListSel(i)).Size(220, 160),
                        ctx.ListBox(new Element[]
                        {
                            Txt("盒甲"),
                            Txt("盒乙"),
                            Txt("盒丙"),
                        }, listSel, i => setListSel(i)).Size(220, 160),
                        Muted($"选中：{listSel}"))),
                new GalleryPages.Section("TreeView",
                    "展开/收起子节点与节点选择。",
                    "ctx.TreeView(items, item => ...)",
                    DemoRow(
                        ctx.TreeView(new[]
                        {
                            new Controls.TreeItem("根节点", new[]
                            {
                                new Controls.TreeItem("子项一"),
                                new Controls.TreeItem("子项二"),
                            }),
                            new Controls.TreeItem("另一根"),
                        }, item => setTreeHit(item.Header)),
                        Muted($"选中节点：{treeHit}"))),
            },
        };
    }

    [Composable]
    public static Element DateTimePage_Render(RenderContext ctx)
    {
        var (dateOpen, setDateOpen) = ctx.UseState(false);
        var (pickedDate, setPickedDate) = ctx.UseState<DateOnly?>(DateOnly.FromDateTime(DateTime.Today));
        var (calOpen, setCalOpen) = ctx.UseState(false);
        var (calPicked, setCalPicked) = ctx.UseState<DateOnly?>(null);
        var (timeOpen, setTimeOpen) = ctx.UseState(false);
        var (pickedTime, setPickedTime) = ctx.UseState(new TimeOnly(10, 30));
        var (calSelected, setCalSelected) = ctx.UseState<DateOnly?>(DateOnly.FromDateTime(DateTime.Today));


        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 22,
            Children = new Element[]
            {
                Txt("日期与时间", 22, bold: true),
                new GalleryPages.Section("DatePicker（CalendarDatePicker）",
                    "点选择头展开月历，点日期回写并关闭；展开后方向键移动、Space 选定。",
                    "ctx.DatePicker(selected, open, toggle, onDateSelected, ...)",
                    ctx.DatePicker(pickedDate, dateOpen, () => setDateOpen(!dateOpen), date =>
                        {
                            setPickedDate(date);
                            setDateOpen(false);
                        },
                        onDismissRequest: () => setDateOpen(false),
                        placeholder: "选择日期")),
                new GalleryPages.Section("CalendarDatePicker",
                    "日历日期选择：选中即回写并收起浮层。",
                    "ctx.CalendarDatePicker(date, open, toggle, onDateSelected, ...)",
                    ctx.CalendarDatePicker(calPicked, calOpen, () => setCalOpen(!calOpen),
                        date =>
                        {
                            setCalPicked(date);
                            setCalOpen(false);
                        },
                        onDismissRequest: () => setCalOpen(false),
                        placeholder: "选择日期")),
                new GalleryPages.Section("TimePicker",
                    "点选择头展开时分步进面板，步进即回写；展开后方向键按列步进、Space 确认。",
                    "ctx.TimePicker(value, open, toggle, onValueChange, minuteStep: 15)",
                    ctx.TimePicker(pickedTime, timeOpen, () => setTimeOpen(!timeOpen), value =>
                        {
                            setPickedTime(value);
                            setTimeOpen(false);
                        },
                        onDismissRequest: () => setTimeOpen(false),
                        minuteStep: 15)),
                new GalleryPages.Section("CalendarView",
                    "月历视图元素面：选中日回写，打开行为由宿主（Popup 锚点）承担。",
                    "ctx.CalendarView(selected, d => ...)",
                    DemoRow(ctx.CalendarView(calSelected, d => setCalSelected(d)))),

            },
        };
    }
}
