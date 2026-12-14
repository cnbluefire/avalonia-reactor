# Reactor.Gallery 约定与知识

本目录是控件展示应用（对照 WinUI Gallery / microsoft-ui-reactor 的 ReactorGallery）。
本文记录 Gallery 自身的结构、路由、目录格式与本机操作约定；框架级约定见仓库根 `AGENTS.md` 与 `Plan.md`（尤其 §7）。

## 文件地图

| 文件 | 职责 |
|---|---|
| `App.cs` | Avalonia 应用入口（FluentTheme 仅供窗口 chrome，内容全走 Reactor 自绘） |
| `GalleryWindow.cs` | 窗口承载：`ReactorHost` + 主题同步（`ApplyTheme` 改宿主主题与窗底色）、帧率浮层回调接线 |
| `GalleryComponent.cs` | 外壳（`[Composable]` 渲染体）：TitleBar（返回/窗格钮/搜索/主题钮）+ NavigationView（两级树）+ 路由状态 |
| `GalleryCatalog.cs` | 目录数据（分类/控件表）+ 主页/分类页/设置页组件 + 单控件页分发（`ControlPageFor`） |
| `GalleryPagesBasicInput.cs` | 单控件页（Basic Input 分类） |
| `GalleryPagesCollections.cs` | 单控件页（Collections 分类） |
| `GalleryPagesDateTime.cs` | 单控件页（Date and Time 分类） |
| `GalleryPagesDialogs.cs` | 单控件页（Dialogs and Flyouts 分类） |
| `GalleryPagesLayout.cs` | 单控件页（Layout and Media 分类，含 Grid/Flex 格子助手） |
| `GalleryPagesMenus.cs` | 单控件页（Menus 分类） |
| `GalleryPagesNavigation.cs` | 单控件页（Navigation 分类） |
| `GalleryPagesStatus.cs` | 单控件页（Status and Info 分类） |
| `GalleryShared.cs` | 共用件：`Section`（样例卡，SampleCard 形态）、`CodeBlock`（折叠源码+行号+Copy)、`Txt`/`Muted` 文本助手、`DemoRow`/`LazyRow` |

## 两级路由（§7.4，WinUI Gallery 式）

路由状态是单个字符串，三种形态 + 设置页：

- `home`：主页（Hero 标题 + 浏览分类卡片网格 + 最近添加卡片网格；UniformGrid 3 列）
- `cat:<分类键>`：分类页（标题 + 本分类计数副标题 + 控件卡片网格，UniformGrid 3 列）
- `ctrl:<控件键>`：单控件页
- `settings`：设置页（NavigationView 内置设置项，见下）

规则：

- **选中映射**：`selectedTag` = home→`home`、分类→分类键、控件→控件键、设置→`__settings`。
- **返回**：控件页→其分类页；分类页/设置页→主页。TitleBar 返回钮 `isBackEnabled` 仅在非主页。
- **滚动复位**：页面 Scroll 的 `ScrollState` 用 `ctx.UseMemo(() => new ScrollState(), route)` 按路由重建，切页即回顶。
- **导航树**：一级为分类（可展开，`NavigationItem.Children` 为控件项）；分类行点击 = 展开 + 进分类页（框架行为）；选中控件的祖先组自动展开（NavigationView 的派生展开集，见框架侧）。搜索框（TitleBar AutoSuggestBox）选项 = 全部控件标签 + 分类标签，选中直达。
- 页脚：主题切换项（Tag `__theme`，标签随状态在「浅色主题/深色主题」互换）。

## 目录格式（加控件看这里）

`GalleryCatalog.cs` 中两张表是唯一目录源：

```csharp
public sealed record GalleryCategory(string Key, string Label, string English);
public sealed record GalleryControl(string Key, string CategoryKey, string Label, string Description);
```

- 分类键沿用：`Basics / Collections / DateTime / Dialogs / Layout / Menus / Navigation / Status`（导航 Tag 直接用键）。
- 控件键全表唯一（短横小写，如 `toggle-button`），同时是 NavigationView 子项 Tag 与路由后缀。
- `Label` = 单控件页 Section 标题（导航子项与卡片标题同源）；`Description` = 卡片副文案（首句说明）。

新增控件的步骤：

1. 在对应分类的 `GalleryPages*.cs` 写单控件页（见下「单控件页写法」），方法名 `{PascalKey}ControlPage_Render`；
2. 在 `GalleryCatalog.cs` 的 `Controls` 表加一行（Key/CategoryKey/Label/Description）；
3. 在 `ControlPageFor` 的 switch 加一分支映射到生成元素类型。

