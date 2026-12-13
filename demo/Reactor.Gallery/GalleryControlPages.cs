using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>单控件页（§7.4 两级重构自分类页逐节抽取）：每控件独立页 = 其样例状态钩子 + 原 Section 全文。</summary>
public static partial class GalleryPages
{
    [Composable]
    public static Element ButtonControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Button", 28, bold: true),
                        Muted("强调 / 标准 / 微妙三变体，支持默认按钮（回车触发）与键盘空格激活。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Button(ButtonVariant.Filled, onClick, true, false, Text(\"保存\"))",
            DemoRow(
                ctx.Button(ButtonVariant.Filled, () => setClicks(clicks + 1), true, false, Txt($"点我 +1 ({clicks})")) ,
                ctx.Button(ButtonVariant.Outlined, () => setClicks(0), true, false, Txt("重置")),
                ctx.Button(ButtonVariant.Text, () => setClicks(clicks + 10), true, false, Txt("微妙 +10")))),
            },
        };
    }


    [Composable]
    public static Element HyperlinkControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("HyperlinkButton / Hyperlink", 28, bold: true),
                        Muted("超链接按钮悬停显示下划线；内联链接带常下划线强调色文本。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.HyperlinkButton(onClick, children: Text(\"帮助\"))",
            DemoRow(
                ctx.HyperlinkButton(() => setClicks(clicks + 1), true, Txt("超链接按钮")),
                ctx.Hyperlink("内联链接", () => setClicks(clicks + 1)))),
            },
        };
    }


    [Composable]
    public static Element ToggleButtonControlPage_Render(RenderContext ctx)
    {
        var (toggleOn, setToggleOn) = ctx.UseState(false);
        var (repeatCount, setRepeatCount) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ToggleButton / RepeatButton", 28, bold: true),
                        Muted("切换按钮保持选中态；重复按钮按住后按延迟+间隔连发。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.ToggleButton(checked, v => setChecked(v), children: ...)",
            DemoRow(
                ctx.ToggleButton(toggleOn, v => setToggleOn(v), true, Txt(toggleOn ? "已开" : "已关")),
                ctx.RepeatButton(() => setRepeatCount(repeatCount + 1), true, 400, 50, Txt($"连发 {repeatCount}")))),
            },
        };
    }


    [Composable]
    public static Element DropdownButtonControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("DropDownButton / SplitButton", 28, bold: true),
                        Muted("点击展开浮层内容；分离按钮主段执行、箭头段展开（内容选择后由调用方处理）。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
            },
        };
    }


    [Composable]
    public static Element IconButtonControlPage_Render(RenderContext ctx)
    {
        var (clicks, setClicks) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("IconButton", 28, bold: true),
                        Muted("透明底方形图标按钮，悬停/按下显示微妙底色。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.IconButton(onClick, children: icon)",
            DemoRow(
                ctx.IconButton(() => setClicks(clicks + 1), true, Txt("★", 18)),
                ctx.IconButton(() => setClicks(clicks + 1), true, Txt("♥", 18)))),
            },
        };
    }


    [Composable]
    public static Element SwitchesControlPage_Render(RenderContext ctx)
    {
        var (switchOn, setSwitchOn) = ctx.UseState(true);
        var (checkOn, setCheckOn) = ctx.UseState(false);
        var (radioSel, setRadioSel) = ctx.UseState(0);
        var (groupSel, setGroupSel) = ctx.UseState(1);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Switch / CheckBox / RadioButton / RadioButtons", 28, bold: true),
                        Muted("开关三件套（受控）与单选组（组头 + 纵向排列）。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.Switch(on, v => ...) / ctx.Checkbox(...) / ctx.RadioButtons(options, sel, cb)",
            DemoRow(
                ctx.Switch(switchOn, v => setSwitchOn(v)),
                ctx.Checkbox(checkOn, v => setCheckOn(v)),
                ctx.RadioButton(radioSel == 0, _ => setRadioSel(0)),
                ctx.RadioButton(radioSel == 1, _ => setRadioSel(1)),
                ctx.RadioButtons(new[] { "甲", "乙", "丙" }, groupSel, i => setGroupSel(i), header: "单选组"))),
            },
        };
    }


    [Composable]
    public static Element SlidersControlPage_Render(RenderContext ctx)
    {
        var (sliderVal, setSliderVal) = ctx.UseState(40f);
        var (rangeStart, setRangeStart) = ctx.UseState(20f);
        var (rangeEnd, setRangeEnd) = ctx.UseState(80f);
        var (ratingVal, setRatingVal) = ctx.UseState(3f);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Slider / RangeSlider / RatingControl", 28, bold: true),
                        Muted("滑杆拖动即回写；评分点击星位设分，方向键增减。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
            },
        };
    }


    [Composable]
    public static Element ComboboxControlPage_Render(RenderContext ctx)
    {
        var (comboSel, setComboSel) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ComboBox", 28, bold: true),
                        Muted("点选择头展开面板，选中项居中对齐展开；支持键盘方向与打字跳转。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.ComboBox(options, selected, i => ...)",
            DemoRow(ctx.ComboBox(
                new[] { "苹果", "香蕉", "橙子", "葡萄", "芒果", "草莓" },
                comboSel, i => setComboSel(i)))),
            },
        };
    }


    [Composable]
    public static Element TextFieldControlPage_Render(RenderContext ctx)
    {
        var (textVal, setTextVal) = ctx.UseState("Hello");
        var (passVal, setPassVal) = ctx.UseState("");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TextField / PasswordBox", 28, bold: true),
                        Muted("样式壳文本字段（边框/占位/密码掩码），Enter 回调经 onDone。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
            },
        };
    }


    [Composable]
    public static Element NumberBoxControlPage_Render(RenderContext ctx)
    {
        var (numberVal, setNumberVal) = ctx.UseState(42f);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("NumberBox", 28, bold: true),
                        Muted("数值框：步进钮三模式（紧凑并排常驻 / 内嵌竖排序时浮现），文本可编辑提交。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.NumberBox(value, v => ..., spinButtonPlacementMode: ...)",
            DemoRow(
                ctx.NumberBox(numberVal, v => setNumberVal(v), header: "紧凑 Compact", width: 180),
                ctx.NumberBox(numberVal, v => setNumberVal(v),
                    spinButtonPlacementMode: NumberBoxSpinButtonPlacementMode.Inline, width: 150),
                Muted($"值：{numberVal:0}"))),
            },
        };
    }


    [Composable]
    public static Element ChipControlPage_Render(RenderContext ctx)
    {
        var (chipSel, setChipSel) = ctx.UseState(false);
        var (inputChipText, setInputChipText) = ctx.UseState("标记已选");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Chip（芯片家族）", 28, bold: true),
                        Muted("筛选芯片切换选中（对勾 + 强调底）；输入芯片带关闭钮，关闭后换恢复钮。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.FilterChip(label, sel, v => ...) / ctx.InputChip(...)",
            DemoRow(
                ctx.FilterChip("筛选", chipSel, v => setChipSel(v)),
                ctx.AssistChip("辅助", () => setChipSel(false)),
                ctx.SuggestionChip("建议", () => setChipSel(true)),
                inputChipText == "标记已选"
                    ? ctx.InputChip(inputChipText, onClose: () => setInputChipText("已移除"))
                    : ctx.AssistChip("恢复标签", () => setInputChipText("标记已选")))),
            },
        };
    }


    [Composable]
    public static Element ColorPickerControlPage_Render(RenderContext ctx)
    {
        var (pickerColor, setPickerColor) = ctx.UseState(Color.FromRgb(0x2E, 0x7D, 0x32));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ColorPicker", 28, bold: true),
                        Muted("光谱拖动选饱和/明度 + 色相条 + 通道字段（Hex/R/G/B）同步回写。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.ColorPicker(color, c => ...)",
            DemoRow(
                ctx.ColorPicker(pickerColor, c => setPickerColor(c)),
                Muted($"当前：{pickerColor}"))),
            },
        };
    }


    [Composable]
    public static Element LocalTextStyleControlPage_Render(RenderContext ctx)
    {
        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("LocalTextStyle（环境样式）", 28, bold: true),
                        Muted("作用域内未指定字段逐级继承（Consolas 20)，自身指定胜出。"),
                    },
                },
                new GalleryPages.Section(null, null,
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


    [Composable]
    public static Element LazyListControlPage_Render(RenderContext ctx)
    {
        var lazyState = ctx.UseMemo(() => new LazyListState());

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("LazyList（虚拟列表）", 28, bold: true),
                        Muted("只物化视口窗口行；任意层级嵌套自动借祖先可视区切片（内嵌模式）。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
            },
        };
    }


    [Composable]
    public static Element LazyGridControlPage_Render(RenderContext ctx)
    {
        var gridState = ctx.UseMemo(() => new LazyGridState());

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("LazyGrid（虚拟网格）", 28, bold: true),
                        Muted("固定泳道虚拟网格，窗口外不建节点。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
            },
        };
    }


    [Composable]
    public static Element PagerControlPage_Render(RenderContext ctx)
    {
        var pagerState = ctx.UseMemo(() => new PagerState());
        var fixedPagerState = ctx.UseMemo(() => new PagerState());

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("Pager + PipsPager", 28, bold: true),
                        Muted("分页吸附滚动（Fill 页填满 / Fixed 固定页宽多浏览），指示点点击跳页；翻页与轮播统一走 Pager。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
            },
        };
    }


    [Composable]
    public static Element GridViewControlPage_Render(RenderContext ctx)
    {
        var (gridSel, setGridSel) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("GridView", 28, bold: true),
                        Muted("虚拟网格 + 选中同步与方向键导航（行列按 columns 走）。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.GridView(items, sel, i => ..., columns: 3)",
            DemoRow(
                ctx.GridView(new Element[]
                {
                    Txt("格一"), Txt("格二"), Txt("格三"),
                    Txt("格四"), Txt("格五"), Txt("格六"),
                    Txt("格七"), Txt("格八"), Txt("格九"),
                }, gridSel, i => setGridSel(i), columns: 3).Size(320, 240),
                Muted($"选中：{gridSel}"))),
            },
        };
    }


    [Composable]
    public static Element ListViewControlPage_Render(RenderContext ctx)
    {
        var (listSel, setListSel) = ctx.UseState(0);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("ListView / ListBox", 28, bold: true),
                        Muted("虚拟化列表 + 选中行同步与方向键选择（ListView 带行强调条，ListBox 为纯底选中）。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
            },
        };
    }


    [Composable]
    public static Element TreeViewControlPage_Render(RenderContext ctx)
    {
        var (treeHit, setTreeHit) = ctx.UseState("未选择");

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TreeView", 28, bold: true),
                        Muted("展开/收起子节点与节点选择。"),
                    },
                },
                new GalleryPages.Section(null, null,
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
    public static Element DatePickerControlPage_Render(RenderContext ctx)
    {
        var (dateOpen, setDateOpen) = ctx.UseState(false);
        var (pickedDate, setPickedDate) = ctx.UseState<DateOnly?>(DateOnly.FromDateTime(DateTime.Today));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("DatePicker（CalendarDatePicker）", 28, bold: true),
                        Muted("点选择头展开月历，点日期回写并关闭；展开后方向键移动、Space 选定。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.DatePicker(selected, open, toggle, onDateSelected, ...)",
            ctx.DatePicker(pickedDate, dateOpen, () => setDateOpen(!dateOpen), date =>
                {
                    setPickedDate(date);
                    setDateOpen(false);
                },
                onDismissRequest: () => setDateOpen(false),
                placeholder: "选择日期")),
            },
        };
    }


    [Composable]
    public static Element CalendarDatePickerControlPage_Render(RenderContext ctx)
    {
        var (calOpen, setCalOpen) = ctx.UseState(false);
        var (calPicked, setCalPicked) = ctx.UseState<DateOnly?>(null);

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("CalendarDatePicker", 28, bold: true),
                        Muted("日历日期选择：选中即回写并收起浮层。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.CalendarDatePicker(date, open, toggle, onDateSelected, ...)",
            ctx.CalendarDatePicker(calPicked, calOpen, () => setCalOpen(!calOpen),
                date =>
                {
                    setCalPicked(date);
                    setCalOpen(false);
                },
                onDismissRequest: () => setCalOpen(false),
                placeholder: "选择日期")),
            },
        };
    }


    [Composable]
    public static Element TimePickerControlPage_Render(RenderContext ctx)
    {
        var (timeOpen, setTimeOpen) = ctx.UseState(false);
        var (pickedTime, setPickedTime) = ctx.UseState(new TimeOnly(10, 30));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("TimePicker", 28, bold: true),
                        Muted("点选择头展开时分步进面板，步进即回写；展开后方向键按列步进、Space 确认。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.TimePicker(value, open, toggle, onValueChange, minuteStep: 15)",
            ctx.TimePicker(pickedTime, timeOpen, () => setTimeOpen(!timeOpen), value =>
                {
                    setPickedTime(value);
                    setTimeOpen(false);
                },
                onDismissRequest: () => setTimeOpen(false),
                minuteStep: 15)),
            },
        };
    }


    [Composable]
    public static Element CalendarViewControlPage_Render(RenderContext ctx)
    {
        var (calSelected, setCalSelected) = ctx.UseState<DateOnly?>(DateOnly.FromDateTime(DateTime.Today));

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        Txt("CalendarView", 28, bold: true),
                        Muted("月历视图元素面：选中日回写，打开行为由宿主（Popup 锚点）承担。"),
                    },
                },
                new GalleryPages.Section(null, null,
            "ctx.CalendarView(selected, d => ...)",
            DemoRow(ctx.CalendarView(calSelected, d => setCalSelected(d)))),
            },
        };
    }
}
