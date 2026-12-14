using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;
using Controls = Reactor.Declarative.Controls;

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
                        Txt("HyperlinkButton / Hyperlink", 28, bold: true),
                        Muted("超链接按钮悬停显示下划线；内联链接带常下划线强调色文本。"),
                    }},
                new Section(null, null,
            "new Controls.HyperlinkButton(() => setClicks(clicks + 1), true, new Element[] { Text(\"超链接按钮\") }),\nnew Controls.Hyperlink(\"内联链接\", () => setClicks(clicks + 1))",
            DemoRow(
                new Controls.HyperlinkButton(() => setClicks(clicks + 1), true, new Element[] { Txt("超链接按钮") }),
                new Controls.Hyperlink("内联链接", () => setClicks(clicks + 1)))),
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
            "new Controls.ToggleButton(toggleOn, v => setToggleOn(v), true, new Element[] { Text(toggleOn ? \"已开\" : \"已关\") })",
            DemoRow(
                new Controls.ToggleButton(toggleOn, v => setToggleOn(v), true, new Element[] { Txt(toggleOn ? "已开" : "已关") }))),
                new Section(null, null,
            "new Controls.RepeatButton(() => setRepeatCount(repeatCount + 1), true, 400, 50, new Element[] { Text($\"连发 {repeatCount}\") })",
            DemoRow(
                new Controls.RepeatButton(() => setRepeatCount(repeatCount + 1), true, 400, 50, new Element[] { Txt($"连发 {repeatCount}") }))),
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
            "new Controls.DropDownButton(Text(\"下拉\"), true, null, Children: new Element[] { new Column {\n            Children = new Element[]\n            {\n                new Controls.DropdownMenuItem(() => setMenuChoice(\"选项甲\"), true, Children: new Element[] { Text(\"选项甲\") }),\n                new Controls.DropdownMenuItem(() => setMenuChoice(\"选项乙\"), true, Children: new Element[] { Text(\"选项乙\") }),\n        }} }),\nMuted($\"菜单选择：{menuChoice}\")",
            DemoRow(
                new Controls.DropDownButton(Txt("下拉"), true, null, Children: new Element[] { new Column {
                    Children = new Element[]
                    {
                        new Controls.DropdownMenuItem(() => setMenuChoice("选项甲"), true, Children: new Element[] { Txt("选项甲") }),
                        new Controls.DropdownMenuItem(() => setMenuChoice("选项乙"), true, Children: new Element[] { Txt("选项乙") }),
                    }} }),
                Muted($"菜单选择：{menuChoice}"))),
                new Section(null, null,
            "new Controls.SplitButton(() => setClicks(clicks + 1), Text(\"分离菜单内容\"), true, new Element[] { Text(\"主操作\") }),\nMuted($\"主操作点击：{clicks}\")",
            DemoRow(
                new Controls.SplitButton(() => setClicks(clicks + 1), Txt("分离菜单内容"), true, new Element[] { Txt("主操作") }),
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
            "new Controls.IconButton(() => setClicks(clicks + 1), true, new Element[] { Text(\"★\", 18) }),\nnew Controls.IconButton(() => setClicks(clicks + 1), true, new Element[] { Text(\"♥\", 18) })",
            DemoRow(
                new Controls.IconButton(() => setClicks(clicks + 1), true, new Element[] { Txt("★", 18) }),
                new Controls.IconButton(() => setClicks(clicks + 1), true, new Element[] { Txt("♥", 18) }))),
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
            "new Controls.Toggle(ToggleKind.Switch, switchOn, false, true, v => setSwitchOn(v)),\nnew Controls.Toggle(ToggleKind.Checkbox, checkOn, false, true, v => setCheckOn(v)),\nnew Controls.Toggle(ToggleKind.RadioButton, radioSel == 0, false, true, _ => setRadioSel(0)),\nnew Controls.Toggle(ToggleKind.RadioButton, radioSel == 1, false, true, _ => setRadioSel(1)),\nnew Controls.RadioButtons(new[] { \"甲\", \"乙\", \"丙\" }, groupSel, i => setGroupSel(i), Header: \"单选组\")",
            DemoRow(
                new Controls.Toggle(ToggleKind.Switch, switchOn, false, true, v => setSwitchOn(v)),
                new Controls.Toggle(ToggleKind.Checkbox, checkOn, false, true, v => setCheckOn(v)),
                new Controls.Toggle(ToggleKind.RadioButton, radioSel == 0, false, true, _ => setRadioSel(0)),
                new Controls.Toggle(ToggleKind.RadioButton, radioSel == 1, false, true, _ => setRadioSel(1)),
                new Controls.RadioButtons(new[] { "甲", "乙", "丙" }, groupSel, i => setGroupSel(i), Header: "单选组"))),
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
            "new Controls.Slider(sliderVal, v => setSliderVal(v), Min: 0f, Max: 100f),\nText($\"{sliderVal:0}\")",
            DemoRow(new Controls.Slider(sliderVal, v => setSliderVal(v), Min: 0f, Max: 100f), Txt($"{sliderVal:0}"))),
                new Section(null, null,
            "new Controls.RangeSlider(rangeStart, rangeEnd, (a, b) =>\n    {\n        setRangeStart(a);\n        setRangeEnd(b);\n    }, Min: 0f, Max: 100f),\nText($\"{rangeStart:0}–{rangeEnd:0}\")",
            DemoRow(new Controls.RangeSlider(rangeStart, rangeEnd, (a, b) =>
            {
                setRangeStart(a);
                setRangeEnd(b);
            }, Min: 0f, Max: 100f), Txt($"{rangeStart:0}–{rangeEnd:0}"))),
                new Section(null, null,
            "new Controls.RatingControl(ratingVal, v => setRatingVal(v)),\nText($\"评分 {ratingVal:0}\")",
            DemoRow(new Controls.RatingControl(ratingVal, v => setRatingVal(v)), Txt($"评分 {ratingVal:0}"))),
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
            "new Controls.ComboBox(\n    new[] { \"苹果\", \"香蕉\", \"橙子\", \"葡萄\", \"芒果\", \"草莓\" },\n    comboSel, i => setComboSel(i))",
            DemoRow(new Controls.ComboBox(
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
            "new Controls.TextBox(textVal, v => setTextVal(v), Placeholder: \"输入文本…\")\n    .Size(320, 34)",
            new Controls.TextBox(textVal, v => setTextVal(v), Placeholder: "输入文本…")
                .Size(320, 34)),
                new Section(null, null,
            "new Controls.PasswordBox(passVal, v => setPassVal(v), Placeholder: \"密码（掩码显示）\")\n    .Size(320, 34)",
            new Controls.PasswordBox(passVal, v => setPassVal(v), Placeholder: "密码（掩码显示）")
                .Size(320, 34)),
                new Section(null, null,
            "new Controls.TextBox(longVal, v => setLongVal(v), Placeholder: \"长文本…\")\n    .Size(220, 34)",
            new Controls.TextBox(longVal, v => setLongVal(v), Placeholder: "长文本…")
                .Size(220, 34)),
                new Section(null, null,
            "new Controls.TextBox(multiVal, v => setMultiVal(v), SingleLine: false)\n    .Size(320, 120)",
            new Controls.TextBox(multiVal, v => setMultiVal(v), SingleLine: false)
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
            "new Column {\n    Spacing = 6,\n    Children = new Element[]\n    {\n        new Controls.NumberBox(numberVal, v => setNumberVal(v), Header: \"紧凑 Compact\", Width: 200),\n        Muted($\"值：{numberVal:0}\"),\n}}",
            new Column {
                Spacing = 6,
                Children = new Element[]
                {
                    new Controls.NumberBox(numberVal, v => setNumberVal(v), Header: "紧凑 Compact", Width: 200),
                    Muted($"值：{numberVal:0}"),
                }}),
                new Section(null, null,
            "new Controls.NumberBox(numberVal, v => setNumberVal(v),\n    SpinButtonPlacementMode: NumberBoxSpinButtonPlacementMode.Inline, Width: 200),\nMuted($\"值：{numberVal:0}\")",
            DemoRow(
                new Controls.NumberBox(numberVal, v => setNumberVal(v),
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
            "new Controls.FilterChip(\"筛选\", chipSel, v => setChipSel(v))",
            DemoRow(
                new Controls.FilterChip("筛选", chipSel, v => setChipSel(v)))),
                new Section(null, null,
            "new Controls.AssistChip(\"辅助\", () => setChipSel(false))",
            DemoRow(
                new Controls.AssistChip("辅助", () => setChipSel(false)))),
                new Section(null, null,
            "new Controls.SuggestionChip(\"建议\", () => setChipSel(true))",
            DemoRow(
                new Controls.SuggestionChip("建议", () => setChipSel(true)))),
                new Section(null, null,
            "inputChipText == \"标记已选\"\n? new Controls.InputChip(inputChipText, OnClose: () => setInputChipText(\"已移除\"))\n: new Controls.AssistChip(\"恢复标签\", () => setInputChipText(\"标记已选\"))",
            DemoRow(
                inputChipText == "标记已选"
                    ? new Controls.InputChip(inputChipText, OnClose: () => setInputChipText("已移除"))
                    : new Controls.AssistChip("恢复标签", () => setInputChipText("标记已选")))),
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
            "new Controls.ColorPicker(pickerColor, c => setPickerColor(c)),\nMuted($\"当前：{pickerColor}\")",
            DemoRow(
                new Controls.ColorPicker(pickerColor, c => setPickerColor(c)),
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
            "new Controls.TextStyleProvider(new TextStyle(\"Consolas\", 20), new Element[]\n    {\n        DemoRow(\n            new Controls.Button(ButtonVariant.Filled, () => { }, true, false, new Element[] { Text(\"继承字体按钮\") }),\n            Text(\"本行亦为继承字体字号\")),\n})",
            new Controls.TextStyleProvider(new TextStyle("Consolas", 20), new Element[]
            {
                DemoRow(
                    new Controls.Button(ButtonVariant.Filled, () => { }, true, false, new Element[] { Txt("继承字体按钮") }),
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
            "new Controls.Button(ButtonVariant.Filled, () => setClicks(clicks + 1), true, false, new Element[] { Text($\"点我 +1 ({clicks})\") }),\nnew Controls.Button(ButtonVariant.Outlined, () => setClicks(0), true, false, new Element[] { Text(\"重置\") }),\nnew Controls.Button(ButtonVariant.Text, () => setClicks(clicks + 10), true, false, new Element[] { Text(\"微妙 +10\") })",
            DemoRow(
                new Controls.Button(ButtonVariant.Filled, () => setClicks(clicks + 1), true, false, new Element[] { Txt($"点我 +1 ({clicks})") }) ,
                new Controls.Button(ButtonVariant.Outlined, () => setClicks(0), true, false, new Element[] { Txt("重置") }),
                new Controls.Button(ButtonVariant.Text, () => setClicks(clicks + 10), true, false, new Element[] { Txt("微妙 +10") }))),
            }};
    }
}