## 单控件页写法

每页一个 `[Composable]` 方法，只持有本页样例需要的状态钩子；返回值是页头（28px 标题 + 说明）+ 一个 `Section` 样例卡：

```csharp
[Composable]
public static Element ButtonControlPage_Render(RenderContext ctx)
{
    var (clicks, setClicks) = ctx.UseState(0);

    return new Column
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        Spacing = 16,
        Children = new Element[]
        {
            new Column
            {
                Spacing = 4,
                Children = new Element[]
                {
                    Txt("Button", 28, bold: true),
                    Muted("强调 / 标准 / 微妙三变体……"),
                },
            },
            new Section(null, null,
                "new Controls.Button(ButtonVariant.Filled, onClick, true, false, new Element[] { Text(\"保存\") })",
                DemoRow(new Controls.Button(...))),
        },
    };
}
```

- `Section(title, description, code, content)` 的现行渲染（对照参考 GalleryControls.SampleCard）：可选小标题 + 边框卡（卡底 CardBackground、样例区 SolidBackground 实底仅上圆角、底部 Source code 折叠头）。单控件页的标题/说明已上移页头，故传入的 title/description 为 null。
- 50 个现有单控件页是自原 8 张分类长页逐节抽取的（脚本按节边界 + 引用钩子子集切分，样例全文未改）；原共享计数（如 Button 页的 clicks）拆分后每页独立、归零属正常。
- **不要恢复 Status 页 ScrollBar 样例**（#21 已删；ScrollBar 控件本体是滚动条基础设施，保留）。

## 图标

- 只用 Segoe Fluent 图标字形（`IconImages.*16`，定义在框架 `Core/Drawing.cs`），不手绘、不拿系统字体凑字形。
- 分类图标已有全套（`CatBasicInput16` 等，码位与参考导航字形一致：E73A/E80A/EC92/E15F/E8A1/E74E/E700/E8F2，Home=E80F）、设置用框架内置齿轮（标签经 `settingsItemLabel` 传「设置」）。新字形按既有流程自 `SegoeIcons.ttf` 抽取轮廓加进 `IconGlyphs`/`IconImages`，不要在本目录另行造图。
- NavigationView 展开 chevron 用细字形 E76C/E70D（`ChevronRight12`/`ChevronDown12`，12px）：禁用 ScrollBar 的 EDDA 粗箭头（`ChevronRight8`）于导航菜单场景。Menu 子菜单箭头、TreeView 展开箭头同理。
- Expander 与源码折叠头（WinUI Expander 语义）：chevron 在**行右端**，**收起朝下（E70D）、展开朝上（E70E）**——不要改成右/下朝向。
- 已知差异（对参考计划）：参考每控件卡用专有 PNG 图标、源码块带语法高亮，我们无逐控件选图（控件卡为纯文本卡、主页卡用分类图标字形）且源码为单色等宽文本；结构/尺寸/动效已按参考源码对齐（卡 300×92 语义、高 92、内边距 12、圆角 4）。

## 设置页（§7.5）

- 由 NavigationView 内置设置项进入（`isSettingsVisible: true`，保留 Tag `Controls.NavigationViewSettingsTag` = `__settings`）；窗格左下角最底即设置项——页脚**不再放主题切换项**（主题切换只走 TitleBar 钮与本页「深色模式」开关，与参考一致）。
- 深色模式开关与 TitleBar 主题钮**共用同一 `dark` 状态**（双向同步，单一事实源在 `GalleryComponent`）。设置卡为参考形态：卡宽上限 600 左对齐、标题 + 分隔线 + 内容行（框架侧注意：父列 HorizontalContentAlignment=Stretch 时子项排列满宽、MaxSize 只压测量——设置根列勿设 Stretch，卡内列才设）。
- 帧率浮层开关经 `GalleryComponent` 的 `onFrameStatsToggle` 回调直连宿主 `ReactorHost.FrameStatsOverlayEnabled`（`GalleryWindow` 接线）。
- 其余设置项预留、不要加。

## 主题

- 初始浅色（对照参考 Gallery 默认浅色）。`dark` 状态在 `GalleryComponent`，经 `onThemeToggle` → `GalleryWindow.ApplyTheme` 同步宿主 `UiTheme` 与 Avalonia 窗底色。
- 文本助手 `Txt` 的默认色取 `ThemeAmbient.Peek`（不订阅重组，靠根帧主题切换时整体重解析）。

## 构建 / 运行 / 测试

