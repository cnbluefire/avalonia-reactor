using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>
/// Gallery 两级目录（§7.4，对照 WinUI Gallery）：Home（分类卡片）→ 分类页（控件卡片）→ 单控件页。
/// 单控件页由分类页逐节抽取生成（GalleryControlPages{,2}.cs），标题/说明与原 Section 一致。
/// </summary>
public static partial class GalleryPages
{
    /// <summary>Gallery 分类（两级导航一级；键与旧页面键一致，导航 Tag 直接用键）。</summary>
    public sealed record GalleryCategory(string Key, string Label, string English);

    /// <summary>Gallery 控件条目（两级导航二级 + 卡片；键全表唯一）。</summary>
    public sealed record GalleryControl(string Key, string CategoryKey, string Label, string Description);

    public static readonly GalleryCategory[] Categories =
    {
        new("Basics", "基础输入", "Basic Input"),
        new("Collections", "集合", "Collections"),
        new("DateTime", "日期时间", "Date and Time"),
        new("Dialogs", "对话框与浮层", "Dialogs and Flyouts"),
        new("Layout", "布局与媒体", "Layout and Media"),
        new("Menus", "菜单", "Menus"),
        new("Navigation", "导航", "Navigation"),
        new("Status", "状态与信息", "Status and Info"),
    };

