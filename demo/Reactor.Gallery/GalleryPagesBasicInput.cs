using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Reactor.Declarative.Controls;

namespace Reactor.Gallery;

/// <summary>单控件页（基础输入分类）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
    [Composable]
    public static Element HyperlinkControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("HyperlinkButton / HyperlinkText", 28, bold: true),
                        Muted("超链接按钮悬停显示下划线；文本型独立链接带常下划线强调色文本（行内超链接见 RichText 页）。"),
                    }},
                new Section(null, null,
            "new HyperlinkButton(() => setClicks(clicks + 1), true, new Element[] { Text(\"超链接按钮\") }),\nnew HyperlinkText(\"文本链接\", () => setClicks(clicks + 1))",
            DemoRow(
                new HyperlinkButton(() => setClicks(clicks + 1), true, new Element[] { Txt("超链接按钮") }),
                new HyperlinkText("文本链接", () => setClicks(clicks + 1)))),
            }};
    }

    [Composable]
    public static Element ToggleButtonControlPage_Render(RenderContext ctx)
    {
        var (toggleOn, setToggleOn) = ctx.UseState(false);
        var (repeatCount, setRepeatCount) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ToggleButton / RepeatButton", 28, bold: true),
                        Muted("切换按钮保持选中态；重复按钮按住后按延迟+间隔连发。"),
                    }},
                new Section(null, null,
            "new ToggleButton(toggleOn, v => setToggleOn(v), true, new Element[] { Text(toggleOn ? \"已开\" : \"已关\") })",
            DemoRow(
                new ToggleButton(toggleOn, v => setToggleOn(v), true, new Element[] { Txt(toggleOn ? "已开" : "已关") }))),
                new Section(null, null,
            "new RepeatButton(() => setRepeatCount(repeatCount + 1), true, 400, 50, new Element[] { Text($\"连发 {repeatCount}\") })",
            DemoRow(
                new RepeatButton(() => setRepeatCount(repeatCount + 1), true, 400, 50, new Element[] { Txt($"连发 {repeatCount}") }))),
            }};
    }

    [Composable]
    public static Element DropdownButtonControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("DropDownButton / SplitButton", 28, bold: true),
                        Muted("点击展开浮层内容；分离按钮主段执行、箭头段展开（内容选择后由调用方处理）。"),
                    }},
                new Section(null, null,
            "new DropDownButton(Text(\"下拉\"), true, null, Children: new Element[] { new Column {\n            Children = new Element[]\n            {\n                new DropdownMenuItem(() => setMenuChoice(\"选项甲\"), true, Children: new Element[] { Text(\"选项甲\") }),\n                new DropdownMenuItem(() => setMenuChoice(\"选项乙\"), true, Children: new Element[] { Text(\"选项乙\") }),\n        }} }),\nMuted($\"菜单选择：{menuChoice}\")",
            DemoRow(
                new DropDownButton(Txt("下拉"), true, null, Children: new Element[] { new Column {
                    Children = new Element[]
                    {
                        new DropdownMenuItem(() => setMenuChoice("选项甲"), true, Children: new Element[] { Txt("选项甲") }),
                        new DropdownMenuItem(() => setMenuChoice("选项乙"), true, Children: new Element[] { Txt("选项乙") }),
                    }} }),
                Muted($"菜单选择：{menuChoice}"))),
                new Section(null, null,
            "new SplitButton(() => setClicks(clicks + 1), Text(\"分离菜单内容\"), true, new Element[] { Text(\"主操作\") }),\nMuted($\"主操作点击：{clicks}\")",
            DemoRow(
                new SplitButton(() => setClicks(clicks + 1), Txt("分离菜单内容"), true, new Element[] { Txt("主操作") }),
                Muted($"主操作点击：{clicks}"))),
            }};
    }

    [Composable]
    public static Element IconButtonControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("IconButton", 28, bold: true),
                        Muted("透明底方形图标按钮，悬停/按下显示微妙底色。"),
                    }},
                new Section(null, null,
            "new IconButton(() => setClicks(clicks + 1), true, new Element[] { Text(\"★\", 18) }),\nnew IconButton(() => setClicks(clicks + 1), true, new Element[] { Text(\"♥\", 18) })",
            DemoRow(
                new IconButton(() => setClicks(clicks + 1), true, new Element[] { Txt("★", 18) }),
                new IconButton(() => setClicks(clicks + 1), true, new Element[] { Txt("♥", 18) }))),
            }};
    }

    [Composable]
    public static Element SwitchesControlPage_Render(RenderContext ctx)
    {
        var (switchOn, setSwitchOn) = ctx.UseState(true);
        var (checkOn, setCheckOn) = ctx.UseState(false);
        var (radioSel, setRadioSel) = ctx.UseState(0);
        var (groupSel, setGroupSel) = ctx.UseState(1);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Switch / CheckBox / RadioButton / RadioButtons", 28, bold: true),
                        Muted("开关三件套（受控）与单选组（组头 + 纵向排列）。"),
                    }},
                new Section(null, null,
            "new Toggle(ToggleKind.Switch, switchOn, false, true, v => setSwitchOn(v)),\nnew Toggle(ToggleKind.Checkbox, checkOn, false, true, v => setCheckOn(v)),\nnew Toggle(ToggleKind.RadioButton, radioSel == 0, false, true, _ => setRadioSel(0)),\nnew Toggle(ToggleKind.RadioButton, radioSel == 1, false, true, _ => setRadioSel(1)),\nnew RadioButtons(new[] { \"甲\", \"乙\", \"丙\" }, groupSel, i => setGroupSel(i), Header: \"单选组\")",
            DemoRow(
                new Toggle(ToggleKind.Switch, switchOn, false, true, v => setSwitchOn(v)),
                new Toggle(ToggleKind.Checkbox, checkOn, false, true, v => setCheckOn(v)),
                new Toggle(ToggleKind.RadioButton, radioSel == 0, false, true, _ => setRadioSel(0)),
                new Toggle(ToggleKind.RadioButton, radioSel == 1, false, true, _ => setRadioSel(1)),
                new RadioButtons(new[] { "甲", "乙", "丙" }, groupSel, i => setGroupSel(i), Header: "单选组"))),
            }};
    }

    [Composable]
    public static Element SlidersControlPage_Render(RenderContext ctx)
    {
        var (sliderVal, setSliderVal) = ctx.UseState(40f);
        var (rangeStart, setRangeStart) = ctx.UseState(20f);
        var (rangeEnd, setRangeEnd) = ctx.UseState(80f);
        var (ratingVal, setRatingVal) = ctx.UseState(3f);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Slider / RangeSlider / RatingControl", 28, bold: true),
                        Muted("滑杆拖动即回写；评分点击星位设分，方向键增减。"),
                    }},
                new Section(null, null,
            "new Slider(sliderVal, v => setSliderVal(v), Min: 0f, Max: 100f),\nText($\"{sliderVal:0}\")",
            DemoRow(new Slider(sliderVal, v => setSliderVal(v), Min: 0f, Max: 100f), Txt($"{sliderVal:0}"))),
                new Section(null, null,
            "new RangeSlider(rangeStart, rangeEnd, (a, b) =>\n    {\n        setRangeStart(a);\n        setRangeEnd(b);\n    }, Min: 0f, Max: 100f),\nText($\"{rangeStart:0}–{rangeEnd:0}\")",
            DemoRow(new RangeSlider(rangeStart, rangeEnd, (a, b) =>
            {
                setRangeStart(a);
                setRangeEnd(b);
            }, Min: 0f, Max: 100f), Txt($"{rangeStart:0}–{rangeEnd:0}"))),
                new Section(null, null,
            "new RatingControl(ratingVal, v => setRatingVal(v)),\nText($\"评分 {ratingVal:0}\")",
            DemoRow(new RatingControl(ratingVal, v => setRatingVal(v)), Txt($"评分 {ratingVal:0}"))),
            }};
    }

    [Composable]
    public static Element ComboboxControlPage_Render(RenderContext ctx)
    {
        var (comboSel, setComboSel) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ComboBox", 28, bold: true),
                        Muted("点选择头展开面板，选中项居中对齐展开；支持键盘方向与打字跳转。"),
                    }},
                new Section(null, null,
            "new ComboBox(\n    new[] { \"苹果\", \"香蕉\", \"橙子\", \"葡萄\", \"芒果\", \"草莓\" },\n    comboSel, i => setComboSel(i))",
            DemoRow(new ComboBox(
                new[] { "苹果", "香蕉", "橙子", "葡萄", "芒果", "草莓" },
                comboSel, i => setComboSel(i)))),
            }};
    }

    [Composable]
    public static Element TextFieldControlPage_Render(RenderContext ctx)
    {
        var (textVal, setTextVal) = ctx.UseState("Hello");
        var (passVal, setPassVal) = ctx.UseState("");
        var (longVal, setLongVal) = ctx.UseState("这是一段很长的单行文本用于演示横向溢出时光标跟随滚动到视口内");
        var (multiVal, setMultiVal) = ctx.UseState("多行模式自动换行、纵向滚动。\nWinUI TextBox 多行时右侧按需显示滚动条，单行模式永不显示滚动条（横向溢出仅内部滚动）。\n右键可打开编辑菜单：剪切、复制、粘贴、全选。");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TextBox / PasswordBox", 28, bold: true),
                        Muted("样式壳文本字段（边框/占位/密码掩码），Enter 回调经 onDone。"),
                    }},
                new Section(null, null,
            "new TextBox(textVal, v => setTextVal(v), Placeholder: \"输入文本…\")\n    .Size(320, 34)",
            new TextBox(textVal, v => setTextVal(v), Placeholder: "输入文本…")
                .Size(320, 34)),
                new Section(null, null,
            "new PasswordBox(passVal, v => setPassVal(v), Placeholder: \"密码（掩码显示）\")\n    .Size(320, 34)",
            new PasswordBox(passVal, v => setPassVal(v), Placeholder: "密码（掩码显示）")
                .Size(320, 34)),
                new Section(null, null,
            "new TextBox(longVal, v => setLongVal(v), Placeholder: \"长文本…\")\n    .Size(220, 34)",
            new TextBox(longVal, v => setLongVal(v), Placeholder: "长文本…")
                .Size(220, 34)),
                new Section(null, null,
            "new TextBox(multiVal, v => setMultiVal(v), SingleLine: false)\n    .Size(320, 120)",
            new TextBox(multiVal, v => setMultiVal(v), SingleLine: false)
                .Size(320, 120)),
            }};
    }

    [Composable]
    public static Element NumberBoxControlPage_Render(RenderContext ctx)
    {
        var (numberVal, setNumberVal) = ctx.UseState(42f);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("NumberBox", 28, bold: true),
                        Muted("数值框：步进钮三模式（紧凑并排常驻 / 内嵌竖排序时浮现），文本可编辑提交。"),
                    }},
                new Section(null, null,
            "new Column {\n    Spacing = 6,\n    Children = new Element[]\n    {\n        new NumberBox(numberVal, v => setNumberVal(v), Header: \"紧凑 Compact\", Width: 200),\n        Muted($\"值：{numberVal:0}\"),\n}}",
            new Column {
                Spacing = 6,
                Children = new Element[]
                {
                    new NumberBox(numberVal, v => setNumberVal(v), Header: "紧凑 Compact", Width: 200),
                    Muted($"值：{numberVal:0}"),
                }}),
                new Section(null, null,
            "new NumberBox(numberVal, v => setNumberVal(v),\n    SpinButtonPlacementMode: NumberBoxSpinButtonPlacementMode.Inline, Width: 200),\nMuted($\"值：{numberVal:0}\")",
            DemoRow(
                new NumberBox(numberVal, v => setNumberVal(v),
                    SpinButtonPlacementMode: NumberBoxSpinButtonPlacementMode.Inline, Width: 200),
                Muted($"值：{numberVal:0}"))),
            }};
    }

    [Composable]
    public static Element ChipControlPage_Render(RenderContext ctx)
    {
        var (chipSel, setChipSel) = ctx.UseState(false);
        var (inputChipText, setInputChipText) = ctx.UseState("标记已选");

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Chip（芯片家族）", 28, bold: true),
                        Muted("筛选芯片切换选中（对勾 + 强调底）；输入芯片带关闭钮，关闭后换恢复钮。"),
                    }},
                new Section(null, null,
            "new FilterChip(\"筛选\", chipSel, v => setChipSel(v))",
            DemoRow(
                new FilterChip("筛选", chipSel, v => setChipSel(v)))),
                new Section(null, null,
            "new AssistChip(\"辅助\", () => setChipSel(false))",
            DemoRow(
                new AssistChip("辅助", () => setChipSel(false)))),
                new Section(null, null,
            "new SuggestionChip(\"建议\", () => setChipSel(true))",
            DemoRow(
                new SuggestionChip("建议", () => setChipSel(true)))),
                new Section(null, null,
            "inputChipText == \"标记已选\"\n? new InputChip(inputChipText, OnClose: () => setInputChipText(\"已移除\"))\n: new AssistChip(\"恢复标签\", () => setInputChipText(\"标记已选\"))",
            DemoRow(
                inputChipText == "标记已选"
                    ? new InputChip(inputChipText, OnClose: () => setInputChipText("已移除"))
                    : new AssistChip("恢复标签", () => setInputChipText("标记已选")))),
            }};
    }

    [Composable]
    public static Element ColorPickerControlPage_Render(RenderContext ctx)
    {
        var (pickerColor, setPickerColor) = ctx.UseState(Color.FromRgb(0x2E, 0x7D, 0x32));

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ColorPicker", 28, bold: true),
                        Muted("光谱拖动选饱和/明度 + 色相条 + 通道字段（Hex/R/G/B）同步回写。"),
                    }},
                new Section(null, null,
            "new ColorPicker(pickerColor, c => setPickerColor(c)),\nMuted($\"当前：{pickerColor}\")",
            DemoRow(
                new ColorPicker(pickerColor, c => setPickerColor(c)),
                Muted($"当前：{pickerColor}"))),
            }};
    }

    [Composable]
    public static Element LocalTextStyleControlPage_Render(RenderContext ctx)
    {
        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("LocalTextStyle（环境样式）", 28, bold: true),
                        Muted("作用域内未指定字段逐级继承（Consolas 20)，自身指定胜出。"),
                    }},
                new Section(null, null,
            "new TextStyleProvider(new TextStyle(\"Consolas\", 20), new Element[]\n    {\n        DemoRow(\n            new Button(ButtonVariant.Filled, () => { }, true, false, new Element[] { Text(\"继承字体按钮\") }),\n            Text(\"本行亦为继承字体字号\")),\n})",
            new TextStyleProvider(new TextStyle("Consolas", 20), new Element[]
            {
                DemoRow(
                    new Button(ButtonVariant.Filled, () => { }, true, false, new Element[] { Txt("继承字体按钮") }),
                    Txt("本行亦为继承字体字号")),
            })),
            }};
    }

    [Composable]
    public static Element ButtonControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);

        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Button", 28, bold: true),
                        Muted("强调 / 标准 / 微妙三变体，支持默认按钮（回车触发）与键盘空格激活。"),
                    }},
                new Section(null, null,
            "new Button(ButtonVariant.Filled, () => setClicks(clicks + 1), true, false, new Element[] { Text($\"点我 +1 ({clicks})\") }),\nnew Button(ButtonVariant.Outlined, () => setClicks(0), true, false, new Element[] { Text(\"重置\") }),\nnew Button(ButtonVariant.Text, () => setClicks(clicks + 10), true, false, new Element[] { Text(\"微妙 +10\") })",
            DemoRow(
                new Button(ButtonVariant.Filled, () => setClicks(clicks + 1), true, false, new Element[] { Txt($"点我 +1 ({clicks})") }) ,
                new Button(ButtonVariant.Outlined, () => setClicks(0), true, false, new Element[] { Txt("重置") }),
                new Button(ButtonVariant.Text, () => setClicks(clicks + 10), true, false, new Element[] { Txt("微妙 +10") }))),
            }};
    }

    /// <summary>富文本页：Run/Span 嵌套样式 + 换行 + 行内容器（图标与按钮）混排，拖选后右键复制/全选。</summary>
    [Composable]
    public static Element RichTextControlPage_Render(RenderContext ctx)
    {
        var (linkNote, setLinkNote) = ctx.UseState<string?>(null);
        var theme = ThemeAmbient.Current;
        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("RichText（富文本）", 28, bold: true),
                        Muted("Run/Span 混排（Avalonia TextLayout 引擎排版）；拖选文本后右键复制、全选，双击选词、三击选行。"),
                    }},
                new Section(null, null,
            "new RichText(new RichInline[]\n{\n    new Run(\"Hello \"),\n    new Span(...),\n    new LineBreak(),\n    new InlineUIContainer(...),\n    new Hyperlink(new RichInline[] { new Run(\"链接\") }, NavigateUri: \"https://example.com\", OnClick: () => { /* 返回 true 已处理不导航 */ }),\n})",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new RichText(new RichInline[]
                    {
                        new Run("Hello "),
                        new Span(new SpanStyle(Weight: FontWeight.SemiBold, Color: theme.AccentTextFillColorPrimary), new RichInline[]
                        {
                            new Run("brave "),
                            new Span(new SpanStyle(Style: FontStyle.Italic), new RichInline[] { new Run("new") }),
                        }),
                        new LineBreak(),
                        new Run("second line "),
                        new InlineUIContainer(new Icon(IconImages.NavHome16)),
                        new Run(" with a "),
                        new InlineUIContainer(new Button(ButtonVariant.Outlined, () => { }, true, false, new Element[] { Txt("按钮") })),
                        new Run(" inline. Visit "),
                        new Hyperlink(new RichInline[] { new Run("the docs") },
                            NavigateUri: "https://example.com",
                            OnClick: () =>
                            {
                                setLinkNote("行内超链接被点击（OnClick 已处理，未跳转浏览器）");
                                return true;
                            }),
                        new Run(" or drag-select it."),
                    }),
                    Muted(linkNote ?? "点上方超链接试试（已处理不跳转；去掉 OnClick 则经宿主打开浏览器）。"),
                }}),
            }};
    }

    /// <summary>Markdown 页：子集解析（标题/段落/列表/引用/代码块/分隔线 + 强调/代码/链接行内）。</summary>
    [Composable]
    public static Element MarkdownTextControlPage_Render(RenderContext ctx)
    {
        var (mdLinkNote, setMdLinkNote) = ctx.UseState<string?>(null);
        return new Column {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Column {
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("MarkdownText", 28, bold: true),
                        Muted("Markdown 子集渲染：标题/列表/任务列表/引用/代码块/分隔线/表格 + 加粗/斜体/行内代码/链接。"),
                    }},
                new Section(null, null,
            "new MarkdownText(markdown, OnLinkClicked: url => { /* 返回 true 已处理不导航 */ })",
            new Column {
                Spacing = 8,
                Children = new Element[]
                {
                    new MarkdownText(
                        "# Title\n\n" +
                        "Para with **bold**, *italic*, `code`, [link](https://example.com) and ~~gone~~ text that wraps across lines in the sample area.\n\n" +
                        "- first item\n- second item\n  - nested item\n\n" +
                        "1. numbered one\n2. numbered two\n\n" +
                        "> quoted **text** here\n\n" +
                        "```\nvar x = 1;\nConsole.WriteLine(x);\n```\n\n---\n\nAfter the rule.\n\n" +
                        "| Name | Value |\n| :--- | ---: |\n| alpha | 1 |\n| beta | 22 |\n\n" +
                        "- [x] done task\n- [ ] todo task\n\n" +
                        "Setext heading\n---\n\nLast para.",
                        OnLinkClicked: url =>
                        {
                            setMdLinkNote($"Markdown 链接被点击：{url}（已处理，未跳转浏览器）");
                            return true;
                        }),
                    Muted(mdLinkNote ?? "点上方 [link] 试试（已处理不跳转；不传回调则经宿主打开浏览器）。"),
                }}),
            }};
    }
}
