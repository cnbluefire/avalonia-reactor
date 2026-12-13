# Reactor.Gallery 约定与知识

本目录是控件展示应用（对照 WinUI Gallery / microsoft-ui-reactor 的 ReactorGallery）。
本文记录 Gallery 自身的结构、路由、目录格式与本机操作约定；框架级约定见仓库根 `AGENTS.md` 与 `Plan.md`（尤其 §7）。

## 文件地图

| 文件 | 职责 |
|---|---|
| `App.cs` | Avalonia 应用入口（FluentTheme 仅供窗口 chrome，内容全走 Reactor 自绘） |
| `GalleryWindow.cs` | 窗口承载：`ReactorHost` + 主题同步（`ApplyTheme` 改宿主主题与窗底色）、帧率浮层回调接线 |
| `GalleryComponent.cs` | 外壳：TitleBar（返回/窗格钮/搜索/主题钮）+ NavigationView（两级树）+ 路由状态 |
| `GalleryCatalog.cs` | 目录数据（分类/控件表）+ 主页/分类页/设置页组件 + 单控件页分发（`ControlPageFor`） |
| `GalleryControlPages.cs` | 单控件页（Basic Input / Collections / Date and Time 三类） |
| `GalleryControlPages2.cs` | 单控件页（Dialogs / Layout / Menus / Navigation / Status 五类） |
| `GalleryPages.cs` | 共用件：`Section`（样例节）、`CodeBlock`（折叠源码+行号+Copy）、`Txt`/`Muted` 文本助手、`DemoRow`/`LazyRow` |

## 两级路由（§7.4，WinUI Gallery 式）

路由状态是单个字符串，三种形态 + 设置页：

- `home`：主页（分类卡片网格，UniformGrid 3 列）
- `cat:<分类键>`：分类页（控件行卡列表）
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

1. 在对应 `GalleryControlPages{,2}.cs` 写单控件页（见下「单控件页写法」），方法名 `{PascalKey}ControlPage_Render`；
2. 在 `GalleryCatalog.cs` 的 `Controls` 表加一行（Key/CategoryKey/Label/Description）；
3. 在 `ControlPageFor` 的 switch 加一分支映射到生成元素类型。

## 单控件页写法

每页一个 `[Composable]` 方法，只持有本页样例需要的状态钩子，返回值是原生的 `Section`：

```csharp
[Composable]
public static Element ButtonControlPage_Render(RenderContext ctx)
{
    var (clicks, setClicks) = ctx.UseState(0);

    return new GalleryPages.Section("Button",
        "强调 / 标准 / 微妙三变体……",
        "ctx.Button(ButtonVariant.Filled, onClick, true, false, Text(\"保存\"))",
        DemoRow(ctx.Button(...)));
}
```

- `Section(title, description, code, content)`：标题行 + 活样例盒（边框/圆角/内边距）+ 说明 + 可折叠源码块——即单控件页本体，不再另加页面大标题。
- 50 个现有单控件页是自原 8 张分类长页逐节抽取的（脚本按节边界 + 引用钩子子集切分，样例全文未改）；原共享计数（如 Button 页的 clicks）拆分后每页独立、归零属正常。
- **不要恢复 Status 页 ScrollBar 样例**（#21 已删；ScrollBar 控件本体是滚动条基础设施，保留）。

## 图标

- 只用 Segoe Fluent 图标字形（`IconImages.*16`，定义在框架 `Core/Drawing.cs`），不手绘、不拿系统字体凑字形。
- 分类图标已有全套（`CatBasicInput16` 等）、主页用 `NavHome16`、设置用框架内置齿轮。新字形按既有流程自 `SegoeIcons.ttf` 抽取轮廓加进 `IconGlyphs`/`IconImages`，不要在本目录另行造图。

## 设置页（§7.5）

- 由 NavigationView 内置设置项进入（`isSettingsVisible: true`，保留 Tag `Controls.NavigationViewSettingsTag` = `__settings`），脚部主题项在其下。
- 深色模式开关与 TitleBar 主题钮**共用同一 `dark` 状态**（双向同步，单一事实源在 `GalleryComponent`）。
- 帧率浮层开关经 `GalleryComponent` 的 `onFrameStatsToggle` 回调直连宿主 `ReactorHost.FrameStatsOverlayEnabled`（`GalleryWindow` 接线）。
- 其余设置项预留、不要加。

## 主题

- 初始深色。`dark` 状态在 `GalleryComponent`，经 `onThemeToggle` → `GalleryWindow.ApplyTheme` 同步宿主 `UiTheme` 与 Avalonia 窗底色。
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
- `Node.Position` 是根空间坐标（与 dump bounds 同源），不要逐级累加祖先 Position。