    public static readonly GalleryControl[] Controls =
    {
        // Basic Input
        new("button", "Basics", "Button", "强调 / 标准 / 微妙三变体，支持默认按钮（回车触发）与键盘空格激活。"),
        new("hyperlink", "Basics", "HyperlinkButton / Hyperlink", "超链接按钮悬停显示下划线；内联链接带常下划线强调色文本。"),
        new("toggle-button", "Basics", "ToggleButton / RepeatButton", "切换按钮保持选中态；重复按钮按住后按延迟+间隔连发。"),
        new("dropdown-button", "Basics", "DropDownButton / SplitButton", "点击展开浮层内容；分离按钮主段执行、箭头段展开（内容选择后由调用方处理）。"),
        new("icon-button", "Basics", "IconButton", "透明底方形图标按钮，悬停/按下显示微妙底色。"),
        new("switches", "Basics", "Switch / CheckBox / RadioButton / RadioButtons", "开关三件套（受控）与单选组（组头 + 纵向排列）。"),
        new("sliders", "Basics", "Slider / RangeSlider / RatingControl", "滑杆拖动即回写；评分点击星位设分，方向键增减。"),
        new("combobox", "Basics", "ComboBox", "点选择头展开面板，选中项居中对齐展开；支持键盘方向与打字跳转。"),
        new("text-field", "Basics", "TextField / PasswordBox", "样式壳文本字段（边框/占位/密码掩码），Enter 回调经 onDone。"),
        new("number-box", "Basics", "NumberBox", "数值框：步进钮三模式（紧凑并排常驻 / 内嵌竖排序时浮现），文本可编辑提交。"),
        new("chip", "Basics", "Chip（芯片家族）", "筛选芯片切换选中（对勾 + 强调底）；输入芯片带关闭钮，关闭后换恢复钮。"),
        new("color-picker", "Basics", "ColorPicker", "光谱拖动选饱和/明度 + 色相条 + 通道字段（Hex/R/G/B）同步回写。"),
        new("local-text-style", "Basics", "LocalTextStyle（环境样式）", "作用域内未指定字段逐级继承（Consolas 20)，自身指定胜出。"),
        // Collections
        new("lazy-list", "Collections", "LazyList（虚拟列表）", "只物化视口窗口行；任意层级嵌套自动借祖先可视区切片（内嵌模式）。"),
        new("lazy-grid", "Collections", "LazyGrid（虚拟网格）", "固定泳道虚拟网格，窗口外不建节点。"),
        new("pager", "Collections", "Pager + PipsPager", "分页吸附滚动（Fill 页填满 / Fixed 固定页宽多浏览），指示点点击跳页；翻页与轮播统一走 Pager。"),
        new("grid-view", "Collections", "GridView", "虚拟网格 + 选中同步与方向键导航（行列按 columns 走）。"),
        new("list-view", "Collections", "ListView / ListBox", "虚拟化列表 + 选中行同步与方向键选择（ListView 带行强调条，ListBox 为纯底选中）。"),
        new("tree-view", "Collections", "TreeView", "展开/收起子节点与节点选择。"),
        // Date and Time
        new("date-picker", "DateTime", "DatePicker（CalendarDatePicker）", "点选择头展开月历，点日期回写并关闭；展开后方向键移动、Space 选定。"),
        new("calendar-date-picker", "DateTime", "CalendarDatePicker", "日历日期选择：选中即回写并收起浮层。"),
        new("time-picker", "DateTime", "TimePicker", "点选择头展开时分步进面板，步进即回写；展开后方向键按列步进、Space 确认。"),
        new("calendar-view", "DateTime", "CalendarView", "月历视图元素面：选中日回写，打开行为由宿主（Popup 锚点）承担。"),
        // Dialogs and Flyouts
        new("flyout", "Dialogs", "Flyout", "通用浮层：面板在锚点下方展开，外点关闭。"),
        new("tooltip", "Dialogs", "Tooltip", "悬停约半秒显示提示，移出即隐。"),
        new("popup-container", "Dialogs", "PopupContainer", "糖形态浮层：零尺寸占位锚在父级矩形，须置于 Box 包裹容器中与锚点内容同级。"),
        new("content-dialog", "Dialogs", "ContentDialog", "模态对话框：居中、焦点陷阱、主按钮为默认按钮（Enter 触发）、Esc 关闭。"),
        new("teaching-tip", "Dialogs", "TeachingTip", "锚点教学卡片：标题/副标题/内容/操作钮，关闭钮请求收起。"),
        // Layout and Media
        new("card", "Layout", "Card", "卡面三变体：投影（Elevated）/ 填充（Filled）/ 描边（Outlined），可点击。"),
        new("expander", "Layout", "Expander", "标题行点按展开/收起内容区。"),
        new("uniform-grid", "Layout", "UniformGrid", "等分行列的均匀格子（列数可定，行自动均分）。"),
        new("split-view", "Layout", "SplitView", "窗格 + 内容拆分：紧凑内嵌（关时 48 推挤、开时全宽）；窗格内钮切换开合。"),
        new("title-bar", "Layout", "TitleBar", "标题栏：窗格切换/返回钮 + 图标标题副标题 + 头内容 + 标题栏按钮（回调面）。"),
        new("divider", "Layout", "Divider", "水平/垂直分割线（主题分隔色）。"),
        new("shapes", "Layout", "几何形状（Shapes）", "矩形/椭圆/折线/多边形/路径：填写与描边走通用路径原语，无专属节点。"),
        new("person-picture", "Layout", "PersonPicture / Badge", "圆形头像（单字缩写）与徽章（圆点/计数胶囊）。"),
        new("scroll", "Layout", "Scroll（ScrollView）", "可滚动视口与越界回弹，内容纵向排列。"),
        new("layout-basics", "Layout", "Grid / Flex（基础布局）", "Grid 轨道（Auto/Star/Pixel）与 Flex 增长权重、Canvas 绝对定位。"),
        // Menus
        new("context-menu", "Menus", "ContextMenu（右键菜单）", "框内右键（松手）在点击点展开；级联子菜单悬停展开，深层项点击回写并整链关闭。"),
        new("dropdown-menu", "Menus", "下拉菜单（锚点浮层）", "按钮展开菜单面板，选一项关闭；方向键/Space 可键盘选。"),
        new("menu-bar", "Menus", "MenuBar", "顶栏菜单：点顶层项展开下拉，选叶子回写并关闭。"),
        new("command-bar", "Menus", "CommandBar", "命令栏：主命令（图标+标签）与次命令溢出菜单。"),
        // Navigation
        new("navigation-bar", "Navigation", "NavigationBar", "底部导航：目标项图标胶囊 + 标签，选中态点亮。"),
        new("breadcrumb-bar", "Navigation", "BreadcrumbBar", "路径项点击回写索引，项间分隔箭头。"),
        new("selector-bar", "Navigation", "SelectorBar（三样式）", "同一控件三种视觉样式：胶囊（默认）/ 连体段（Segmented）/ 下划线标签行（TabRow，内容区随选中切换）。"),
        new("tab-view", "Navigation", "TabView", "可关闭标签页 + 新增按钮，内容随选中切换。"),
        new("navigation-view", "Navigation", "NavigationView", "导航窗格（展开/紧凑/极简按宽自动）+ 内容切换，窗格脚可放版本与脚项。"),
        // Status and Info
        new("progress", "Status", "ProgressBar / ProgressRing", "确定型按值填充；不确定型（null）自动播放。"),
        new("info-bar", "Status", "InfoBar", "四种严重程度：关闭按钮收起，可用按钮重新打开。"),
        new("snackbar", "Status", "Snackbar", "轻提示条：4 秒自动关闭，操作钮触发后收起。"),
    };