- 构建前先关掉在跑的 Gallery/Demo 进程，否则 `Reactor.dll` 被锁、构建静默失败（MSB3027）。
- 构建：`dotnet build demo/Reactor.Gallery/Reactor.Gallery.csproj`（在仓库目录下执行）。
- 测试在仓库根目录：`dotnet test AvaloniaReactor.slnx --nologo`；Gallery 外壳的逻辑回归在 `tests/Reactor.Declarative.Tests` 的 `GalleryTortureTests` / `GalleryShellSwitchTests` / `TextVisibilityTests` / `NavViewAlignmentTests`（真实字体量测 + 合并式点击时序 + 整树审计）。
- 外壳测试的点击时序约定：事件一口气发出（Move/Press/Release 不穿插帧）、随后排空重组+布局至静止；逐事件跑帧会让按压捕获跨重组失效。分类行点击在窗格展开多子项后可能被推离窗格视口，控件直达优先走「主页 → 分类卡 → 控件卡」（卡片恒在首屏）。

## 调试器与 UIA 关联（取证路径）

- 带调试管道启动：环境变量 `REACTOR_DEBUG_AUTOCONNECT=1` + 参数 `--reactor-debug-pipe=<名>`（MCP 服务 `tools/ReactorMcp` 的 `start_session` 分配管道名；或应用内编程式 `ReactorDebug.Connect`）。
- MCP 工具：`dump_element_tree / dump_node_tree / dump_visual_tree`（大快照走文件交接）、`bring_into_view`（按 dump id / automationId / 文本 / 类型定位并滚入视口，alignment 支持 minimal/start/center/end）。
- **AutomationId 规范**：UIA 元素的 AutomationId 取语义配置的 TestTag，未设时用语义数字 id（owner 内按布局节点身份分配、重建保持、语言无关）。它必须跨实例稳定（见 UIA 准则：同元素任何实例同值、同级唯一），**绝不要用调试路径 id 冒充**。
- **关联方式（反向设计）**：Node dump 中宿主语义的节点带 `automationId` 字段，值与 UIA 元素 AutomationId 同源同值——以该字段为 join 键在两棵树间跳转（dump 里的 automationId == UIA 元素的 AutomationId 即同一元素）；反向用 `bring_into_view(automationId=…)` 从 UIA id 直达调试器节点。
- 本机自动化注记：UIA 元素下标在每次状态刷新后会重排，操作前必须重新抓取树、不要跨刷新复用下标；`press_key` 支持 `escape/tab/down/return` 等键名。

## 已知怪癖（别误判为 bug）

- 页面 ScrollNode 的排布矩形可比根客户区高出标题栏 48px（内容区在TitleBar 下方起算），`bring_into_view` 的 Minimal 可能据排布矩形判定"已可见"而实际在视觉下缘；需要强制到位时用 `alignment: "start"`。
- Grid（UniformGrid）走 Avalonia Grid 算法移植（Plan §7.7 阶段 4）：空定义默认单星轨道、子项按格约束量测、期望尺寸是各轨道 MinSize 之和而填满发生在排列期；排查格内子项先查 dump 的 ArrangedSize 再怀疑。
- 图标显粗多半出在渲染层而非字形：VectorImage 的 tint 曾凭空给每条路径加 1 单位描边（2026-12-14 已修为「tint 只重着色、默认不描边」）；字形本身与 WinUI FontIcon 同源同尺寸（em 制缩放）。
- 布局元素（§7.7）：`Container` 是抽象基类，`Box`/`Row`/`Column`/`Grid`/`Canvas`/`FlexBox` 是各自独立的元素（LayoutKind 已删）；内边距只走 Padding 修饰器。子项自身对齐走 `.AlignRight()` 等流式修饰器（缺失时 Box/Row/Column 回退容器内容对齐、Grid 默认拉满），内容对齐按元素只有相关轴存在（Row 只有 VerticalContentAlignment、Column 只有 HorizontalContentAlignment）；Row/Column 主轴剩余由 `Spacer`（默认权重 1）或 `.Weight(1)` 在量测期分配，不再有靠 Stretch 形状的隐式分配；父槽在排列期比分到的大时，多出主轴空间再按 Fill 权重补给加权子项（WinUI 排列契约补位）；增长方向的自身对齐不处理是刻意设计。Grid 子项定位用 `.GridCell(row, column, rowSpan, columnSpan)` 流式修饰器。
- `Node.Position` 是根空间坐标（与 dump bounds 同源），不要逐级累加祖先 Position。
