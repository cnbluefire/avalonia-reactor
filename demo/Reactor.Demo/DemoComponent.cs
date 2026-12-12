using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Demo;

/// <summary>
/// 迁移自 <c>demo/Proto.Core</c> 的示例界面，但完全走新的声明层：
/// 组件只返回不可变 <see cref="Element"/>，布局/命中/绘制/合成都在 Core 与渲染后端里。
/// </summary>
public sealed record DemoComponent(
    Action? openSecondWindow = null,
    IImage? demoImage = null,
    bool frameStatsInitiallyEnabled = false,
    Action<bool>? onFrameStatsToggle = null,
    Action<bool>? onThemeToggle = null) : Element
{
    private readonly Action? _openSecondWindow = openSecondWindow;
    private readonly IImage? _demoImage = demoImage;

    // 弹簧方块拖拽状态（指针 id 与抓取偏移，跨帧持有）：抓取点相对目标位置的偏移。
    private long _springBoxDragId;
    private Point _springBoxGrabOffset;

    // 弹簧方块松手速度估算（手指点样本 + EMA）：拖拽中直跟、松手以此初速起播弹簧追随。
    private Point _springBoxLastFinger;
    private long _springBoxLastFingerNanos;
    private Point _springBoxFingerVelocity;

    // 弹簧方块演示尺寸：外框 300×200，小方块 40×40。
    private const double SpringBoxWidth = 300;
    private const double SpringBoxHeight = 200;
    private const double SpringBoxSmall = 40;

    // 整页语义色全部经当前主题现算（Peek 不登记观察；重订阅靠 Render 首行读 ThemeAmbient.Current）：
    // 页首深色开关切换时 Render 重跑一轮，这里取到的就是新主题的值。
    private static Color Page => ThemeAmbient.Peek.SolidBackgroundFillColorBase;
    private static Color Card => ThemeAmbient.Peek.CardBackgroundFillColorDefault;
    private static Color CardBorder => ThemeAmbient.Peek.DividerStrokeColorDefault;
    private static Color Foreground => ThemeAmbient.Peek.TextFillColorPrimary;
    private static Color Dim => ThemeAmbient.Peek.TextFillColorSecondary;
    private static Color Accent => ThemeAmbient.Peek.AccentFillColorDefault;

    // 强调底（AccentButton/强调面板）上的文本色：WinUI TextOnAccentFillColorPrimary（Dark 黑 / Light 白）。
    private static Color AccentForeground => ThemeAmbient.Peek.TextOnAccentFillColorPrimary;
    private static Color ButtonColor => ThemeAmbient.Peek.ControlFillColorDefault;
    private static Color Track => ThemeAmbient.Peek.ControlStrongStrokeColorDefault;

    // 矢量图标（SVG 路径数据，静态共享一次构建）：填充/描边/镂空/组裁剪各一例。
    private static readonly VectorImage HeartIcon = new VectorImageBuilder("heart")
        .AddPath(
            "M12 21.35l-1.45-1.32C5.4 15.12 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3" +
            "c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5" +
            "c0 3.78-3.4 6.62-8.55 11.54L12 21.35z",
            fill: Accent)
        .Build();

    private static readonly VectorImage StarIcon = new VectorImageBuilder("star")
        .AddPath(
            "M12 17.27L18.18 21l-1.64-7.03L22 9.24l-7.19-.61L12 2 9.19 8.63 2 9.24l5.46 4.73L5.82 21z",
            fill: Color.Hex(0xE8B33D))
        .Build();

    private static readonly VectorImage HomeIcon = new VectorImageBuilder("home")
        .AddPath("M10 20v-6h4v6h5v-8h3L12 3 2 12h3v8z", fill: Color.Hex(0x4CAF7D))
        .Build();

    private static readonly VectorImage RingIcon = new VectorImageBuilder("ring")
        .AddPath(
            "M12 2a10 10 0 1 0 0 20 10 10 0 1 0 0-20z M12 7a5 5 0 1 1 0 10 5 5 0 1 1 0-10z",
            fill: Accent,
            pathFillType: PathFillType.EvenOdd)
        .Build();

    // 组裁剪示例：整幅填充被裁剪路径（圆环带）限制，只在环带内可见。
    private static readonly VectorImage ClippedIcon = new VectorImageBuilder("clipped", defaultWidth: 48, defaultHeight: 48, viewportWidth: 48, viewportHeight: 48)
        .BeginGroup(clipPathData: PathParser.Parse(
            "M24 4a20 20 0 1 0 0 40 20 20 0 1 0 0-40z M24 14a10 10 0 1 1 0 20 10 10 0 1 1 0-20z"))
        .AddPath("M0 0H48V48H0Z", fill: Color.Hex(0xC586C0))
        .EndGroup()
        .Build();

    // 渐变填充示例：同形爱心换竖直线性渐变；圆点换径向渐变（中心白→边缘蓝）。
    private static readonly VectorImage GradientHeartIcon = new VectorImageBuilder("heart-gradient")
        .AddPath(
            "M12 21.35l-1.45-1.32C5.4 15.12 2 12.28 2 8.5 2 5.42 4.42 3 7.5 3" +
            "c1.74 0 3.41.81 4.5 2.09C13.09 3.81 14.76 3 16.5 3 19.58 3 22 5.42 22 8.5" +
            "c0 3.78-3.4 6.62-8.55 11.54L12 21.35z",
            fill: Brush.VerticalGradient(new[] { Color.Hex(0xE74856), Color.Hex(0xC586C0) }))
        .Build();

    private static readonly VectorImage RadialIcon = new VectorImageBuilder("radial")
        .AddPath(
            "M12 2a10 10 0 1 0 0 20 10 10 0 1 0 0-20z",
            fill: Brush.RadialGradient(new[] { Color.Hex(0xFFFFFF), Accent }))
        .Build();

    // 标题淡变的动画规格：共享同一实例（描述符相等性按引用，避免每次渲染重启动画）。
    private static readonly TweenSpec<float> FadeTween = new(600, easing: EasingFunctions.Linear);

    // 进/出过渡面板的动画规格：共享同一实例（同上）。
    private static readonly TweenSpec<float> PanelTween = new(350, easing: EasingFunctions.FastOutSlowIn);

    /// <summary>下拉菜单开焦：聚焦文档序第一个菜单项（经 PopupFocusBridgeElement 在内容根首测后执行）。</summary>
    static bool FocusFirstMenuItem(Node subtree)
    {
        foreach (var child in subtree.Children)
        {
            if (child.Modifiers.Find<KeyActivateModifierNode>()?.Holder is Controls.DropdownMenuItemSlot &&
                child.Modifiers.Find<Focusable>()!.RequestFocus())
                return true;

            if (FocusFirstMenuItem(child))
                return true;
        }

        return false;
    }

    public override ElementTraits Traits =>
        ElementTraits.Composable | ElementTraits.HasDelegates;

    public override Element? Render(RenderContext ctx)
    {
        // 主题订阅：读 ThemeAmbient.Current 在组合期登记观察，主题切换即请求重组合（整页换色）；
        // Core 控件各自在绘制期读主题、由快照机制单独失效，两条路径互不依赖。
        _ = ThemeAmbient.Current;

        var (clicks, setClicks) = ctx.UseState(0);

        // 过渡面板是否显示（条件元素：消失走离场保留，期间播淡出+下滑，播完才真正移除）。
        var (showPanel, setShowPanel) = ctx.UseState(false);

        // TreeView 展开位掩码（5 个根节点默认全展开）；行布局由它扁平化得到。
        var (treeExpanded, setTreeExpanded) = ctx.UseState((1 << 5) - 1);

        // 虚拟列表嵌套连接是否拦截拖动（演示 INestedScrollConnection 前置全消费）。
        var (blockLazy, setBlockLazy) = ctx.UseState(false);

        // 菜单/对话框浮层开合状态。
        var (showMenu, setShowMenu) = ctx.UseState(false);
        var (showDialog, setShowDialog) = ctx.UseState(false);

        // 文本输入框内容（受控：回调回写状态）。点进框可打字/选择/删除。
        var (draft, setDraft) = ctx.UseState("初始文本");
        var (password, setPassword) = ctx.UseState("");

        // 开关控件状态。
        var (switchOn, setSwitchOn) = ctx.UseState(true);
        var (frameStats, setFrameStats) = ctx.UseState(frameStatsInitiallyEnabled);
        var (isDarkTheme, setIsDarkTheme) = ctx.UseState(true);
        var (checkOn, setCheckOn) = ctx.UseState(false);
        var (radioSel, setRadioSel) = ctx.UseState(0);

        // 父子全选三态：子项各持一态，父项由子项推导（全选中/全未选/中间横杠）。
        var (childA, setChildA) = ctx.UseState(true);
        var (childB, setChildB) = ctx.UseState(false);

        // 滑杆状态：连续 0..100 与四档离散各一。
        var (sliderVal, setSliderVal) = ctx.UseState(40f);
        var (stepVal, setStepVal) = ctx.UseState(2f);

        // 双端区间（价格区间形）。
        var (rangeStart, setRangeStart) = ctx.UseState(20f);
        var (rangeEnd, setRangeEnd) = ctx.UseState(80f);

        // 标签页选中行（状态由应用持有，分发给三个 Tab）。
        var (tabSel, setTabSel) = ctx.UseState(0);

        // 按钮点击计数（三变体共用，禁用按钮不计）。
        var (buttonClicks, setButtonClicks) = ctx.UseState(0);

        // 下拉菜单展开态与选中值。
        var (menuOpen, setMenuOpen) = ctx.UseState(false);
        var (menuChoice, setMenuChoice) = ctx.UseState("未选择");

        // 只读下拉选择器展开态与选中值。
        var (comboIndex, setComboIndex) = ctx.UseState(5);
        var (ctxClicks, setCtxClicks) = ctx.UseState(0);

        // 可编辑下拉选择器展开态与当前文本。
            var (editComboValue, setEditComboValue) = ctx.UseState("");

        // 数值步进框值（与滑杆同值域，便于对照）。
        var (numericVal, setNumericVal) = ctx.UseState(40f);

        // 日期选择器展开态与选中日期。
        var (dateOpen, setDateOpen) = ctx.UseState(false);
        var (pickedDate, setPickedDate) = ctx.UseState<DateOnly?>(DateOnly.FromDateTime(DateTime.Today));

        // 时间选择器展开态与值（步进即回写并关闭）。
        var (timeOpen, setTimeOpen) = ctx.UseState(false);
        var (pickedTime, setPickedTime) = ctx.UseState(new TimeOnly(10, 30));

        // 进度值离散写入：填充靠左轴心缩放，变化由组合层动画补间（见 Progress）。
        // 性能对比条：同一目标（点击奇偶切换 0/1）走布局宽度动画，量测其逐帧布局文本成本。
        var layoutProgress = ctx.AnimateValueAsState(
            clicks % 2 == 1 ? 1f : 0f,
            new TweenSpec<float>(durationMillis: 600, easing: EasingFunctions.Linear),
            TwoWayConverters.Float);

        // 弹簧方块：拖拽中直跟（写目标并立即落位，跟手），松手以手指速度起播 SpringSpec<Point>
        // 弹簧追随剩余行程（对标 Compose 拖拽直写、松手 settle 的分工；全程弹簧追随会明显落后手指）。
        // 显示位置再钳一次（撞界即停，不做碰撞；弹簧内部过冲不越界显示）。
        var springBoxSpec = new SpringSpec<Point>(dampingRatio: 0.75f, stiffness: 120f);
        var (springBoxTarget, setSpringBoxTarget) = ctx.UseState(new Point(20, 20));
        var springBoxPos = ctx.AnimateValueAsState(
            springBoxTarget,
            springBoxSpec,
            TwoWayConverters.Point);

        void OnSpringBoxPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            var displayed = springBoxPos.Value;
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (change.IsConsumed)
                        break;
                    _springBoxDragId = change.Id;
                    _springBoxGrabOffset = new Point(
                        displayed.X + change.Position.X - springBoxTarget.X,
                        displayed.Y + change.Position.Y - springBoxTarget.Y);
                    _springBoxLastFinger = new Point(displayed.X + change.Position.X, displayed.Y + change.Position.Y);
                    _springBoxLastFingerNanos = change.TimestampNanos;
                    _springBoxFingerVelocity = new Point(0, 0);
                    change.Consume();
                    break;
                case PointerEventType.Move:
                    if (change.Id != _springBoxDragId)
                        break;
                    var finger = new Point(displayed.X + change.Position.X, displayed.Y + change.Position.Y);
                    var dtSeconds = (change.TimestampNanos - _springBoxLastFingerNanos) / 1_000_000_000.0;
                    if (dtSeconds > 0)
                    {
                        var instant = new Point(
                            (finger.X - _springBoxLastFinger.X) / dtSeconds,
                            (finger.Y - _springBoxLastFinger.Y) / dtSeconds);
                        _springBoxFingerVelocity = new Point(
                            (_springBoxFingerVelocity.X + instant.X) / 2,
                            (_springBoxFingerVelocity.Y + instant.Y) / 2);
                    }

                    _springBoxLastFinger = finger;
                    _springBoxLastFingerNanos = change.TimestampNanos;
                    var newTarget = new Point(
                        Math.Clamp(finger.X - _springBoxGrabOffset.X, 0, SpringBoxWidth - SpringBoxSmall),
                        Math.Clamp(finger.Y - _springBoxGrabOffset.Y, 0, SpringBoxHeight - SpringBoxSmall));
                    setSpringBoxTarget(newTarget);
                    springBoxPos.SnapTo(newTarget);
                    change.Consume();
                    break;
                case PointerEventType.Release:
                    if (change.Id == _springBoxDragId)
                    {
                        _springBoxDragId = 0;
                        // 松手弹簧追随：以手指速度为初速朝当前目标起播（显示已在目标上时靠初速过冲再回正）。
                        _ = springBoxPos.AnimateTo(springBoxTarget, springBoxSpec, _springBoxFingerVelocity);
                    }

                    change.Consume();
                    break;
                case PointerEventType.Cancel:
                    if (change.Id == _springBoxDragId)
                        _springBoxDragId = 0;
                    break;
            }
        }

        var click = OutlinedButton(ctx, "点我 +1", () => setClicks(clicks + 1));
        var reset = OutlinedButton(ctx, "重置", () => setClicks(0));
        var togglePanel = OutlinedButton(ctx, showPanel ? "隐藏面板" : "显示面板",
            () => setShowPanel(!showPanel));

        // 对话框默认按钮：同一元素引用既是内容子节点，也挂到 PopupElement.DefaultButton。
        var dialogConfirm = ctx.Button(
            ButtonVariant.Filled, () => setShowDialog(false), true, true,
            Text("关闭", 14, AccentForeground));

        var cardChildren = new List<Element>
        {
            Text($"点击：{clicks} 次", 15, Foreground),
            Text("组合缩放（不走布局）", 11, Dim),
            Progress(Math.Clamp(clicks, 0, 10) / 10.0),
            Text("布局、命中测试、绘制指令都在 Reactor.Core；Avalonia 只负责合成。", 12, Dim),
        };
        if (showPanel)
            cardChildren.Add(TransitionPanel());

        var card = new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 12,
            Children = cardChildren,
        }.Clip(12).Background(Card).Border(CardBorder, 1).Padding(20);

        // TreeView 数据扁平化：所有可见行进同一个虚拟列表（父子共享一个滚动器），深度只靠缩进表达；
        // 收起/展开只是改变扁平列表的项数与内容，虚拟化与键复用都按扁平行走。
        var treeRows = new List<(int Depth, string Label, int Root)>();
        for (var r = 0; r < 5; r++)
        {
            var expanded = (treeExpanded & (1 << r)) != 0;
            treeRows.Add((0, $"{(expanded ? "▾" : "▸")} 根节点 {r + 1}", r));
            if (expanded)
            {
                for (var j = 0; j < 8; j++)
                    treeRows.Add((1, $"子项 {r + 1}-{j + 1}", r));
            }
        }

        // 最外层套页面滚动器：整页内容超高时由它接管（内层列表优先、到顶让位页面，链式让位与回弹同前）。
        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                new ScrollElement
                {
                    State = _pageState,
                    Children = new Element[]
                    {
                        new ContainerElement
                        {
                            Layout = LayoutKind.Column,
                            Spacing = 16,
                            Children = new Element[]
                            {
                        new TextElement
                        {
                            Text = "Reactor on Avalonia",
                            Style = TextStyle.Default with
                            {
                                FontSize = 26,
                                Weight = FontWeight.Bold,
                                Color = Foreground,
                            },
                        // 组合层演示：透明度由点击奇偶决定，变化由组合动画在服务端插值。
                        }.VisualProperties(opacity: clicks % 2 == 0 ? 1 : 0.35, opacityTransition: FadeTween),
                        Text("自研布局 + 自研命中测试 + 自研绘制指令，Avalonia 只负责渲染管线", 13, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 12,
                            Children = new Element[] { click, reset, togglePanel },
                        },
                        card,
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Switch(frameStats, value =>
                                {
                                    setFrameStats(value);
                                    onFrameStatsToggle?.Invoke(value);
                                }),
                                Text("帧统计浮层（底部热力图 + 左上角 FPS；关掉更跟手）", 12, Dim),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Switch(isDarkTheme, value =>
                                {
                                    setIsDarkTheme(value);
                                    onThemeToggle?.Invoke(value);
                                }),
                                Text("深色主题（关闭切浅色：页面底色与全部控件语义色同步切换）", 12, Dim),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Column,
                            Spacing = 8,
                            Children = new Element[]
                            {
                                Text("性能对比（点 +1 观察三条运动）：", 12, Dim),
                                Text("布局宽度 · 纯色块（逐帧布局）", 11, Dim),
                                LayoutWidthBar(layoutProgress.Value),
                                Text("布局宽度 · 文本（逐帧布局+文本重排）", 11, Dim),
                                TextWidthBar(layoutProgress.Value),
                            },
                        },
                        Text("滚动列表（拖动内容）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Children = new Element[]
                            {
                                new ContainerElement
                                {
                                    Layout = LayoutKind.Box,
                                    Children = new Element[]
                                    {
                                        new ScrollElement
                                        {
                                            State = _scrollState,
                                            Children = new Element[]
                                            {
                                                new ContainerElement
                                                {
                                                    Layout = LayoutKind.Column,
                                                    Spacing = 6,
                                                    Children = ScrollRows(),
                                                },
                                            },
                                        },
                                    },
                                }.Size(320, 110),
                                ctx.Scrollbar(_scrollState, visibility: ScrollbarVisibility.Auto),
                            },
                        }.Size(332, 110).Clip(8).Background(Card),
                        Text($"多行文本输入（点进框打字，Enter 换行，当前内容 {draft.Length} 字）：", 12, Dim),
                        new TextFieldElement
                        {
                            Value = draft,
                            OnValueChange = v => setDraft(v),
                            Placeholder = "点击输入…",
                            SingleLine = false,
                        }.Size(320, 72).Clip(6).Background(ButtonColor),
                        Text($"密码框（显示掩码 {password.Length} 字，复制/剪切禁用，粘贴可用）：", 12, Dim),
                        new TextFieldElement
                        {
                            Value = password,
                            OnValueChange = v => setPassword(v),
                            Placeholder = "输入密码…",
                            Password = true,
                        }.Size(320, 32).Clip(6).Background(ButtonColor),
                        OutlinedButton(ctx, "滚到标记行（BringIntoView）", () => _markerRequester.BringIntoView()),
                        Text("图片 Stretch（同一 96×96 位图）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 8,
                            Children = new Element[]
                            {
                                StretchDemo("Fill（拉伸）", Stretch.Fill),
                                StretchDemo("Uniform（等比）", Stretch.Uniform),
                                StretchDemo("UniformToFill（裁剪）", Stretch.UniformToFill),
                            },
                        },
                        Text("虚拟列表（1000 行，窗口外不建节点，拖动/滚轮，右侧滚动条可拖滑块/点轨道翻页）：", 12, Dim),
                        Text($"偏移={_lazyState.Offset:0} 首项={_lazyState.FirstVisibleIndex}", 11, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 8,
                            Children = new Element[]
                            {
                                OutlinedButton(ctx, "跳到第 500 项", () => _lazyState.ScrollToItem(499)),
                                OutlinedButton(ctx, "动画跳到第 800 项", () => _ = _lazyState.AnimateScrollToItem(799)),
                                OutlinedButton(ctx, "回到顶部", () => _lazyState.ScrollToItem(0)),
                                OutlinedButton(ctx, $"拦截拖动: {(blockLazy ? "开" : "关")}", () => setBlockLazy(!blockLazy)),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Children = new Element[]
                            {
                                new ContainerElement
                                {
                                    Layout = LayoutKind.Box,
                                    Children = new Element[]
                                    {
                                        new LazyListElement
                                        {
                                            State = _lazyState,
                                            ItemCount = () => 1000,
                                            ItemFactory = i => Text($"虚拟行 {i + 1}", 13, Foreground),
                                            KeySelector = i => i,
                                            BeyondBoundsItemCount = 6,
                                            NestedScrollConnection = blockLazy ? new BlockLazyConnection() : null,
                                        },
                                    },
                                }.Size(320, 110),
                                ctx.Scrollbar(_lazyState, visibility: ScrollbarVisibility.Auto),
                            },
                        }.Size(332, 110).Clip(8).Background(Card),
                        Text("虚拟网格（3 列，1000 格，格间隙 4px）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Children = new Element[]
                            {
                                new ContainerElement
                                {
                                    Layout = LayoutKind.Box,
                                    Children = new Element[]
                                    {
                                        new LazyGridElement
                                        {
                                            State = _gridState,
                                            Cells = GridCells.Fixed(3),
                                            Spacing = 4,
                                            CrossSpacing = 4,
                                            ItemCount = () => 1000,
                                            ItemFactory = i => Text($"格 {i + 1}", 13, Foreground),
                                            KeySelector = i => i,
                                        },
                                    },
                                }.Size(320, 110),
                                ctx.Scrollbar(_gridState, visibility: ScrollbarVisibility.Auto),
                            },
                        }.Size(332, 110).Clip(8).Background(Card),
                        Text("瀑布流（3 道不等高卡片，依次填最短道）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Children = new Element[]
                            {
                                new ContainerElement
                                {
                                    Layout = LayoutKind.Box,
                                    Children = new Element[]
                                    {
                                        new LazyStaggeredGridElement
                                        {
                                            State = _staggeredState,
                                            Cells = GridCells.Fixed(3),
                                            Spacing = 4,
                                            CrossSpacing = 4,
                                            ItemCount = () => 1000,
                                            ItemFactory = i => new ContainerElement
                                            {
                                                Layout = LayoutKind.Box,
                                                Children = new Element[]
                                                {
                                                    Text($"瀑布 {i + 1}", 13, Foreground),
                                                },
                                            }.Size(100, 44 + i % 4 * 18).Clip(6).Background(ButtonColor),
                                            KeySelector = i => i,
                                        },
                                    },
                                }.Size(320, 130),
                                ctx.Scrollbar(_staggeredState, visibility: ScrollbarVisibility.Auto),
                            },
                        }.Size(332, 130).Clip(8).Background(Card),
                        Text("菜单与对话框（Popup 叠层：外点或浮层内按 Escape 关闭；多窗口另开）：", 12, Dim),
                        // 菜单浮层挂在按钮列上、对话框浮层挂在外层卡片上（Center 与锚无关）——modifier 锚点形态。
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Modifier = new PopupAnchorElement
                            {
                                Content = new ContainerElement
                                {
                                    Layout = LayoutKind.Column,
                                    Spacing = 10,
                                    Children = new Element[]
                                    {
                                        Text("这是对话框：外点或浮层内 Escape 关闭，Tab 循环在框内，Enter 触发默认按钮。", 13, Foreground),
                                        dialogConfirm,
                                    },
                                }.Size(240, 110).Clip(8).Background(ButtonColor).Padding(14),
                                IsOpen = showDialog,
                                PlacementMode = FlyoutPlacementMode.Center,
                                FocusTrapping = true,
                                DefaultButton = dialogConfirm,
                                OnDismissRequest = () => setShowDialog(false),
                            },
                            Children = new Element[]
                            {
                                new ContainerElement
                                {
                                    Layout = LayoutKind.Column,
                                    Spacing = 8,
                                    Modifier = new PopupAnchorElement
                                    {
                                        Content = new ContainerElement
                                        {
                                            Layout = LayoutKind.Column,
                                            Spacing = 4,
                                            Children = new Element[]
                                            {
                                                OutlinedButton(ctx, "条目一", () => setShowMenu(false)),
                                                OutlinedButton(ctx, "条目二", () => setShowMenu(false)),
                                                OutlinedButton(ctx, "条目三", () => setShowMenu(false)),
                                            },
                                        }.Size(150, 140).Clip(6).Background(ButtonColor).Padding(6),
                                        IsOpen = showMenu,
                                        OffsetY = 38,
                                        OnDismissRequest = () => setShowMenu(false),
                                    },
                                    Children = new Element[]
                                    {
                                        OutlinedButton(ctx, "菜单", () => setShowMenu(!showMenu)),
                                        OutlinedButton(ctx, "打开对话框", () => setShowDialog(true)),
                                        OutlinedButton(ctx, "打开第二窗口", () => _openSecondWindow?.Invoke()),
                                    },
                                },
                            },
                        }.Size(320, 190).Background(Card),
                        Text($"分页（20 页，松手吸附翻页）：当前页={_pagerState.CurrentPage + 1}/20 偏离={_pagerState.CurrentPageOffsetFraction:0.00}", 11, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Children = new Element[]
                            {
                                new PagerElement
                                {
                                    State = _pagerState,
                                    PageCount = () => 20,
                                    PageContent = i => new ContainerElement
                                    {
                                        Layout = LayoutKind.Box,
                                        HorizontalAlignment = HorizontalAlignment.Center,
                                        VerticalAlignment = VerticalAlignment.Center,
                                        Children = new Element[]
                                        {
                                            Text($"第 {i + 1} 页", 16, Foreground),
                                        },
                                    }.Size(320, 120),
                                    KeySelector = i => i,
                                },
                            },
                        }.Size(320, 120).Clip(8).Background(Card),
                        Text("开关控件（点选或聚焦后 Space 切换）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Switch(switchOn, v => setSwitchOn(v)),
                                Text($"开关 {(switchOn ? "开" : "关")}", 13, Foreground),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Checkbox(checkOn, v => setCheckOn(v)),
                                Text($"复选 {(checkOn ? "选中" : "未选")}", 13, Foreground),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Checkbox(childA && childB, v =>
                                {
                                    setChildA(v);
                                    setChildB(v);
                                }, indeterminate: childA ^ childB),
                                Text("父项（全选三态）", 13, Foreground),
                                ctx.Checkbox(childA, v => setChildA(v)),
                                Text("子甲", 13, Foreground),
                                ctx.Checkbox(childB, v => setChildB(v)),
                                Text("子乙", 13, Foreground),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.RadioButton(radioSel == 0, _ => setRadioSel(0)),
                                Text("选项甲", 13, Foreground),
                                ctx.RadioButton(radioSel == 1, _ => setRadioSel(1)),
                                Text("选项乙", 13, Foreground),
                                ctx.RadioButton(radioSel == 2, _ => setRadioSel(2)),
                                Text("选项丙", 13, Foreground),
                            },
                        },
                        Text("滑杆（拖动/点轨道跳转；聚焦后方向键小步、PageUp/PageDown 大步、Home/End 到端）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Slider(sliderVal, v => setSliderVal(v), min: 0f, max: 100f),
                                Text($"连续 {sliderVal:0}", 13, Foreground),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Slider(stepVal, v => setStepVal(v), min: 0f, max: 4f, steps: 3),
                                Text($"四档 {stepVal:0}", 13, Foreground),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.RangeSlider(rangeStart, rangeEnd,
                                    (s, e) =>
                                    {
                                        setRangeStart(s);
                                        setRangeEnd(e);
                                    },
                                    min: 0f, max: 100f),
                                Text($"区间 {rangeStart:0}–{rangeEnd:0}", 13, Foreground),
                            },
                        },
                        Text("弹簧方块（拖动直跟、松手弹簧追随；撞界即停）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.None,
                            Modifier = Modifier.Empty
                                .Then(new SizeElement(SpringBoxWidth, SpringBoxHeight))
                                .Then(new BackgroundElement(Card, CornerRadius.All(8)))
                                .Then(new BorderElement(CardBorder, 1, CornerRadius.All(8))),
                            Children = new Element[]
                            {
                                // 外层只偏移（定位小方块），内层挂绘制/拖拽/尺寸（同 Slider 内点嵌套形）。
                                new ContainerElement
                                {
                                    Layout = LayoutKind.None,
                                    Modifier = new OffsetElement(new Point(
                                        Math.Clamp(springBoxPos.Value.X, 0, SpringBoxWidth - SpringBoxSmall),
                                        Math.Clamp(springBoxPos.Value.Y, 0, SpringBoxHeight - SpringBoxSmall))),
                                    Children = new Element[]
                                    {
                                        new ContainerElement
                                        {
                                            Layout = LayoutKind.None,
                                            Modifier = Modifier.Empty
                                                .Background(Accent, CornerRadius.All(6))
                                                .Then(new PointerHandlerElement(OnSpringBoxPointer))
                                                .Then(new SizeElement(SpringBoxSmall, SpringBoxSmall)),
                                        },
                                    },
                                },
                            },
                        },
                        Text("数值步进框（双箭头或 ↑/↓ 步进，Page 大步；可直接打数字 Enter 提交）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                new NumericUpDownElement
                                {
                                    Value = numericVal,
                                    OnValueChange = v => setNumericVal(v),
                                    Min = 0f,
                                    Max = 100f,
                                    Step = 1f,
                                    Style = TextStyle.Default with { FontSize = 13, Color = Foreground },
                                },
                                Text($"数值 {numericVal:0}", 13, Foreground),
                            },
                        },
                        Text("进度指示器（确定跟随滑杆；不确定自动循环）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.LinearProgress(sliderVal / 100f),
                                ctx.LinearProgress(null),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.CircularProgress(stepVal / 4f),
                                ctx.CircularProgress(null),
                            },
                        },
                        Text("标签页（点选或聚焦后 Space/方向键切换焦点）：", 12, Dim),
                        ctx.TabRow(
                            ctx.Tab(tabSel == 0, () => setTabSel(0), content: Text("甲页", 13, Foreground)),
                            ctx.Tab(tabSel == 1, () => setTabSel(1), content: Text("乙页", 13, Foreground)),
                            ctx.Tab(tabSel == 2, () => setTabSel(2), content: Text("丙页", 13, Foreground))),
                        Text($"面板内容：{new[] { "甲", "乙", "丙" }[tabSel]} 页正文", 13, Dim),
                        Text("按钮三变体（悬停/按下变色，禁用不响应；聚焦后 Space 触发）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 10,
                            Children = new Element[]
                            {
                                ctx.Button(ButtonVariant.Filled, () => setButtonClicks(buttonClicks + 1), true, false,
                                    Text("实心", 13, AccentForeground)),
                                ctx.Button(ButtonVariant.Outlined, () => setButtonClicks(buttonClicks + 1), true, false,
                                    Text("描边", 13, Foreground)),
                                ctx.Button(ButtonVariant.Text, () => setButtonClicks(buttonClicks + 1), true, false,
                                    Text("纯文本", 13, Foreground)),
                                ctx.Button(ButtonVariant.Filled, null, false, false,
                                    Text("禁用", 13, ThemeAmbient.Peek.TextOnAccentFillColorDisabled)),
                                Text($"已点 {buttonClicks} 次", 13, Dim),
                            },
                        },
                        Text("下拉菜单（点锚点展开，选一项关闭；展开后方向键/Space 可键盘选）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Modifier = new PopupFocusBridgeElement(FocusFirstMenuItem)
                                .Then(new PopupAnchorElement
                                {
                                    Content = new ContainerElement
                                    {
                                        Layout = LayoutKind.Box,
                                        Padding = PopupShadow.Insets,
                                        Children = new Element[]
                                        {
                                            new ContainerElement
                                            {
                                                Layout = LayoutKind.Box,
                                                Modifier = new DropShadowElement(CornerRadius.All(8),
                                                        PopupShadow.ShadowsFor(ThemeAmbient.Peek.Variant == ThemeVariant.Dark))
                                                    .Then(new ClipElement(radius: CornerRadius.All(8)))
                                                    .Then(new BackgroundElement(ThemeAmbient.Peek.SolidBackgroundFillColorQuarternary))
                                                    .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1)),
                                                Children = new Element[]
                                                {
                                                    new ContainerElement
                                                    {
                                                        Layout = LayoutKind.Column,
                                                        Padding = new Thickness(0, 2, 0, 2),
                                                        HorizontalAlignment = HorizontalAlignment.Stretch,
                                                        Children = new Element[]
                                                        {
                                                            ctx.DropdownMenuItem(() => { setMenuChoice("选项甲"); setMenuOpen(false); },
                                                                checkedState: menuChoice == "选项甲", radio: true,
                                                                content: Text("选项甲", 13, Foreground)),
                                                            ctx.DropdownMenuItem(() => { setMenuChoice("选项乙"); setMenuOpen(false); },
                                                                checkedState: menuChoice == "选项乙", radio: true,
                                                                content: Text("选项乙", 13, Foreground)),
                                                            ctx.DropdownMenuItem(() => { setMenuChoice("选项丙"); setMenuOpen(false); },
                                                                checkedState: menuChoice == "选项丙", radio: true,
                                                                shortcutText: "Ctrl+3", hasSubmenu: true,
                                                                content: Text("选项丙", 13, Foreground)),
                                                        },
                                                    },
                                                },
                                            },
                                        },
                                    },
                                    IsOpen = menuOpen,
                                    PlacementMode = FlyoutPlacementMode.Top,
                                    DecorationInsets = PopupShadow.Insets,
                                    OnDismissRequest = () => setMenuOpen(false),
                                }),
                            Children = new Element[]
                            {
                                ctx.Button(ButtonVariant.Outlined, () => setMenuOpen(!menuOpen), true, false,
                                    Text(menuChoice, 13, Foreground)),
                            },
                        },
                        Text("下拉框 ComboBox（点选择头展开，选中项原地居中对齐展开；长列表最多见 4 项、面板内滚动，点选项回写并关闭）：", 12, Dim),
                        ctx.ComboBox(
                            new[] { "香蕉", "苹果", "樱桃", "西瓜", "葡萄", "芒果", "草莓", "柠檬" }, comboIndex,
                            index => setComboIndex(index),
                            maxVisibleItems: 4,
                            style: TextStyle.Default with { FontSize = 13, Color = Foreground }),
                        Text("可编辑下拉选择器（在框内打字过滤选项，点箭头/↓ 展开，Enter 提交首项或原文）：", 12, Dim),
                        ctx.ComboBox(
                            new[] { "香蕉", "苹果", "樱桃" }, -1, null,
                            isEditable: true,
                            text: editComboValue,
                            onTextChange: v => setEditComboValue(v),
                            style: TextStyle.Default with { FontSize = 13, Color = Foreground }),
                        Text($"右键菜单（在下框右键，菜单在点击点展开、点项关闭；已点 {ctxClicks} 次）：", 12, Dim),
                        ctx.ContextMenu(
                            new ContainerElement
                            {
                                Layout = LayoutKind.Box,
                                Modifier = new SizeElement(220, 56)
                                    .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                                    .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1))
                                    .Then(new PaddingElement(new Thickness(12, 20, 12, 20))),
                                Children = new Element[] { Text("右键此处", 13, Foreground) },
                            },
                            new Element[]
                            {
                                ctx.DropdownMenuItem(() => setCtxClicks(ctxClicks + 1), shortcutText: "Ctrl+1", content: Text("计数 +1", 13, Foreground)),
                                ctx.DropdownMenuItem(() => setCtxClicks(0), shortcutText: "Ctrl+0", content: Text("清零", 13, Foreground)),
                                // 级联子菜单（嵌套浮层：子菜单锚在项上向右展开，深层再套一层验三级嵌套）。
                                ctx.DropdownMenuItem(null, submenuItems: new Element[]
                                {
                                    ctx.DropdownMenuItem(() => setCtxClicks(ctxClicks + 10), content: Text("计数 +10", 13, Foreground)),
                                    ctx.DropdownMenuItem(null, submenuItems: new Element[]
                                    {
                                        ctx.DropdownMenuItem(() => setCtxClicks(ctxClicks + 100), content: Text("计数 +100", 13, Foreground)),
                                        ctx.DropdownMenuItem(() => setCtxClicks(0), content: Text("清零（深层）", 13, Foreground)),
                                    }, content: Text("更多", 13, Foreground)),
                                }, content: Text("级联菜单", 13, Foreground)),
                            }),
                        Text("基础布局组件（Grid Auto/Star、Flex Grow、Canvas 绝对定位）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Grid,
                            GridColumns = new[] { GridTrack.Auto, GridTrack.Star(1), GridTrack.Star(2) },
                            GridRows = new[] { GridTrack.Pixel(28), GridTrack.Pixel(28) },
                            Modifier = new SizeElement(360, 56)
                                .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                                .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1)),
                            Children = new Element[]
                            {
                                Cell("A", 0, 0), Cell("B", 0, 1), Cell("C", 0, 2),
                                Cell("D", 1, 0), Cell("E", 1, 1), Cell("F", 1, 2),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.FlexBox,
                            FlexDirection = FlexDirection.Row,
                            Modifier = new SizeElement(360, 32)
                                .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                                .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1)),
                            Children = new Element[]
                            {
                                FlexCell("Grow=1", grow: 1),
                                FlexCell("固定", grow: 0),
                                FlexCell("Grow=2", grow: 2),
                            },
                        },
                        new ContainerElement
                        {
                            Layout = LayoutKind.Canvas,
                            Modifier = new SizeElement(360, 48)
                                .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                                .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1)),
                            Children = new Element[]
                            {
                                CanvasCell("左上", left: 8, top: 6),
                                CanvasCell("右下", right: 8, bottom: 6),
                            },
                        },
                        Text("通用浮层 Flyout（点按钮开关，面板在锚点下方展开，外点关闭）：", 12, Dim),
                        ctx.Flyout(
                            ctx.Button(ButtonVariant.Outlined, null, true, false, Text("浮层锚点", 13, Foreground)),
                            new ContainerElement
                            {
                                Layout = LayoutKind.Box,
                                Modifier = new SizeElement(180, 64)
                                    .Then(new BackgroundElement(ThemeAmbient.Peek.CardBackgroundFillColorTertiary))
                                    .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1))
                                    .Then(new PaddingElement(new Thickness(12, 12, 12, 12))),
                                Children = new Element[] { Text("浮层内容（点外关闭）", 13, Foreground) },
                            }),
                        Text("工具提示 Tooltip（悬停下框约半秒显示提示）：", 12, Dim),
                        ctx.Tooltip(
                            new ContainerElement
                            {
                                Layout = LayoutKind.Box,
                                Modifier = new SizeElement(160, 36)
                                    .Then(new BackgroundElement(ThemeAmbient.Peek.SubtleFillColorSecondary))
                                    .Then(new PaddingElement(new Thickness(12, 10, 12, 10))),
                                Children = new Element[] { Text("悬停此处", 13, Foreground) },
                            },
                            "这是一个工具提示"),
                        Text("日期选择器（点选择头展开月历，点日期回写并关闭；展开后方向键移动、Space 选定）：", 12, Dim),
                        new DatePickerElement
                        {
                            SelectedDate = pickedDate,
                            Expanded = dateOpen,
                            OnToggleExpand = () => setDateOpen(!dateOpen),
                            OnDateSelected = date =>
                            {
                                setPickedDate(date);
                                setDateOpen(false);
                            },
                            OnDismissRequest = () => setDateOpen(false),
                            Placeholder = "选择日期",
                            Style = TextStyle.Default with { FontSize = 13, Color = Foreground },
                        },
                        Text("时间选择器（点选择头展开步进面板，点箭头步进即回写；展开后 ↑/↓ 按列步进、Space 确认）：", 12, Dim),
                        new TimePickerElement
                        {
                            Value = pickedTime,
                            Expanded = timeOpen,
                            OnToggleExpand = () => setTimeOpen(!timeOpen),
                            OnValueChange = value =>
                            {
                                setPickedTime(value);
                                setTimeOpen(false);
                            },
                            OnDismissRequest = () => setTimeOpen(false),
                            MinuteStep = 15,
                            Style = TextStyle.Default with { FontSize = 13, Color = Foreground },
                        },
                        Text("矢量图标（SVG 路径数据：同一数据多尺寸缩放；含染色、EvenOdd 镂空与组裁剪）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 16,
                            Children = new Element[]
                            {
                                new VectorImageElement { Image = HeartIcon, DesiredSize = new Size(24, 24), ContentDescription = "爱心" },
                                new VectorImageElement { Image = StarIcon, DesiredSize = new Size(32, 32), ContentDescription = "星形" },
                                new VectorImageElement { Image = HomeIcon, DesiredSize = new Size(16, 16), ContentDescription = "主页" },
                                new VectorImageElement { Image = HeartIcon, DesiredSize = new Size(24, 24), TintColor = Color.Hex(0xE74856), ContentDescription = "染色爱心" },
                                new VectorImageElement { Image = RingIcon, DesiredSize = new Size(24, 24), ContentDescription = "镂空圆环" },
                                new VectorImageElement { Image = ClippedIcon, DesiredSize = new Size(48, 48), ContentDescription = "组裁剪环带" },
                                new VectorImageElement { Image = GradientHeartIcon, DesiredSize = new Size(24, 24), ContentDescription = "渐变爱心" },
                                new VectorImageElement { Image = RadialIcon, DesiredSize = new Size(24, 24), ContentDescription = "径向渐变圆" },
                            },
                        },
                        Text("渐变文本（TextStyle.Brush 压过 Color，水平红→蓝）：", 12, Dim),
                        new TextElement
                        {
                            Text = "Gradient Text 渐变文本",
                            Style = TextStyle.Default with
                            {
                                FontSize = 26,
                                Weight = FontWeight.Bold,
                                Brush = Brush.HorizontalGradient(new[]
                                {
                                    Color.Hex(0xE74856), Color.Hex(0x0078D4),
                                }),
                            },
                        },
                        Text("TreeView（扁平化：父子共享一个滚动器，点根节点展开/收起）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Children = new Element[]
                            {
                                new ContainerElement
                                {
                                    Layout = LayoutKind.Box,
                                    Children = new Element[]
                                    {
                                        new LazyListElement
                                        {
                                            State = _treeState,
                                            ItemCount = () => treeRows.Count,
                                            ItemFactory = i => TreeRow(
                                                treeRows[i],
                                                () => setTreeExpanded(treeExpanded ^ (1 << treeRows[i].Root))),
                                            KeySelector = i => treeRows[i].Label,
                                            AnimateItems = true,
                                            BeyondBoundsItemCount = 4,
                                        },
                                    },
                                }.Size(320, 150),
                                ctx.Scrollbar(_treeState, visibility: ScrollbarVisibility.Auto),
                            },
                        }.Size(332, 150).Clip(8).Background(Card),
                        Text("嵌套列表（各自独立滚动器：外层根列表 + 内层限高子列表，滚轮/拖动内层优先、到顶让位外层）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Children = new Element[]
                            {
                                new ContainerElement
                                {
                                    Layout = LayoutKind.Box,
                                    Children = new Element[]
                                    {
                                        new LazyListElement
                                        {
                                            State = _nestedOuterState,
                                            ItemCount = () => 5,
                                            ItemFactory = i => NestedRoot(ctx, i),
                                            KeySelector = i => i,
                                            BeyondBoundsItemCount = 2,
                                        },
                                    },
                                }.Size(320, 150),
                                ctx.Scrollbar(_nestedOuterState, visibility: ScrollbarVisibility.Auto),
                            },
                        }.Size(332, 150).Clip(8).Background(Card),
                        Text("内嵌虚拟列表（无界直放页面滚动流：借页面视口只物化可见切片，页面滚动驱动，定位委托页面滚动）：", 12, Dim),
                        Text($"内嵌首项={_embeddedState.FirstVisibleIndex}", 11, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 8,
                            Children = new Element[]
                            {
                                OutlinedButton(ctx, "定位到第 500 项", () => _embeddedState.BringItemIntoView(499, ScrollAlignment.Center)),
                                OutlinedButton(ctx, "回到顶部", () => _embeddedState.ScrollToItem(0)),
                            },
                        },
                        new LazyListElement
                        {
                            State = _embeddedState,
                            ItemCount = () => 1000,
                            ItemFactory = i => Text($"内嵌项 {i + 1}", 13, Foreground),
                            KeySelector = i => i,
                            BeyondBoundsItemCount = 4,
                        },
                            },
                        }.Padding(28),
                    },
                },
                // 页面滚动条：覆盖层贴窗口右缘（Auto 空闲仅细线，滚动/悬停展开带箭头）。
                new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = new Element[]
                    {
                        ctx.Scrollbar(_pageState, visibility: ScrollbarVisibility.Auto),
                    },
                }.FillMax(),
            },
        }.FillMax().Background(Page);
    }

    /// <summary>演示用嵌套连接：前置全消费用户输入增量并拦截飞行（拖动/滚轮/松手飞行皆不动，外层页面也不接管）。</summary>
    private sealed class BlockLazyConnection : INestedScrollConnection
    {
        public float OnPreScroll(float availableDelta, NestedScrollSource source) =>
            source == NestedScrollSource.UserInput || source == NestedScrollSource.Wheel ? availableDelta : 0f;

        public float OnPreFling(float availableVelocity) => availableVelocity;
    }

    /// <summary>单个 Stretch 演示格：100×80 盒内放图片 + 下方标签。</summary>
    private Element StretchDemo(string label, Stretch stretch) =>
        new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 4,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Children = new Element[]
                    {
                        _demoImage is null
                            ? Text("无图片", 11, Dim)
                            : new ImageElement
                            {
                                Image = _demoImage,
                                Stretch = stretch,
                                ContentDescription = label,
                            },
                    },
                }.Size(100, 80).Clip(6).Background(ButtonColor),
                Text(label, 11, Dim),
            },
        };

    // 标准按钮一律走真按钮组件（描边变体），不再用容器手拼。
    private Element OutlinedButton(RenderContext ctx, string label, Action onClick) =>
        ctx.Button(ButtonVariant.Outlined, onClick, true, false, Text(label, 14, Foreground));

    // 进度填充动画规格：共享同一实例（描述符相等性按引用）。
    private static readonly TweenSpec<float> ProgressTween = new(300, easing: EasingFunctions.Linear);

    // 滚动状态须长期持有（组件实例字段），元素每次渲染引用同一份。
    private readonly ScrollState _scrollState = new();

    // 最外层页面滚动器状态（同上）。
    private readonly ScrollState _pageState = new();

    // 虚拟列表状态（同上，长期持有）。
    private readonly LazyListState _lazyState = new();
    private readonly LazyGridState _gridState = new();
    private readonly LazyStaggeredGridState _staggeredState = new();
    private readonly PagerState _pagerState = new();

    /// <summary>普通滚动列中标记行的 BringIntoView 请求器（演示用，跨渲染复用同一实例）。</summary>
    private readonly BringIntoViewRequester _markerRequester = new();
    private readonly LazyListState _treeState = new();
    private readonly LazyListState _nestedOuterState = new();
    private readonly LazyListState[] _nestedInnerStates = CreateStates(5);

    /// <summary>内嵌虚拟列表状态（无界套在页面滚动里，借页面视口切片物化；M77 演示）。</summary>
    private readonly LazyListState _embeddedState = new();

    private static LazyListState[] CreateStates(int count)
    {
        var states = new LazyListState[count];
        for (var i = 0; i < count; i++)
            states[i] = new LazyListState();
        return states;
    }

    // 嵌套范式的外层项：根标题 + 限高内层虚拟子列表（各自独立滚动器；限高=独立模式，
    // 不限高则内层走内嵌模式借外层视口，见下方内嵌演示）。
    private Element NestedRoot(RenderContext ctx, int index) =>
        new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 4,
            Children = new Element[]
            {
                Text($"嵌套根 {index + 1}（展开）", 13, Foreground),
                new ContainerElement
                {
                    Layout = LayoutKind.Row,
                    Children = new Element[]
                    {
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Children = new Element[]
                            {
                                new LazyListElement
                                {
                                    State = _nestedInnerStates[index],
                                    ItemCount = () => 20,
                                    ItemFactory = j => Text($"嵌套子项 {index + 1}-{j + 1}", 12, Dim),
                                    KeySelector = j => j,
                                    BeyondBoundsItemCount = 3,
                                },
                            },
                        }.Size(280, 72),
                        ctx.Scrollbar(_nestedInnerStates[index], visibility: ScrollbarVisibility.Auto),
                    },
                }.Size(292, 72).Clip(6).Background(ButtonColor),
            },
        };

    // TreeView 扁平行：深度缩进；根行整行可点切换展开（子行点击无操作）。
    private static Element TreeRow((int Depth, string Label, int Root) row, Action toggle)
    {
        var element = new ContainerElement
        {
            Layout = LayoutKind.Box,
            Children = new Element[] { Text(row.Label, 13, row.Depth == 0 ? Foreground : Dim) },
        };
        var insets = new Thickness(row.Depth * 18 + 8, 4, 8, 4);
        // 根行整行可点：Clickable 在 Padding 外层（命中含内边距）；子行仅缩进。
        return row.Depth == 0 ? element.Clickable(toggle).Padding(insets) : element.Padding(insets);
    }

    private static Element Progress(double value)
    {
        const double width = 220;
        const double height = 3;

        // 填充不参与布局：固定全宽矩形，靠左轴心缩放表达进度，由组合层动画补间（布局零变化）。
        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                }.Size(width, height)
                .VisualProperties(
                    scaleX: Math.Max(Math.Clamp(value, 0, 1), 0.001),
                    scaleY: 1,
                    scalePivot: new PivotFraction(0, 0.5),
                    scaleXTransition: ProgressTween,
                    scaleYTransition: ProgressTween)
                .Background(Accent),
            },
        }.Size(width, height).Clip(height / 2).Background(Track);
    }

    // 性能测试条（色块）：宽度逐帧变化走布局管线（量测/排列/绘制每帧重做），与组合缩放条对比。
    private static Element LayoutWidthBar(float value)
    {
        const double width = 220;
        const double height = 3;

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                }.Size(Math.Clamp(value, 0f, 1f) * width, height).Background(Accent),
            },
        }.Size(width, height).Clip(height / 2).Background(Track);
    }

    // 性能测试条（文本）：宽度逐帧变化迫使文本在新宽度下重新整形/断行，量测文本布局成本。
    private static Element TextWidthBar(float value)
    {
        const double width = 220;
        const double height = 20;

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Children = new Element[]
                    {
                        new TextElement
                        {
                            Text = "性能测试文本 ABCDEFGHIJ 0123456789",
                            Style = TextStyle.Default with
                            {
                                FontSize = 12,
                                Color = Foreground,
                                Wrapping = TextWrapping.WrapWithOverflow,
                            },
                        },
                    },
                }.Size(Math.Clamp(value, 0f, 1f) * width, height),
            },
        }.Size(width, height).Clip(4).Background(ButtonColor);
    }

    // 进/出过渡面板：固定 Key 让它在离场保留期间能被同一身份复活；淡入 + 从下方上滑（对称）。
    private static Element TransitionPanel() =>
        new ContainerElement
        {
            Key = ElementKey.From("transition-panel"),
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = new Element[] { Text("过渡面板（淡入 + 上滑）", 13, AccentForeground) },
        }.Size(220, 38)
        .Transition(Transition.Fade + Transition.Slide(TransitionEdge.Bottom, 24), PanelTween)
        .Clip(6)
        .Background(Accent);

    private Element[] ScrollRows()
    {
        var rows = new Element[10];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = Text($"滚动行 {i + 1}：拖动我试试", 13, Foreground);

        // 第 8 行为标记行：挂 BringIntoView 请求器，点上方按钮可滚到它。
        rows[7] = rows[7].BringIntoViewRequester(_markerRequester);

        return rows;
    }

    // 基础布局组件冒烟:格子/弹性子项均为带底边框的盒子 + 居中文本。
    private static Element Cell(string label, int row, int column) =>
        new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = new GridCellElement(row: row, column: column)
                .Then(new BackgroundElement(ThemeAmbient.Peek.CardBackgroundFillColorDefault))
                .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1)),
            Children = new Element[] { Text(label, 12, Foreground) },
        };

    private static Element FlexCell(string label, double grow) =>
        new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new FlexItemElement(grow: grow)
                .Then(new BackgroundElement(ThemeAmbient.Peek.CardBackgroundFillColorDefault))
                .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1)),
            Children = new Element[] { Text(label, 12, Foreground) },
        };

    private static Element CanvasCell(string label, double? left = null, double? top = null, double? right = null, double? bottom = null) =>
        new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new CanvasPlacementElement(left: left, top: top, right: right, bottom: bottom)
                .Then(new BackgroundElement(ThemeAmbient.Peek.CardBackgroundFillColorDefault))
                .Then(new BorderElement(ThemeAmbient.Peek.CardStrokeColorDefault, 1))
                .Then(new PaddingElement(new Thickness(6, 2, 6, 2))),
            Children = new Element[] { Text(label, 12, Foreground) },
        };

    private static Element Text(string value, double size, Color color, bool bold = false) =>
        new TextElement
        {
            Text = value,
            Style = TextStyle.Default with
            {
                FontSize = size,
                Weight = bold ? FontWeight.Bold : FontWeight.Normal,
                Color = color,
            },
        };
}