    public static GalleryControl[] ControlsOf(string categoryKey) => Controls.Where(c => c.CategoryKey == categoryKey).ToArray();

    public static Element CategoryIcon(RenderContext ctx, string categoryKey, double size = 16) =>
        ctx.Icon(categoryKey switch
        {
            "Collections" => IconImages.CatCollections16,
            "DateTime" => IconImages.CatDateTime16,
            "Dialogs" => IconImages.CatDialogs16,
            "Layout" => IconImages.CatLayout16,
            "Menus" => IconImages.CatMenus16,
            "Navigation" => IconImages.NavHamburger16,
            "Status" => IconImages.CatStatus16,
            _ => IconImages.CatBasicInput16,
        }, size);

    /// <summary>
    /// 分类卡 / 控件行卡共用表面（对照 reactor Gallery ControlCardGrid）：
    /// 圆角 + 边框 + 填充底 + 整卡可点；网格卡走 ControlFill 填充、圆角 4、内边距 12、高 92。
    /// </summary>
    static Element GalleryCard(Element content, Action? onClick = null, double radius = 8,
        Color? background = null, Thickness? padding = null, double? minHeight = null)
    {
        var theme = ThemeAmbient.Current;
        var modifier = Modifier.Empty
            .Then(new ClipElement(radius: CornerRadius.All(radius)))
            .Then(new BackgroundElement(background ?? theme.CardBackgroundFillColorDefault))
            .Then(new BorderElement(theme.CardStrokeColorDefault, 1));
        if (onClick is not null)
            modifier = modifier.Then(new ClickableElement(onClick));
        if (minHeight is not null)
            modifier = modifier.Then(new MinSizeElement(null, minHeight.Value));
        modifier = modifier.Then(new PaddingElement(padding ?? new Thickness(16, 14, 16, 14)));

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = modifier,
            Children = new Element[] { content },
        };
    }

    /// <summary>控件卡（分类页与主页「最近添加」共用）：名称半粗 + 说明小字次级色。无图标位——
    /// 参考版用每控件 PNG 图标（microsoft-ui-reactor 资产），我们只用 Segoe 字形体系、未逐控件选图，故暂缺图位（见 AGENTS.md）。</summary>
    static Element ControlCard(GalleryControl control, Action onClick)
    {
        var theme = ThemeAmbient.Current;
        return GalleryCard(
            new Container
            {
                Layout = LayoutKind.Column,
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Children = new Element[]
                {
                    Txt(control.Label, 14, bold: true),
                    Muted(control.Description),
                },
            },
            onClick,
            radius: UiTheme.ControlCornerRadius,
            background: theme.ControlFillColorDefault,
            padding: Thickness.All(12),
            minHeight: 92);
    }

    [Composable]
    public static Element HomePage_Render(RenderContext ctx, Action<string> onCategoryRequested, Action<string> onControlRequested)
    {
        var theme = ThemeAmbient.Current;
        var categoryCards = new List<Element>(Categories.Length);
        foreach (var category in Categories)
        {
            var captured = category;
            var count = Controls.Count(c => c.CategoryKey == captured.Key);
            categoryCards.Add(GalleryCard(
                new Container
                {
                    Layout = LayoutKind.Row,
                    Spacing = 16,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = new Element[]
                    {
                        new Container
                        {
                            Layout = LayoutKind.Box,
                            VerticalAlignment = VerticalAlignment.Top,
                            Children = new Element[] { CategoryIcon(ctx, captured.Key, 32) },
                        },
                        new Container
                        {
                            Layout = LayoutKind.Column,
                            Spacing = 2,
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            Children = new Element[]
                            {
                                Txt(captured.Label, 14, bold: true),
                                Muted($"{count} 个控件"),
                            },
                        },
                    },
                },
                () => onCategoryRequested(captured.Key),
                radius: UiTheme.ControlCornerRadius,
                background: theme.ControlFillColorDefault,
                padding: Thickness.All(12),
                minHeight: 92));
        }

        var recentCards = Controls.Take(8)
            .Select(control => ControlCard(control, () => onControlRequested(control.Key)))
            .ToList();

        return new Container
        {
            Layout = LayoutKind.Column,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Spacing = 16,
            Children = new Element[]
            {
                Txt("Avalonia Reactor Gallery", 28, bold: true),
                Muted("自建 C# UI 框架的控件展示：全部控件用本框架声明组合并绘制（Avalonia 仅作合成后端）。"),
                Txt("浏览分类", 14, bold: true),
                ctx.UniformGrid(categoryCards, columns: 3, spacing: 12),
                Txt("最近添加", 14, bold: true),
                ctx.UniformGrid(recentCards, columns: 3, spacing: 12),
            },
        };
    }

    [Composable]
    public static Element CategoryPage_Render(RenderContext ctx, string categoryKey, Action<string> onControlRequested)
    {
        var category = Categories.First(c => c.Key == categoryKey);
        var controls = ControlsOf(categoryKey);
        var cards = controls
            .Select(control => ControlCard(control, () => onControlRequested(control.Key)))
            .ToList();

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
                        Txt(category.Label, 28, bold: true),
                        Muted($"本分类共 {controls.Length} 个控件"),
                    },
                },
                ctx.UniformGrid(cards, columns: 3, spacing: 12),
            },
        };
    }

    /// <summary>
    /// 设置页（§7.5 #22，对照 WinUI Gallery Settings）：卡片组（标题 + 分隔线 + 内容，宽 600 左对齐）。
    /// 深/浅主题（与 TitleBar 主题钮双向同步，同一状态）+ 帧率统计浮层开关（宿主 FrameStatsOverlayEnabled）。
    /// 其余项预留、不加；参考版的 Deep links/About/Links 是其应用自有项，不移植。
    /// </summary>
    [Composable]
    public static Element SettingsPage_Render(
        RenderContext ctx, bool dark, Action<bool> onDarkChanged, bool frameStats, Action<bool> onFrameStatsChanged)
    {
        var theme = ThemeAmbient.Current;

        Element Divider() => new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Modifier = Modifier.Empty
                .Then(new BackgroundElement(theme.DividerStrokeColorDefault))
                .Then(new SizeElement(null, 1)),
        };

        Element SettingsCard(string header, Element content) => new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Left,
            Modifier = Modifier.Empty
                .Then(new MaxSizeElement(600, null))
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BackgroundElement(theme.CardBackgroundFillColorDefault))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                .Then(new PaddingElement(Thickness.All(20))),
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.Column,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Spacing = 12,
                    Children = new Element[]
                    {
                        Txt(header, 14, bold: true),
                        Divider(),
                        content,
                    },
                },
            },
        };

        Element SettingRow(string title, string description, Element control) =>
            new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 16,
                VerticalAlignment = VerticalAlignment.Center,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Spacing = 4,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        Children = new Element[]
                        {
                            Txt(title, 15, bold: true),
                            Muted(description),
                        },
                    },
                    control,
                },
            };

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 24,
            Children = new Element[]
            {
                Txt("设置", 28, bold: true),
                SettingsCard("外观",
                    SettingRow("深色模式", "与标题栏主题按钮同步；切换立即应用于全窗口（含样例与浮层）。",
                        ctx.Switch(dark, v => onDarkChanged(v)))),
                SettingsCard("诊断",
                    SettingRow("帧率统计浮层", "在窗口左上角显示帧耗时与绘制合并统计（FrameStats overlay）。",
                        ctx.Switch(frameStats, v => onFrameStatsChanged(v)))),
            },
        };
    }

    /// <summary>按控件键分发单控件页元素（键表与 Controls 一一对应，未知键回落首项）。</summary>
    public static Element ControlPageFor(string key) => key switch
    {
        "hyperlink" => new HyperlinkControlPage(),
        "toggle-button" => new ToggleButtonControlPage(),
        "dropdown-button" => new DropdownButtonControlPage(),
        "icon-button" => new IconButtonControlPage(),
        "switches" => new SwitchesControlPage(),
        "sliders" => new SlidersControlPage(),
        "combobox" => new ComboboxControlPage(),
        "text-field" => new TextFieldControlPage(),
        "number-box" => new NumberBoxControlPage(),
        "chip" => new ChipControlPage(),
        "color-picker" => new ColorPickerControlPage(),
        "local-text-style" => new LocalTextStyleControlPage(),
        "lazy-list" => new LazyListControlPage(),
        "lazy-grid" => new LazyGridControlPage(),
        "pager" => new PagerControlPage(),
        "grid-view" => new GridViewControlPage(),
        "list-view" => new ListViewControlPage(),
        "tree-view" => new TreeViewControlPage(),
        "date-picker" => new DatePickerControlPage(),
        "calendar-date-picker" => new CalendarDatePickerControlPage(),
        "time-picker" => new TimePickerControlPage(),
        "calendar-view" => new CalendarViewControlPage(),
        "flyout" => new FlyoutControlPage(),
        "tooltip" => new TooltipControlPage(),
        "popup-container" => new PopupContainerControlPage(),
        "content-dialog" => new ContentDialogControlPage(),
        "teaching-tip" => new TeachingTipControlPage(),
        "card" => new CardControlPage(),
        "expander" => new ExpanderControlPage(),
        "uniform-grid" => new UniformGridControlPage(),
        "split-view" => new SplitViewControlPage(),
        "title-bar" => new TitleBarControlPage(),
        "divider" => new DividerControlPage(),
        "shapes" => new ShapesControlPage(),
        "person-picture" => new PersonPictureControlPage(),
        "scroll" => new ScrollControlPage(),
        "layout-basics" => new LayoutBasicsControlPage(),
        "context-menu" => new ContextMenuControlPage(),
        "dropdown-menu" => new DropdownMenuControlPage(),
        "menu-bar" => new MenuBarControlPage(),
        "command-bar" => new CommandBarControlPage(),
        "navigation-bar" => new NavigationBarControlPage(),
        "breadcrumb-bar" => new BreadcrumbBarControlPage(),
        "selector-bar" => new SelectorBarControlPage(),
        "tab-view" => new TabViewControlPage(),
        "navigation-view" => new NavigationViewControlPage(),
        "progress" => new ProgressControlPage(),
        "info-bar" => new InfoBarControlPage(),
        "snackbar" => new SnackbarControlPage(),
        _ => new ButtonControlPage(),
    };
}
