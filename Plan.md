# AvaloniaReactor 实施计划

> 目标：C#-only 的 Windows UI 框架。上半部分（协调器及以上）参考 `microsoft-ui-reactor`，
> 下半部分（协调器以下，不含协调器）参考 Compose；渲染复用 Avalonia 的 Composition，
> 布局和命中测试自建。
>
> 记录日期：2026-12-04

---

## 1. 总架构：切分线是 `Node`

```text
用户代码
  函数组件 Render（生成元素转发 Builder）
        │ 产生
        ▼
  Element 树                 一次性的“这次想长什么样”
        │
        ▼
  Reconciler                 对比新旧 Element 树，算出最小改动
        │ 产生一批变更
        ▼
  Commit                     这批变更
        │ 通过 NodeMutator 应用
        ▼
  Node 树                    长期存在的“屏幕上真实有什么”
        │
        ▼
  布局 → 绘制 → 分层 → 输入 → 动画 → 语义
        │
        ▼
  CompositionRoot            Avalonia 适配层
        │
        ▼
  CompositionVisual → 屏幕
```

- **上半部分**：函数组件生成元素、`Element`、`RenderContext`、`Reconciler`、`NodeFactory`、`Commit`、`Recomposer`。
- **下半部分**：`Node`、`NodeList`、`ModifierNode`、`MeasurePolicy`、`DrawList`、`HitTester`、`PointerInputEventProcessor`、`FrameClock`、`SemanticsTree`。
- **缝**：`NodeMutator`。协调器只通过它改 `Node` 树；它以下不再认识 `Element`。
- **Avalonia 只在 Rendering 层**：`CompositionRoot`、`DrawReplay`、`AvaloniaTextShaper`（单程序集内按文件夹分层，见 §2）。

详细类清单见：`microsoft-ui-xaml/docs/design-notes/reactor-architecture-two-halves.md`。

> 声明层重构选型（函数组件迁移）见 §5 决策行与 §6，已实施完成（2026-12-13）。


## 2. 项目结构（现状）

```text
avalonia-reactor/
  Plan.md
  AvaloniaReactor.slnx
  Directory.Build.props          # 公共构建属性
  Directory.Packages.props       # CPM 中央包版本（Avalonia 12.2.1）
  src/
    Reactor/                     # 单一程序集，三层按文件夹分层
      Core/                      # Node / 布局 / 绘制 / 命中 / 输入 / 焦点 / 动画 / 文本接口
      Declarative/               # Element / 函数组件帧 / Reconciler / NodeFactory
      Rendering/                 # 唯一允许 Avalonia.* 的层：CompositionRoot / DrawReplay / AvaloniaTextShaper
  tests/
    Reactor.Core.Tests/          # 不依赖 Avalonia
    Reactor.Declarative.Tests/   # 不依赖 Avalonia
    Reactor.Rendering.Avalonia.Tests/
    Reactor.Rendering.Avalonia.PixelTests/
    Reactor.Testing/             # 共享测试基座（假呈现器等）
  demo/
    Reactor.Demo/
```

依赖方向与硬规则：

1. `Core` 零 Avalonia；`Declarative` 零 Avalonia 引用与 `StyledProperty`/`IObservable` 样式面。
2. `Rendering` 是唯一允许出现 `Avalonia.*` 命名空间的层。
3. 只引用 Avalonia NuGet（12.2.1），不引用本地 `avalonia/` 源码工程；读其源码仅作参考。
4. 协调器只经 `INodeMutator` 改 Node 树，Core 不认识 Element。
5. 测试用 mock 替代文本整形等外部参与组件；纯逻辑流程用 `Reactor.Testing/FakePopupPresenter` 镜像真实呈现器。

---

## 3. 里程碑状态

已完成（细则见 git 历史，各条均为当时的实施与验收记录）：

| 范围 | 内容 |
|---|---|
| M0–M4 | 脚手架、Node 运行时、协调层、Avalonia 后端、演示验收 |
| M5–M22 | Compose 对齐：命中/三趟输入、图层/坐标变换、MeasurePolicy 布局、Modifier 两层模型、语义/焦点/动画、状态失效调度、虚拟列表、嵌套惯性链、滚动条、滚轮速度脉冲 |
| M23–M53 | BringIntoView、LazyGrid/StaggeredGrid、TextField 全套、图片链路、剪贴板/选词/IME、开关/滑杆/进度/Tab/Button 组件、主题对齐与浅深切换 |
| M54–M64 | 动画通道化设计铺垫、Node 内部化、功能/视觉分层、Clock 归位、12 个简单控件组件化与注册表、NodeFactory 去控件专属分支 |
| M65–M70 | Popup 体系：WinUI 摆放全模式、真实阴影、级联子菜单、双通道关闭、锚点 modifier 主路径 |
| M71 | 量测/排列分离（WinUI 契约）：ArrangeChildren/Placeable、Grid/Canvas/Flex、绘制前未排列门控 |
| M72 | 全库审计批次、三库合一单程序集、CPM、共享测试基座与 CI |
| M73–M74 | ComboBox 虚拟化弹窗面板；删除旧下拉元素族与三个专用节点，日期/时间头改为合成 |
| M75–M76 | 呈现器抽象(IPopupPresenter)与假呈现器镜像、全称对齐 BringIntoView、包装节点所有权修复 |
| M77 | 任意深度虚拟化（嵌入模式）：无界轴切片借祖先/窗口可视区 |

未完成 / 延期 / 受阻：

- **M54 弹出层样式**（用户延期）：不透明浮层面、日期/时间的 popup 面板样式；同系的 NumberBox Compact 可见性模式。
- **ListItem 拖拽重排未建**（第二批已含 ListItem/ListView/ListBox 的选择面；拖拽重排在后）。Carousel 未组装（Core Pager 的 PageSize.Fixed 已备，后续按需）。
- **TextField 样式与渲染分离**：已立项实施（见 §5 决策行）：纯输入能力拆为 `TextInput`，带边框样式的 `TextField` 改函数组件在外层组装。
- **IME 组字/取消/提交**：组件已接，待 Demo 手工验收矩阵。
- 受上游阻塞：Avalonia 12.2.1 位图缓存 API 未公开（仅批准私有访问 `Clip`/`Geometry.PlatformImpl`）；UIA Grid/GridItem 模式无公开接口；HighContrast 主题未实现（需系统色解析）；Checkbox 路径生长动画、触摸卡片式 ComboBox 布局延期。

## 4. 验收命令

在工作区根目录执行（跑前先关掉占用 DLL 的 Reactor.Demo）：

```powershell
dotnet test avalonia-reactor/AvaloniaReactor.slnx --nologo
```

---

## 5. 进度记录

| 日期 | 完成项 | 备注 |
|---|---|---|
| 2026-12-12 | M72 全库审计修复·批次 A（正确性小项） | 用户定调全部修复。量测执行清空旧排列尺寸（PlaceAt 保留语义只在同次量测内有效）；遗留 Place 期望尺寸站点全部显式 Arrange(MeasuredSize) 封印（Column 非拉伸分支、日期/时间格、Progress/Scrollbar 内容、Popup 内容根、Lazy 三件套窗口内容与项、Scroll 内容、Slider 拇指/圆点、TextField 光标），不再继承过期拉伸；EnterExitTransition 描述符更新真正写入节点（Combined 可变）；PopupAnchorElement 相等性补 DefaultButton；模态守卫让位于外点关闭转发（Press/Wheel/Escape 先尝试关闭最上层轻Dismiss 浮层）；离场期间受影响通道归离场所有（逐通道动画不再同趟拉回自然值）、缩放枢轴归过渡所有、复活标志置真防误重播、StopAll 清终值记录；呈现器失活订阅按窗体实例比对重订阅并关窗解绑（原布尔标志永不重置、换窗不重订）；绘制刷新循环上限 8 防活锁；DrawReplay 未知图片/路径降级跳过、空阴影规格不越界；帧时钟续体异步化 + 取消回调内不同步 Dispose 防死锁；树同步异常整树重标脏重试且剪枝必走 finally |
| 2026-12-12 | M72 全库审计修复·批次 B（泄漏与复用判定） | 组件登记表清扫：每趟协调后扫已脱离树（父链不到引擎根且无树根标记）的记录跑效应清理出表，防钩子/动画永久泄漏；协调器按身份缓存淘汰：节点替换/摘除/退场摘除时按身份子树清下拉滚动状态、阴影淡入状态、合成项实例（防新宿主继承旧偏移/WasExpanded 粘滞）；合成下拉项实例改按（宿主身份，索引）隔离（组件有交互态，跨宿主共享会串扰）；CanReuse 改按具体节点 CLR 类型精确比较（15 个塌缩 Custom 种类不再同身份误复用）；PopupNode 构造即标记树根；宿主包装排列驱动：EditableDropdown/NumericUpDown 字段按槽宽伸展、Dropdown/DatePicker/TimePicker 锚填满槽；LazyGrid/Staggered/Pager 补排列视口轴不一致守卫（与 LazyList 同口径）；TextField 排列重排：多行按槽宽重排版、单行横滚保证光标可见（绘制原点/点选换算/GetCaretRectInRoot 三处偏移一致），回归测试覆盖两条路径 |
| 2026-12-12 | M72 拖动松手误选修复 + 废弃面清理 + 基础设施 | ①拖动误选：滚动接管（过阈值且实际滚动/回弹消费）时取消捕获路径上全部 Clickable 压下（内容跟手时本地坐标恒界内，Clickable 自身分不出拖动；处理器节点拖动态不受影响），主趟应用、弹窗内回弹、Final 回弹三处接管点，回归测试含点按对照（临时禁用修复验证过红）；②删废弃渲染路径 ReactorRoot/LayerHost/CompositionPresenter/RasterCacheBinder 及专属测试（保留式新路径为 CompositionRoot，Node.Draw 整树入口保留供测试/快照）；③删 intrinsic 子系统（IntrinsicMeasurable/Min-MaxIntrinsic* 全面删除：无生产调用方、近半 MeasurePolicy 默认返回 0、TextNode 返回过期布局，ParentData 单挂回 Measurable 接口；M71「保留待定」就此关闭）；④ScrollDiagnostics 内部化（Demo 经 InternalsVisibleTo 继续用，环境变量开启不变）；⑤中央包版本 Directory.Packages.props（工程不再带 Version）；⑥共享测试库 Reactor.Testing 收敛两份 diverged 的 ManualFrameClock 拷贝；⑦CI 工作流 .github/workflows/ci.yml（windows-latest 全量测试）。未做项与判定：Lazy 家族不强行合一（交互已在 ScrollPins/Behavior 层统一，布局策略各异，与 Compose 分立实现同形）；呈现器窗口生命周期无法在 Avalonia.Headless 覆盖（无 IPopupImpl 且无叠层，Popup.IsOpen 直接抛错）——开窗失败回退捕获扩至 InvalidOperationException，窗口行为仍靠 Demo 手测；弹簧动画测试两处裸 Advance+Delay 改 AdvanceAsync 确定性等待去抖。全量绿（Core 564+Declarative 83+Rendering 122+Pixel 28） |
| 2026-12-12 | M73 ComboBox 改 PopupAnchor 修饰器组件 + 面板虚拟化（决策） | 用户定：ComboBox 不再经 ExposedDropdownElement/EditableExposedDropdownElement+DropdownMenuNode 壳，改为纯组件 Render 选择头元素并直挂 PopupAnchorElement（定位能力已具备：Top 摆放/翻面钳制/MatchAnchorWidth/CenterItemIndex/MaxPopupHeight/装饰排除全在 ComputePlacement 与呈现器）；面板改 LazyList 虚拟化（不外包 ScrollElement，靠 MaxPopupHeight 有限封顶约束链）；居中/聚焦/方向键三处与全量物化的绑定在 Core 内部泛化（PopupNode snap 识别 LazyList 走 ScrollToItem+估算冻结、呈现器 EstimateContent 取估算项高、按数据索引的方向键+pending-focus 下一趟量测落焦），不新开公开面，补件用仅 ComboBox 内部的修饰器桥接共享 PopupState（FocusCenterItemOnOpen 等 internal 标志）；宽度语义用 MatchAnchorWidth 最小宽（按排列锚宽、内容更宽时面板长大，不裁长选项；放弃现声明宽 SizeElement 精确钉宽）；开焦目标改选中/居中项（现为文档首项，虚拟化下首项未物化不可达）；只读+可编辑一次做完（过滤/Enter 提交/关闭态打字跳转在组件层复刻）。通用 DropdownMenuElement 与右键菜单路径不变 |
| 2026-12-12 | M73 ComboBox 改 PopupAnchor 组件完成（只读+可编辑一次做完） | ComboBoxComponent 不再产出 ExposedDropdownElement/EditableExposedDropdownElement：选择头改为通用元素合成（只读：文本+箭头行+Clickable/Focusable/KeyHandler/Semantics；可编辑：内嵌 TextFieldElement+箭头盒，内部壳绘制节点统一边框并关字段自带边框），浮层经 PopupAnchorElement 直挂选择头（PlacementMode.Top/DecorationInsets/MatchAnchorWidth=true/CenterItemIndex/MaxPopupHeight/OnClosed 全走既有定位链）；面板改虚拟化：LazyList 直吃剩余视口（不外包 ScrollElement）、MaxVisibleItems/504 封顶不变、SplitOpen/阴影淡入状态由组件自持（打开沿新建）、面板宽内部钉位（ComboBoxPanelWidthPin 布局修饰器读锚排列宽，未排列回退声明宽，与 MatchAnchorWidth 最小宽同源）；关闭态打字跳转/可编辑过滤（子串忽略大小写）+Enter 提交首匹配在组件层复刻。Core 内部补件（不公开）：PopupNode 居中距识别 LazyList（ScrollToItem 估算落位+冻结值同口径，面板可见高对称轴）、呈现器 EstimateContent 对虚拟面板返回估算项高+真实偏移、PopupNode 方向键按数据索引跨窗（ScrollToItem+待焦）、打开态打字跳转对虚拟面板让位组件（仅物化子集语义不全）、PopupState 新增 FocusCenterItemOnOpen/FocusCenterArmed/PendingFocusIndex/LastFocusedItemIndex 内部字段（桥接内部修饰器置位：描述符排锚之前且恒不等以保证链重建时序）；项根加 FillMaxWidth 自拉满（LazyList 横轴松量测）。迁移中修的两处底层缺陷：①Node.MeasureInternal 有效位被量测尾赋值覆盖——改为世代比对，量测期自失效保留至下趟重测收敛（Popup 居中滚在量测尾写偏移的同类问题一并受益）；②Focusable.RequestFocus 在无所有者时按 FocusOwner 树根注册表（ConditionalWeakTable）刷新目标表重试，刚物化目标不再等不到所有者。新测试：1000 项虚拟化只物化窗口且居中偏移 17950、方向键跨窗落焦、打开态打字跳远匹配、拉伸选择头下面板跟随 320、编辑过滤+Enter；既有 ComboBox 几何断言迁移到 LazyList 寻址（面板宽 220/项宽 200/居中偏移 166 不变）。通用 DropdownMenuElement、ExposedDropdownElement 元素路径保留（非 ComboBox 使用面）。全量 802 绿（Core 564+Declarative 88+Rendering 122+Pixel 28），Demo 构建启动正常 |
| 2026-12-12 | M74 删除下拉家族 Element 与三大专用 Node（决策） | ComboBox 迁锚点修饰器后，DropdownMenuNode/ExposedDropdownAnchorNode/EditableDropdownAnchorNode 与其服务的 DropdownMenuElement/ExposedDropdownElement/EditableExposedDropdownElement/ExposedDropdownAnchorElement/EditableExposedDropdownAnchorElement 已无生产消费者（仅 Demo 示例与测试夹具）。用户定删：①日期/时间选择头改协调器合成通用头元素（文本+箭头行+Clickable/Focusable/KeyHandler/Semantics，与 ComboBox 只读头同形），壳节点 DatePickerNode/TimePickerNode 换 ContainerNode，打开落焦（选中日格/首列）改内部开焦桥接修饰器在锚更新时登记 OnFirstPopupMeasure（排在 PopupAnchorElement 之前）；②删三元素、两锚元素、三大 Node 及工厂/协调器分支、ElementKind 对应成员、合成项缓存；③Demo 下拉菜单示例改 PopupAnchorElement 直挂按钮、可编辑示例改 ComboBox 组件（展开态组件自持）；④测试迁移：Declarative DropdownTests 改锚点修饰器夹具，Core 锚节点直测（ExposedDropdownTests/EditableDropdownTests/DropdownTests 壳用例）删除并入组件测试，语义桥接用例改选择头合成面 |
| 2026-12-12 | M74 删除下拉家族 Element 与专用 Node 完成 | 删 Core 的 DropdownMenuNode/ExposedDropdownAnchorNode/EditableDropdownAnchorNode（DatePickerNode/TimePickerNode 壳类同删，CalendarGrid/TimePickerPanel 本体保留）、Element 的 DropdownMenuElement/ExposedDropdownElement/EditableExposedDropdownElement/ExposedDropdownAnchorElement/EditableExposedDropdownAnchorElement 与 ElementKind 对应成员、NodeFactory 创建/更新分支与 ExpectedNodeType 对应臂、ExpectedKind 死方法、协调器对应 ChildrenOf 臂/EditableDropdownChildren/SynthesizedComboBoxItem 及其缓存。日期/时间选择头改协调器合成通用头元素（文本+箭头行+Clickable/Focusable/KeyHandler/Semantics，交互源按身份缓存），壳节点换 ContainerNode(Box)，打开落焦（选中日格/今天格/首格、小时首列）改内部 PopupFocusBridgeElement 在内容根首测登记 OnFirstPopupMeasure（排锚修饰器之前、恒不等保证时序）；DropdownChildren 只剩日期/时间调用，matchAnchorWidth 与裂开/阴影状态机残余一并删（面板固定内边距 4）。Demo：下拉菜单示例改 PopupAnchorElement 直挂按钮（面板手搭+开焦桥接）、可编辑示例改 ComboBox 组件（展开态自持，删 editComboOpen 状态）。测试：Declarative DropdownTests 菜单用例改锚点夹具、日期/时间断言改合成头文本；Core 锚节点直测文件删除、壳用例删除、PopupTests 锚界用例去壳；SemanticsBridge 两例改 ComboBox 组件树（ExpandCollapse 跟随）；ComboBoxTests 补禁用态用例。附带确定性修复：Rendering 测试组合器加专用 UI 线程（TestComposition 懒启动专用线程完成平台初始化与组合器创建，五触碰类用例体经 Run marshaling 到该线程）——根因是 xUnit 执行线程在池中轮换、分发所有者线程不定，ServerCompositor 构造期 VerifyAccess 加 Lazy 缓存异常造成整类连环失败（与本里程碑改动无关的历史间歇失败，本次一并根治）；TestPlatform 取消模块初始化、首次触碰在专用线程初始化。全量 789 绿（Core 552+Declarative 87+Rendering 122+Pixel 28，删锚节点直测 12+元素路径 2、新增禁用态 1），Rendering 连跑 3 轮稳定，Demo 构建启动正常 |
| 2026-12-12 | M73 世代修复回滚：量测期自失效改为排列后定向失效 | 用户实测 Demo 向下滚动 UI 不动。根因即 M73 为 Popup 居中滚引入的 Node 量测世代修复：节点在自身量测执行期被后代失效冒泡标脏后保持失效，Avalonia 布局在单趟 ExecuteLayoutPass 内连环重测撞 MaxPasses=10 后 _queued 清零且元素仍失效（后续 InvalidateMeasure 因 IsMeasureValid 已假直接短路），布局队列永久停摆。回滚世代语义（MeasureInternal 尾行恢复无条件置有效、删 _measureGeneration）；Popup 虚拟居中改定向收敛：SnapLazyListToCenter 写偏移时置 _snapFired，PopupNode.ArrangeAt 覆写在排列完成后显式 InvalidateMeasure 一趟（居中对守卫保证不循环），下一趟量测必达且只多一趟。Demo 拖动复测恢复（标题位移 59→-278），全量 789 绿 |
| 2026-12-12 | M73 后续：Popup 居中去特殊化（量测尾写偏移删除） | 用户指出浮层本质只是容器里放列表、不应特殊处理。删除 PopupNode 的 SnapScrollToCenterItem/SnapLazyListToCenter/_snapFired/ArrangeAt 覆写/SnapArmed/PlacementItemCenterY：居中偏移改由 ComboBox 组件在打开沿经 UseEffect 登记 LazyList 项锚（与窗口内列表同一机制，首测多趟精炼收敛；派生量上移保证效果闭包可读当前中心项/封顶高）；摆放冻结值归呈现器持有（PopupState.FrozenCenterY，首次摆放按 PopupNode.FrozenCenterYFor 纯计算后钉住、关窗复位），ComputePlacement 签名不变。PopupNode 不再在量测/排列期写任何滚动状态。Demo 实测：拖动滚动恢复、ComboBox 展开选中项居中压选择头正确。全量 789 绿 |
| 2026-12-12 | M75 Popup 呈现器抽象 + 忠实假呈现器（决策） | 用户定：测试不必用真实 Popup、但时序行为须与真实一致。IPopupPresenter 接口扩张到完整契约（SyncPopup/ClosePopup/RequestDismissFromOutside/HasModalPopup），CompositionRoot 去掉对 AvaloniaPopupPresenter 的具体类型转换；摆放估算（EstimateContent 核心逻辑）与入场滑动方向抽为 PopupNode 内部共享纯函数，两呈现器共用防漂移；Reactor.Testing 新增 FakePopupPresenter 忠实复刻真实时序：显示前量测、开窗延后投递（Pump 驱动）、内容失效跟随同步合并、失活关闭模拟钩子、两阶段关闭（退场播完才真关且 OnClosed 恰一次）、入场滑动挂载偏移+时钟等帧归零、冻结中心按会话持有关窗复位、最上层轻Dismiss 外点关闭。测试：Core 层假呈现器时序用例（延后开窗/量测前置/退场门控/OnClosed 一次/外点最上层/跟随重算/滑动时序）+ Rendering 层 ComboBox 经假呈现器集成（开→Pump→居中摆放→外点关→退场后真关）。真实呈现器行为不变，Demo 冒烟回归 |
| 2026-12-12 | M75 完成：呈现器契约统一 + 假/真同场景对照 | IPopupPresenter 补 RequestDismissFromOutside/HasModalPopup 与实现，CompositionRoot 改走接口（删 as 具体转换）；EstimateContentFor/VerticalSlideDeltaFor 抽入 PopupNode 与真实呈现器共用。Reactor.Testing 新增 FakePopupPresenter（延后开窗 Pump 驱动/显示前量测/两阶段关/OnClosed 一次/冻结按会话/最上层外点/跟随合并/滑动一帧归零，时钟可注入）；Core 时序 7 例 + Declarative ComboBox 经假呈现器集成 1 例（56 居中摆放/外点/退场后真关）。真实对照：PixelTests headless 窗口内叠层同场景 1 例通过——实测 headless CreatePopup 为 null 时 Popup 在 overlay 层在场即直落 OverlayPopupHost 不走异常回退（OverlayFallback 标志不成立），无 Fluent 主题无 PopupOverlayLayer 需给测试窗挂 FluentTheme；真实呈现器加 internal IsOpenFor/PlacementRectFor 对照 seam。全量 798 通过（Core 559/Declarative 88/Rendering 122/Pixel 29）；Demo 已起冒烟（窗口模式细节后补） |
| 2026-12-12 | M75 窗口外对照 + 异步点对齐补齐 | 审计真实呈现器后补假实现缺口：宿主跟随触发（SimulateHostMoved/Resized/ScreensChanged→合并跟随）、宿主失活（SimulateHostDeactivation→最上层外点）、外部关闭（SimulateExternalClose 镜像 Popup.Closed：窗先关、声明翻转、Hide 不再触发 OnClosed）、原生开窗失败回退（NativeOpenFails→叠层按宿主界、每轮打开重置）、跨树焦点桥注入（ExternalFocusProvider）；异步点对齐：开窗/跟随延后投递（Pump 镜像 Dispatcher.Post）、滑动逐帧等待就绪（SlideReadyFrames 镜像≤120 帧轮询，未就绪保持挂载偏移），同步点（显示前量测/摆放写入/Hide/RequestDismiss）保持同步。Core 假呈现器测试扩至 13 例。窗口外实测（Demo 原生弹窗窗，computer-use 驱动）：开窗选中项居中贴锚、点项回写+关闭、Win32 移窗两次相对偏移 (26,440) 不变、外点真实指针关闭且吞键、标题栏按压（弹窗失活）关闭、Escape 关闭——与假实现语义逐项一致，此后 Popup 时序测试可零 Avalonia 控件在 Core/Declarative 层运行。全量 804 通过（Core 565/Declarative 88/Rendering 122/Pixel 29） |
| 2026-12-12 | M76 BringIntoView 通用对齐定位（决策） | 把 ComboBox 展开居中的手工像素计算泛化为通用能力：Core 新增 ScrollAlignment{Minimal,Start,Center,End}；LazyListState.BringItemIntoView(index,alignment)（含 Animate 版）把对齐请求记入 PendingScrollToItem 并在测量消费点按实测视口/项尺寸解析像素（CollectZoom 同趟精炼），替代 ComboBoxComponent 的 (4+18-maxPopupHeight/2) 魔法数；节点级 ScrollBehavior.BringIntoView(Rect,alignment) + BringIntoViewNode 双轴规格参数，Minimal 遇超视口矩形改对齐 Start（齐 Compose）；BringIntoViewRequester 增 alignment 重载（默认 Minimal 兼容）。声明层列表级通用 modifier：元素.BringItemIntoView(index,alignment)，modifier 节点于宿主首测登记请求（挂载边沿=popup 内容每次打开重建），项级自动 modifier 暂缓。横向 LazyRow 同公式（视口轴已方向无关）。Popup 方向键的 ScrollToItem 含包装内边距口径不动 |
| 2026-12-12 | M76 完成：通用对齐定位 + 组件包装所有权修复 | ScrollAlignment{Minimal,Start,Center,End} 落地：LazyListState.BringItemIntoView/AnimateBringItemIntoView（PendingScrollToItem 携带对齐、测量消费点按实测视口/项尺寸解析、四虚拟容器共用 ResolveAnchorOffset，LastViewportAxis 记账）；节点级 BringIntoView(Rect,alignment) + BringIntoViewRequester 对齐重载，Minimal 超视口项改对齐 Start；声明层列表级修饰器 .BringItemIntoView(index,alignment)（首测登记一次、配置变更再登记）；ComboBox 开打开居中由魔法像素 (4+18-maxPopupHeight/2) 改 BringItemIntoView(center,Center)。迁移中暴露并通用修复的既有隐患：组件包装节点被位置兜底跨组件复用时旧记录指针未清、同一 Focusable 实例同时进入两条修饰链（虚拟窗口箭头导航双焦点停滞）——修复为注册表集中 AdoptWrapper（反向登记+驱逐旧主）+ 协调器兜底拒绝跨组件复用包装节点 + ModifierChain 对预置实例元素（Focusable/Semantics）实例变更时强制换实例（PreferredInstance）。全量 811 通过（Core 571/Declarative 89/Rendering 122/Pixel 29），Demo 已起冒烟 |
| 2026-12-12 | M76 后续：MenuFlyoutItem 左右内边距对齐模板（perf2026 XAML 对照） | 两版模板厚度键一致（Presenter (0,2,0,2)、Margin (4,2,4,2)、窄档 Padding (11,4,11,5)），偏差在我们的组装：面板 Padding (4,4,4,4) 已含 Margin 分量而 Draw 又内缩一次，底色距边 8（模板 4）、文本距底色 7（模板 11）。按 ComboBoxItem 既有模式统一：项内边距合并 Margin+Padding=(15,6,15,7)（Draw 内缩 (4,2) 即 Margin），ContextMenu/级联子面板/Demo 下拉面板改回 Presenter (0,2,0,2)。新增文本内缩断言（左右各 15、面板高 100=2+32x3+2）。全量 812 通过；Demo 实测左内缩 15、右 15（字形误差内） |
| 2026-12-12 | M76 后续：浮层入场滑动空白卡死修复 | Demo 日志实证：开窗前同步写 delta=-50、开窗同步因摆放翻面改写 +50，但字段直写不触发绘制失效（开窗后同步不在排列趟内），绑定器滞留 -50，等待循环盯启动 delta 永不命中、放弃后仍滞留偏移，面板被顶出窗口呈空白。通用修复三点：写偏移必 InvalidateDraw；等待循环以实时字段为靶；等待失败恢复归零+失效+标记已发射（至少面板可见）。假呈现器对偶翻面用例 + 真实叠层翻面回归（headless  tick 布局下无效应前判别力，原生窗路径靠 Demo 日志实证）。全量 814 通过（Core 572/Declarative 90/Rendering 122/Pixel 30） |
| 2026-12-12 | M76 后续：入场滑动失效自激卡死修复 | 上一项的写后失效在锚点节点上形成永动循环：锚点节点每趟刷新必同步（干净子树免同步例外），同步无条件写偏移+失效→刷新→再同步…饿死消息泵（进程 Responding=False）。修复：偏移真变化才写+失效（等待启动与写入解耦，字段已对时只启动循环不失效）；开窗前/等待期重复同步不再自激。Demo 诊断验证：每开窗恰一次 write+LAUNCH（修复前同毫秒数十次重复 write）。全量 814 通过 |
| 2026-12-12 | M76 后续：级联菜单悬停关闭竞态修复 | 跨窗悬停事件无全局顺序：面板 Enter 常先于父项 Exit 到达，Exit 后排的宽限关闭覆盖 Enter 的代数取消，指针明明在子菜单上仍关整链（三级最易触发）。通用修复：关闭触发时按悬停计数裁决（进面板/后代面板经锚链向上累加，PopupNode 配对锚点为链路），且面板悬停范围扩到装饰层（动画期间视觉面板偏移命中布局外框时 Enter 不漏）。新增三级链跨窗乱序回归（无修复失败、修复后通过）。同批加入诊断日志（树身份/首更计数/开窗投递/子菜单时序，均 ScrollDiagnostics 守卫）。全量 815 通过 |
| 2026-12-12 | M76 后续：弹窗生命周期诊断日志补全 | hide/Closed/建窗日志带节点身份，nodetree 日志带根身份与未排列跳过计数，弹窗树每次更新记录处理/剪枝计数（均 ScrollDiagnostics 守卫）。背景：级联子菜单空白偶发定位期间多实例与旧 DLL 拷贝造成误判，已停并单实例重启验证——悬停链修复后动画中移入子菜单、三级停留均正常，日志零异常（11 次宽限关闭被指针实况抑制）。全量此前 815 通过 |
| 2026-12-12 | M77 任意嵌套虚拟化：内嵌（嵌入式）视口模式（决策，用户批准实施） | 用户定：不照 WinUI3 拆 ScrollPresenter/EffectiveViewport 组件，目标是任意层级嵌套下的虚拟化。设计：虚拟面板双模式自动判定——父级给有界主轴尺寸为独立模式（现状不变），主轴无界为内嵌模式（自身 MaxValue=0、报全量估算总尺寸、只物化祖先可见切片与内容坐标的交集，祖先滚动器/窗口据可达）。切片计算在排列阶段由根坐标链 + 祖先滚动视口/Clip 裁剪 + 宿主画布尺寸求交完成（布局内部上下文，不做公开事件面）；排列闭包比对目标物化范围、变化才失效量测（复用既有排列视口守卫模式）；祖先偏移经既有快照观察登记、窗口尺寸经根快照登记，变化只失效排列再判定。项定位在内嵌模式经既有 BringIntoViewNode 祖先链委托最近真实滚动器落位。适用 List/Grid/Staggered，Pager 保持有界不变。 |
| 2026-12-12 | M77 完成：任意嵌套虚拟化双模式（独立/内嵌） | 实现：Node 新增根画布快照（宿主 MeasureOverride 写入）+ VisibleRectInRoot（画布∩祖先滚动视口/Clip）；InheritedViewport 切片在排列阶段求交存下、量测消费，范围变化才失效重测，祖先偏移/窗口尺寸经快照观察只失效排列。LazyList/Grid/Staggered 主轴无界自动内嵌（MaxValue=0 报全量总尺寸、输入透传祖先、项定位经 BringIntoViewNode 委托最近真实滚动器，待决锚登记钩子唤醒排列）；有界独立模式不变，Pager 除外。Core 新增 6 测试（切片物化/跟随祖先滚动/居中委托/拖动透传/网格/瀑布流），全量 821 通过。Demo 新增内嵌场景（页面滚动流 1000 项）：定位第 500 项精确居中、回顶部正确。 |
| 2026-12-12 | M77 后续：弹窗双通道关闭（内部 Closing / 外部硬终止）修复级联菜单空白窗 | 实证根因：跨代上下文菜单的级联锚点状态泄漏在呈现器字典里（树停更后 Prune 永不触发 ClosePopup），内容根还留着旧面板，跟随同步把死锚点当活窗重开成叠盖黑窗。结构修复：配对状态加 HardClosed 硬终止位（外部关窗/锚点离树/树消亡/父级级联统一 TerminateSession 收口：置位+声明层硬拆除内容并同趟清扫组件效应+关窗摘状态）；声明层重开同步清零。父级归属在每次同步按宿主链顶登记，级联按归属扫状态表（不走关窗时遍历内容树——声明层可能已先摘空）。CompositionRoot 脱离视觉树时整树锚点全清。假呈现器同步镜像。新增 3 用例（效应销毁/级联终止防复活/旧用例契约更新）。 |
| 2026-12-12 | M77 后续：右键菜单 Win32 松手触发 + 宿主守卫右键放行 + 项悬停面积修复 | 触发改弹起开（锚点取弹起位置、拖动轨迹无关、同元素按下先关旧菜单松手开新）；宿主外点左键维持关+吞、右键改为关+放行派发（否则同元素重按的按下被吞、松手开新无从触发）；失活关菜单保留。InputTranslator 弹起按钮位回落按下跟踪集（部分平台弹起属性为空）。另修级联项悬停处理器排在 Padding 后导致左内边距区（x<15）可点击却不触发悬停开窗：处理器移至 Padding 前与 Clickable 同面积。新增 6 个 Declarative 用例 + 1 个无头端到端守卫用例（左吞/右放行/按下关旧/松手开新全流程），全量 832 通过。 |
| 2026-12-12 | M77 后续：轻Dismiss 菜单打开期间抑制底层悬停（IsLightDismissEnabled 单开关） | WinUI 语义：IsLightDismissEnabled 开启的浮层打开时阻断其他所有元素交互、关闭时其他元素正常处理——右键菜单/下拉菜单均开启该开关，普通交互浮层多半关闭故不受抑。实现：IPopupPresenter 新增 HasHoverSuppressingPopup（任一轻Dismiss 浮层打开），PointerInputEventProcessor 新增 HoverAllowed 准入过滤（拒入不合成 Enter、翻转补发 Exit），CompositionRoot 接线：弹窗树自身与叠层内容（链含 PopupNode）放行、宿主树其余抑制；无轻Dismiss 打开时全放行。Core 处理器过滤翻转用例 + 无头端到端守卫用例扩充（菜单开着时底层元素不悬停、关后恢复）双层锁定，全量 833 通过。 |
| 2026-12-12 | M77 后续：级联子菜单不自带轻Dismiss（借链根开关级联关闭） | 子菜单锚点 IsLightDismissEnabled 改假：外点/失活只命中链根浮层，父级关闭时由硬终止级联一并终止整链（一次外点全关）；父级菜单在子树期间保持正常悬停与点击（原生窗形态下父窗独立派发，叠层形态按打出源判定）；Escape 例外：链上任一祖先开启轻Dismiss 时焦点在本级先关本级（HasLightDismissOwner）。悬停抑制随之改按单一 IsLightDismissEnabled 开关判定（HasHoverSuppressingPopup），撤专用标志。新增嵌套 Escape 与整链一次外点全关用例，全量 835 通过。 |
| 2026-12-12 | M77 后续：Escape 逐级关闭（焦点在父级时先关最深子级） | 悬停开窗不移焦，Escape 落在父级 PopupNode 时旧实现直接关整链。改 Core PopupNode.Escape 分支：先沿内容树找最深已开后代（FindDeepestOpenDescendant，按 OwnerAnchor/内容根逐级下钻取最大深度）并只关该级，逐级回退。新增三级链手动配对用例锁 3→2→1 顺序，全量 836 通过。 |
| 2026-12-12 | M77 后续：焦点系统整顿（统一所有者/按下归属/Escape 分发优先/Tab 交还/恢复） | 按 WinUI/Compose 模型收口：①一窗一 FocusOwner，弹窗内容根共享宿主所有者，遍历在锚点处展开弹窗子树（BuildPath 按已知树根集判定，聚合事件逐根派发）；②按下焦点归属：命中路径最深向上找首个可聚焦者（滚动容器祖先亦承接），无则清焦点（空白失焦），TextField 等既有自理路径幂等；③Escape 改焦点分发优先、未消费才由呈现器 RequestDismissDeepest 关最深合格级（宿主根不再抢关）；④Tab 边界返回 false 交还 Avalonia 原生遍历（Core 不抢先），焦点离开存档、返回由 Restorer 恢复；⑤浮层关闭恢复此前焦点推广到非陷阱浮层。新增按下聚焦/空白失焦/滚动承接、Restorer 往返、最深关闭选择、关闭恢复焦点用例；Demo 实测 Escape 逐级收起。全量 841 通过。 |
| 2026-12-12 | M77 后续：全窗共享呈现器 + 级联摆放按锚点树坐标系 | Escape 仍全关的真根因：每个弹窗窗的 CompositionRoot 惰性自建呈现器，状态表按窗分裂——主窗兜底只看得见链根。改为全窗共享宿主呈现器实例（建窗时挂 PopupPresenterOverride 并标记 IsPopupContentRoot），宿主根专属的外点转发/滚轮转发/模态守卫以该标记限定只在宿主根生效。连带须修摆放坐标系：ResolvePlacementSpace 按锚点所在树选目标根（主树→宿主根，弹窗树→其配对内容宿主），钳制界同步换算，级联不再按主窗原点漂移。Demo 实测子菜单贴父项右侧同带出现（Invoke 开级），全量 841 通过。 |
| 2026-12-12 | M77 后续：焦点环绘制根因修复 + 滚动容器非 Tab 停靠 | 真根因不在本轮焦点整顿：FocusableElement.Apply 无条件以描述符空来源覆盖预置实例的 InteractionSource，创建时即抹掉接线——所有 existingNode 形态控件（按钮/滑杆/选项卡等）的聚焦快照永远读不到 true，环从未被点亮（焦点移动本身一直正常）。修为非空才覆盖。另加 IsTabStop 语义（WinUI）：遍历跳过、点击/编程式仍可聚焦；页面滚动容器设为非停靠，首 Tab 直达第一个真实控件。回归用例锁来源保留 + 滚动跳过；Demo 实测首 Tab 「点我+1」亮环。 |
| 2026-12-12 | M77 后续：焦点环三处补齐（来源保留/回退判定/Toggle 环）与滚动容器非 Tab 停靠 | 审计结论：按钮/滑杆/选项卡等经 Apply 修复后均可亮环；Toggle（开关/复选/单选）此前完全无环绘制，补 FocusRingElement(Source=_source)；FocusRingModifierNode 判定改任一为真即亮（探针/来源/同链 Focusable 三路 OR），显式来源错配不再短路吞掉真值。滚动容器、虚拟列表/网格/分页等纯容器类 Focusable 设为非 Tab 停靠（IsTabStop 新语义：遍历跳过、点击仍聚焦），首 Tab 直达首个真实控件。回归：来源保留、滚动跳过、Toggle 聚焦描边、环回退判定。全量 844 通过。 |
| 2026-12-12 | M77 后续：焦点自动移入视口（BringIntoViewOnFocusChange）+ 虚拟列表停靠收尾 | SetFocus 成功后沿祖先滚动链最小滚动带焦点目标入视口（未摆放目标跳过本趟）；已聚焦重复请求早退不滚动。LazyList/Grid/Staggered/Pager 的容器 Focusable 同滚动容器设为非 Tab 停靠（点击仍聚焦、键盘滚动不变）。新增视口外聚焦自动滚动用例；Demo 实测 Tab 遍历时页面跟随焦点自动滚动、密码框获焦时已入视口。全量 845 通过。 |
| 2026-12-12 | M77 后续：关闭 Avalonia 默认焦点装饰框（整窗选中框） | CompositionRoot 构造时显式 FocusAdorner=null：Avalonia 在 Tab/方向键导航获得焦点时按默认模板在控件周围画选中框，宿主填满窗口即绕全窗一圈，与 Core 内部焦点环叠加误导。显式置空（IsSet）后模板为空不再建装饰层；Core 环不受影响。无头守卫用例加显式置空断言；Demo 实测 Tab 后按钮亮环、无整窗框。 |
| 2026-12-12 | M77 后续：弹窗关闭恢复此前焦点（真关收口触发） | 焦点环的最后一块：PopupNode 关闭恢复原只挂量测沿（UpdateFocusTrapEdges 的 else 分支）——原生弹窗窗关后其树永远不再量测，恢复轮不到。改为量测沿与呈现器收口双路幂等：新增 PopupNode.RestoreCapturedFocus，真实/假呈现器在 Hide 与硬终止收口时触发；打开沿捕获推广到非陷阱浮层（此前仅陷阱）。新增陷阱对话框声明层用例（开窗夺焦、声明关闭后回前一焦点）锁真关路径；Demo 实测点「关闭」后「打开对话框」按钮亮环恢复。全量 846 通过。 |
| 2026-12-12 | M77 后续：弹窗内容宿主接管 Avalonia 焦点（开窗落焦/关窗归还） | 独立弹窗窗激活后无人聚焦时键盘事件进不了任何 CompositionRoot，对话框内 Tab/Enter 全哑（逻辑焦点已由陷阱夺焦但无事件源）。呈现器开窗收口对需要键盘的浮层（陷阱或轻Dismiss；纯悬停 Tooltip 除外）把 Avalonia 焦点放到弹窗内容宿主（刚开窗未挂树时下一调度趟补一次）；真关窗（Hide/硬终止）后把 Avalonia 焦点还给锚点所在树的根宿主并与逻辑恢复同步（级联回父弹窗内容宿主，级联后代不还、由最外层统一还，重复 Hide 不抢）。无头守卫新增开/关焦点归属用例；Demo 实测对话框内 Tab 陷阱循环、Enter 触发默认关闭按钮、关后焦点环回「打开对话框」。全量 847 通过。 |
| 2026-12-12 | M77 后续：宿主挂树无显式焦点时自聚焦（直嵌/混排统一入口） | CompositionRoot 挂到视觉树时若本顶层窗口内无人被明确聚焦则自拿 Avalonia 焦点（别的窗口的焦点不算、弹窗内容根除外由呈现器落焦），未就绪时补投递一趟并复查、已有明确焦点则放弃；只挂树尝试一次不做常驻抢夺，Tab 出宿主后不拉回。直嵌窗口首个 Tab 直达首个 Core 控件、混排子组件无需先点宿主。新增无头三用例（直嵌自聚焦/混排自聚焦/明确焦点后插宿主不抢）；Demo 实测未点击第一下 Tab 即落「点我 +1」亮环、第二下到「重置」。全量 850 通过。 |
| 2026-12-12 | M77 后续：焦点框只认键盘焦点（来源门控） | 新增 FocusOrigin（Keyboard/Pointer/Programmatic）：MoveFocus 与键盘派发范围内的落焦标 Keyboard（菜单上下键、陷阱循环等派发内移动同标），指针按下标 Pointer，其余编程式（RequestFocus、开窗夺焦、存档恢复默认）为 Programmatic；渲染层按 Avalonia NavigationMethod 把 Tab/方向键归还恢复映射为键盘。Focusable/InteractionSource 新增 IsKeyboardFocused 平行位（VisualState 同步带出），所有画环点（通用 FocusRing 节点、按钮/选项卡/滑杆/区间滑杆/日期时间段、选择头底线）改读键盘位，逻辑 IsFocused 与文本框光标等聚焦态视觉不变；同目标换来源翻转时同步翻位并失效祖先绘制。既有画环用例改键盘落焦，新增来源标记与同目标翻转用例；Demo 实测点击按钮无环、Tab 到下一按钮亮环。全量 852 通过。 |
| 2026-12-12 | 声明层重构选型定案：函数组件 + 生成元素类型（待实施，附未决项） | 废弃公开 Component/ComponentElement 层与 ControlRegistry 换肤槽（换肤改为直接换函数/元素，第一方与第三方同级）。作者面为函数组件：[Composable] 静态函数（生成 Render 内压入 ThreadStatic 上下文并以可重入 Lock 保护，调完 Builder 还原；Builder 内 Hooks 读环境栈顶），生成器由函数签名生成 Element 类型（参数变属性、ctx 除外，Render(ctx) 转发调函数体），调用点 new 生成类型并保留对象初始化器；状态只进 hooks 槽，用户不再持有组件实例。Element 保持 record，新增虚方法 MatchesInTree（默认走 Equals、不参与哈希）专供树对比，含委托参数的生成类型重写它（委托排除或按站点键比）。帧身份走运行时（父身份路径 + Key/下标段 + 元素类型判据，React 默认语义：父同步无条件重调 Render 并取最新版、不做相等跳过，懒创建于首次 hook）；脏帧浅先深后渲染，双清理路径（身份代际清扫 + 包装脱离清扫，离场保留豁免、弹窗硬拆除同趟）。Render 三态：内部哨兵=结构同步（基类默认；子元素继续由协调器按类型分发取得，生成类型一律经 Render 展开不走哨兵，无需基类 Children 虚属性；PropagateMinConstraints 落点为 Element 基类属性）、null=展开为空、子树=展开。删除公开 ElementKind（期望类型按元素 CLR 类型 switch，能力元素保持封闭工厂、未知非可展开类型抛错，生成类型统一包装容器）。hooks 纪律（无条件顶层、仅 [Composable]/[ReactorHook]/生成 Render 内、[Composable] 函数禁直调只经生成转发）由分析器（语法启发 + 可选控制流判定）+ 运行时槽标签双路把守；元素实例禁可变状态成员（分析器拦截非 init 可变成员，只读状态对象引用豁免）。委托通道分工：叶子回调走 Modifier（框架挂外层节点、复用必 Update 刷新字段），进逻辑的回调走参数且强制 ComposableDelegate<T> 包装。lambda 身份已消解：不记录任何委托身份（ComposableDelegate/MethodHandle/拦截器烘焙/Caller 信息键三案均不需要）；Traits.HasDelegates 只是分流开关——无委托时相等可跳过、有委托时无条件 Update 进修饰节点（Render 全量跑、vtree 始终取最新版）；Modifiers.Set 相等短路相应改为复用必 Update、仅结构变化才 Reset。迁移走双路径过渡：简单控件先行、复杂控件（ComboBox/菜单项）后行、最后删旧层与注册表，测试与 Demo 机械改写（ComponentEngine 构造点约 105 处）；TextField 样式/渲染分离推迟下一步，Core/呈现器/FakePopupPresenter 零改动。生成类型嵌套于 Builder 所在类型内并强制该类型 partial（嵌套链逐层 partial，非 partial 生成器报诊断；命名空间规则就此关闭）；命名约定：函数名 <Component>_Render、生成类型裸名 <Component> 无后缀，类型头标 [RenderImplementation(nameof(...))] 供 F12 跳转；同步快检走标志位：Element 与 Modifier 描述符各有 [Flags] 枚举（HasDelegates 首位、Traits 虚属性 + HasDelegates 便利访问器），生成类型静态算标志、结构元素实例级扫链计算，Set/跳过判定据标志决定必 Update 或可跳过。引擎不做类型注册表（无 ModuleInitializer）：Render 虚调用加哨兵分流自足，没有需要登记的对象；[Composable] 函数名强制 <Component>_Render 后缀，否则生成器报 error。 |
| 2026-12-13 | 函数组件迁移收尾·删旧层（§6.4 删除旧层 + ElementKind） | 删除 Component/Component<TProps>/ComponentElement/ComponentRegistry/ControlRegistry/ControlSlot 与 12 个旧控件组件类及各自 Props 记录，NodeFactory/协调器/引擎的旧组件路径一并移除（展开型元素统一经生成类型 Render + 通用包装容器，无按控件分型）；引擎根与 ReactorHost 改收 Element（去掉 controls 参数）；Demo/AppDemo 根与全部测试宿主机械迁移（类转 record、裸 hook/助手改 ctx 前缀、手写可组合元素自报 Composable Traits），并修两处机械转换误伤（生成器测试断言、OutlinedButton 签名）。删层连带真 bug：ResolveExpansion 在 Render 后清脏会吞掉组合期状态写（State_Written_During_Compose/失控循环检测双双失效），改渲染前清脏。全量 859 绿，Demo 启动 + 点击计数冒烟通过。备份分支 backup/current-usable-2026-12-13 仍在。 |
| 2026-12-13 | §6 余项收尾：Modifiers.Set 定案 + 槽位种类标签 + PropagateMinConstraints 核对 | ①Modifiers.Set：同位置同类型复用必 Update、不再 Reset（结构变化才建新节点；带委托即使相等也必 Update）；Reset 全量审计 4 个重写点，仅 VisualProperties 偏写依赖清场，已收进其 Update 内部，旧契约测试改口径。②钩子槽位种类标签落地：HookSlot.Kind（UseState<类型> 等），次序/泛型错位抛明确异常，新增 2 回归用例。③PropagateMinConstraints 与备份分支逐控件对照：ComboBox/ContextMenu 落点一致，ComboBoxItem/DropdownMenuItem 改在 builder 组装根置 true（直构生成类型同样生效）。§6 仅剩 Demo 手动矩阵（待用户复验，自动冒烟已过）与 NativeAOT 发布冒烟（本机无 VS Build Tools；Delegate.Method 调用点已确认为零）两项。2026-12-14 补：库已标 IsAotCompatible（调试转储反射 4 处 IL2075 已显式抑制）、Demo/AppDemo/Gallery 已标 PublishAot，Gallery 发布托管编译+Trim 分析已过、原生链接待有 VS 环境机器补验。 |
| 2026-12-13 | Element 能力接口化：基类收窄为数据字段 + Render，能力一律走接口 | Element 删除 ElementTraits 枚举与 Traits/HasDelegates/PropagateMinConstraints/MatchesInTree 虚成员，基类只剩 Key/Modifier 数据字段与 Render 契约；能力改公开接口——IComposableElement（可展开标记，协调器据此调 Render 建帧）、IHasDelegatesElement（携带委托标记，均空成员以 is 判定替代旧标志位）、ITreeMatchableElement（自定义树判等，生成器显式实现不上公开面）、IPropagateMinConstraints（最小约束透传，ContainerElement 数据属性满足、协调器从展开根读后落包装 BoxLayout 开关；生成类型不实现、靠 builder 根容器声明）。生成器改为在声明行发射接口列表并显式实现判等；手工可组合 record 共 78 处 Traits 重写改为基类表写接口。Key 经讨论不拆接口（实例级数据、构造点写/函数无法声明，能力只放启发式判定项）。全量 859 绿。 |
| 2026-12-13 | 结构元素改名去 Element 后缀（Popup→PopupContainer、Text/Image 值改 Value） | 14 个公开结构元素去 Element 后缀：Container/Text/TextField/Image/NumericUpDown/DatePicker/CalendarGrid/TimePicker/TimePickerPanel/Scroll/LazyList/LazyGrid/LazyStaggeredGrid/Pager，PopupElement→PopupContainer；PassthroughElement 按定保留原名，修饰器描述符（ModifierNodeElement 子类）不在范围。两个属性因与类型同名不可声明（CS0542）改名 Value：Text.Text→Text.Value（Compose 对应参数名 text，类型改名后属性让步）、Image.Image→Image.Value。唯一例外 VectorImageElement 保留原名：去后缀得 VectorImage 会与 Core 的 VectorImage 数据类型同名异类。全量 859 绿，Demo 冒烟通过。 |
| 2026-12-13 | TextField 样式/渲染分离（决策，用户批准）：纯输入 TextInput + 样式壳 TextField | 现 TextField 元素/节点把 WinUI TextBox 边框底色、聚焦下边与纯输入（排版/光标/选区/IME/剪贴板）混在节点内，ShowChrome 开关是临时妥协（ComboBox 可编辑头、NumericUpDown 内嵌时关框）。拆分：①纯输入能力元素 TextField→TextInput（节点 TextInputNode）：只留排版、光标选区、编辑键、IME、剪贴板、禁用灰显；删 Placeholder（壳层叠加）、删 ShowChrome 与边框绘制、删内部固定内边距/最小高（归壳层 Padding/MinSize），节点仅保留构造参数 textInsets 供 NumericUpDown 等直构宿主复用同一几何；InteractionSource 可由元素注入供壳层读焦点态画边框。②带边框样式的 TextField 改函数组件（Controls.TextField 生成类型 + RenderContext.TextField 助手）：槽位持 InteractionState，组装容器 CustomDraw 边框底色/聚焦下边（移植现节点 chrome 绘制）+ MinSize(32) + Padding(10,5,6,6)，子层 TextInput 与空值占位符文本叠加。③ComboBox 可编辑头直接用 TextInput（字段盒加 Padding 补齐原内边距），EditableShell 不再关框。实施中修正：壳层容器须 Box Stretch 排列使纯输入节点 bounds 填满内容区（否则点字段空白区不聚焦，旧节点整框 bounds 的行为丢失）；ComboBox 字段盒 Padding 走 PaddingElement 修饰器而非容器 Padding 属性，后者会遮蔽 RowLayout 的 Stretch 子项判定。新增壳层回归 2 例（占位符尺寸+最小高、边框与聚焦下边绘制）。全量 861 绿，Demo 多行框点击聚焦/打字/聚焦下边框冒烟通过。 |
| 2026-12-13 | 无专属节点的第一方组件转函数组件：DatePicker/TimePicker（决策） | 审计：第一方元素中无专属节点（工厂为通用容器、靠协调器合成）的是 DatePicker/TimePicker（Reconciler.SelectionHeader + DropdownChildren 合成头与面板，交互源/滚动状态按身份缓存在协调器），PopupContainer（糖元素，锚回落父级语义靠自身节点挂锚、函数展开会多一层包装改变锚宿主，不迁）。有专属节点且逻辑重（保留）：NumericUpDown（内嵌 TextInput 的格式化/钳制/提交与步进指针跟踪）、CalendarGrid、TimePickerPanel（自定义网格/列面）、Scroll/Lazy 家族/Pager（引擎级节点）、TextInput/Text/Image 等原语。DatePicker/TimePicker 改 [Composable] 函数组件：选择头与面板组装从协调器搬入构建器（交互对与滚动状态改槽位持有，替代协调器身份缓存），PopupFocusBridge 开焦逻辑平移；删两元素记录、工厂分支与协调器合成路径（含两份身份缓存及 EvictIdentity）。已完成：选择头/面板组装平移进 Controls.Pickers.cs（槽位持有交互对与滚动状态），协调器合成路径全删；全量 861 绿（两个级联悬停时序用例并行首跑抖动、单跑与复跑均过），Demo 日期（展开月历、点选 20 号回写并关闭）与时间（展开步进面板、Escape 关闭）冒烟通过。 |
| 2026-12-13 | 对照 Compose/WinUI3/microsoft-ui-reactor 补齐简单控件 + 建 Gallery（决策） | 缺口盘点（对照 ReactorGallery 107 页与 WinUI/Compose 清单）：已有 Button/Toggle 三件/ComboBox/Slider/Range/Scrollbar/Progress/TextField/TextInput/NumericUpDown/Date/Time/CalendarGrid/TimePanel/Flyout/ContextMenu/Tooltip/Tab/Lazy 家族/Pager/Scroll。第一批只做纯组装、无新节点类：HyperlinkButton、Hyperlink、ToggleButton、RepeatButton、DropDownButton、SplitButton、RadioButtons、PasswordBox、Divider、Card、IconButton、Badge、InfoBar、BreadcrumbBar、SelectorBar、SegmentedButton、PersonPicture、RatingControl、Rectangle/Ellipse/Line/Polyline/Polygon/Path、PipsPager、Expander、NavigationBar、FlipView（均 [Composable] 构建器 + RenderContext 助手）。之后建 demo/Reactor.Gallery（参照 ReactorGallery 分类页：左导航 + 右详情：标题/说明/可交互样例/代码片段）。ContentDialog、ListView/ListItem、TreeView、MenuBar、CommandBar、AutoSuggestBox、TeachingTip、TabView、Snackbar、Carousel、CalendarView 壳等列为第二批；NavigationView/RenderView/WebView2/Media/Map/ColorPicker/DataGrid/property grid 等复杂或依赖平台的排除。第一批已完成：上述 28 个简单控件全部落地（新增 16 例回归），Gallery 工程（demo/Reactor.Gallery，八页：基础输入/集合/日期时间/对话框与浮层/布局与媒体/菜单/导航/状态与信息，左导航+页内样例+代码片段）启动与页面切换实机验证通过；全量 877 绿。 |
| 2026-12-13 | 过时代码与测试清理 | 删除无消费者的 ElementTreeMatching 辅助类；删除 TextInputNode/SliderState/RangeSliderState/NumericUpDownNode 的未用 clock 构造参数（图层动画改绑定器服务端补间后的兼容残留）及全部调用点；修正 Node.IsHitTestVisible 陈旧注释（实际参与命中判定）；Rendering 两测试文件里重复的私有 FixedTextShaper 合并为共享 TestTextShaper.cs；Core 测试类 TextFieldTests 改名 TextInputTests 对齐被测对象，SemanticsBridge 两个 TextField 方法名改 TextInput。审计确认：类型级与私有成员级零引用死代码为零，其余兼容成员（Node.Position/带上下文 Measure 等）仍有真实消费者，保留。全量 861 绿，Demo 启动冒烟通过。 |
| 2026-12-13 | 第二批控件落地 + Gallery 对应页样例 | 纯组装函数组件（无新节点）：ContentDialog（Center/焦点陷阱/默认按钮/Escape 槽/Scroll 内容）、TeachingTip、ListItem/ListView/ListBox（LazyList 背板 + 选择同步 + 方向键）、TreeView（展开行扁平化 + 路径交互槽）、MenuBar/CommandBar（共用选择浮层挂载）、AutoSuggestBox（TextField 头 + 过滤建议面板）、TabView、Snackbar（槽位 Animatable 自动关）、CalendarView（CalendarGrid 薄封装）、NavigationView（窗格开合 320/48 + 顶栏 + 索引交互槽）。Carousel 未做：Core Pager 已有 PageSize.Fixed 能力，后续按需组装。Gallery 对应页（对话框/集合/菜单/导航/状态/日期时间）补样例；新增 Batch2ControlsTests 11 例 + 真实宿主开窗回归。全量 896 绿。 |
| 2026-12-13 | TextStyle 继承机制：LocalTextStyle 环境默认 + 字段级合并（决策，用户批准实施） | 对照 Compose：其 TextStyle 是参数（默认 LocalTextStyle.current）+ 单字段覆盖参数 + merge() 字段级合并，父级 FontFamily 整链继承、未指定时框架按进程语言选 UI 字体；我们目前完全没有继承（构建器到处 TextStyle.Default with 全量具体值）。实施：①Core TextStyle 未指定哨兵（FontFamily 可空、FontSize/LineHeight/LetterSpacing 0、Weight/FontStyle/Alignment/Wrapping 新增 Unspecified、Color A=0、Brush 空）+ MergeOver 字段级合并（TextStyle.Default 保留兼容全量值）；②量测端最终回落（字号 14、字重/样式 Normal、对齐 Left、换行 NoWrap、颜色主题主文字色）由 TextMeasurer 统一解析，AvaloniaTextShaper 族名为空时委托 FontFamily.Default（$Default 哨兵 → 平台 SKTypeface.Default，即 Avalonia 按系统语言选默认字体的原逻辑，不照搬 WinUI ContentThemeFontFamily 表）；③声明层 LocalTextStyle.Current 环境栈（镜像 FrameAmbient 线程静态 + 保存恢复）+ TextStyleScope 结构元素（协调器在子层同步窗内压栈合并，含浮层内容同步）+ TextStyleProvider 生成构建器；工厂对 Text/TextInput 元素在同步窗内按环境合并（普通 new Text 亦自动继承）；④框架构建器 TextStyle.Default with 机械迁移为 LocalTextStyle.Current with（未指定字段透传继承），Demo/测试的 Default 全量写法保留。modifier 形态的 TextStyle 不做（环境提供者已覆盖子树作用域，避免双机制并存）。 |
| 2026-12-13 | 基础层通用修复：帧包装认领复用路径 + 浮层同步确定性阶段 | 用户定调：功能要七绕八绕先查基础控件。Gallery 实机查 ContentDialog 不开，根因不在对话框：①帧包装节点只在新建时认领（CreateWrapper 内 AdoptWrapper），同身份槽换类型（页面切换）复用旧包装、新帧 WrapperNode 永远为空，脏帧重组整帧跳过——切到的整页状态冻结（所有切换后页面的有状态控件通病）。通用修复：SyncChildren 每次展开同步都按展开帧认领包装节点（新建/复用/根三路汇聚于此，认领幂等）。②SyncPopup 原挂渲染遍历中途（祖先干净剪枝吞同步、未排列门挡同步、根节点锚点被排除），改为趟后确定性阶段：遍历全程（含剪枝子树）收集锚点，趟后对宿主已排列者逐个 SyncPopup，视觉剪枝不再豁免锚点节点。③呈现器显示前量测原只判零尺寸，已排列尺寸跨失效保留致重开会话吃残留尺寸；改量测失效即重测（真实/假呈现器同口径）。回归：干净树每趟同步、根锚点同步、重开换尺寸重测摆放、生成型页面切换后对话框开窗（PixelTests 经真实呈现器 + 窗口，含状态探针分离断言）。Gallery 实机：对话框开/Escape 关/重开 Enter 主按钮回写「已确认」全链路通过。全量 896 绿。 |
| 2026-12-13 | 第三批非平台控件 + NavigationView 按 WinUI 2026 重做并接入 Gallery 外层导航（决策，用户批准实施） | 盘点对照 Compose/WinUI3/microsoft-ui-reactor 三方清单（ReactorGallery 107 页）：已有 58 个组合构建器。非平台且缺的补第三批（全纯组装、无新节点类，ColorPicker 除外）：NumberBox（NumericUpDown 壳 + Compact，收 M55 尾）、CalendarDatePicker、GridView（LazyGrid 选择面）、Pivot（TabView 简头）、SplitView（窗格原语，NavigationView 内部同源）、Chip 家族（Assist/Filter/Input/Suggestion，Compose 对照面）、Carousel（Pager Fixed + 指示点）、UniformGrid（GridLayout 等分列构建器）、TitleBar（标题/副标题/头内容/标题栏按钮回调）、ColorPicker（光谱+色相+预览+通道字段，纯逻辑绘制+指针）。平台/重型继续排除：WebView2/Map/MediaPlayer/FilePickers/DataGrid/PropertyGrid/RichEditBox/AnimatedVisualPlayer/SemanticZoom/SwipeControl/AnnotatedScrollBar/RefreshContainer（后两者待滚动观察面成熟再议）。随后研究 WinUI 2026 源码（microsoft-ui-xaml 的 NavigationView 模板/themeresources/PaneDisplayMode 逻辑）与 microsoft-ui-reactor 的 NavigationView API 及 ReactorGallery 外壳结构，把现有简化 NavigationView 重做为对齐 WinUI 语义（PaneDisplayMode Auto/Left/LeftCompact/LeftMinimal 含宽度阈值、返回钮、窗格头/页眉/窗格脚、选中指示条、键盘导航），并把 Gallery 外层导航（当前手写按钮列）换成 NavigationView。 |

| 2026-12-13 | 切页控件消失根因收口 + 布局收敛通用修复 + 分层诊断系统 + Gallery 滚动条 | 实机 Gallery 多页往返后控件成片消失，逻辑层折磨测试（真实 GalleryComponent、真实 AvaloniaTextShaper 量测、合并鼠标时序、生产同构帧循环、整树审计、单趟循环≤10 断言）逐层拆出五处基础缺陷并通用修复：①包装节点跨元素复用时量测缓存与 MeasurePolicy 残留（工厂认领恢复 Stretch 策略并失效量测，TextStyleScope 同步）；②结构接管帧包装时旧脏帧仍往已被顶替节点渲染（RetireWrapperOwner + 引擎所有权守卫）；③量测尾置有效吞执行期后置失效、后代永不重测（_subtreeMeasureDirty 子树量测脏旗标：执行开始清、期内失效重置、缓存命中须无它）与集合项语义钉在量测末尾把刚测好的项打回失效（钉子改只失效绘制）；④有界虚拟面板「量测按估算钳视口、排列按父槽拉伸」每趟互斥、守卫逐轮自失效死循环（四面板记忆排列槽视口，量测视口以槽为准）+ 内嵌量测分支 CancelWheelAnimation 连带清掉待决项锚（加 clearPending 开关保留委托）；⑤窗口同步每次执行对全新元素实例全量 Update 失效量测（物化器按索引缓存元素实例 + 协调器仅窗口同步路径同实例跳过）与宿主量测期转发失效饿死本趟排列（CompositionRoot 量测期失效合并迟发）叠加 Avalonia LayoutQueue 超 10 入队丢弃，构成实机停摆链。RowLayout 改剩余宽度量测（Compose 口径，贪婪子项不再挤出兄弟）。诊断：新分层日志系统 Diag（layout/invalidate/virtualization/popup/input/recompose/visual/frame/scroll 九区，运行时 env 开关 REACTOR_DIAG/REACTOR_DIAG_LEVEL 保留发布版、手写命名模板解析缓存延迟格式化关闭零拼接、节流与失效计数内聚；ScrollDiagnostics 降兼容门面，96 处调用点全迁模板）。Gallery 页面滚动与两列表补 Scrollbar（Demo 同款放法）。新增 GalleryShellSwitchTests/PageSwitchReproTests/GalleryTortureTests（6 场景）/DiagTests（6 例）；实机 Collections 列表与页面条渲染、Basics 切回完整；全量绿（Core 603+Declarative 179+Rendering 124+Pixel 41）。 |
| 2026-12-14 | §7.7 布局/对齐收尾 + 过渡动画架构 + Gallery 回归四修（浮层固有宽/菜单模板指标/建议框同宽封顶/阴影 Auto 裁决） | §7.7 五阶段落地（Container 抽象基类、Box/Row/Column/Grid/Canvas/FlexBox 独立元素、Padding 走修饰器、自/内容对齐分离、Arrange 期剩余按 Fill 权重补给、Spacer 零视觉）。过渡动画：内部 IAnimatedVisual/IVisualAnimation 缝 + AvaloniaAnimatedVisual 真实适配 + TransitionVisualSync 多节点状态机（逐节点按活跃侧规格、Reconciler 按最大退场时长保留）；CompositionRef 回调保持裸真实 CompositionVisual（用户定 B 案）；假视觉树只记请求不回读状态，ContentDialogMotion 按 XAML 2026 锁定（入场 Scale 1.05→1 250ms、退场 →1.05 167ms、ControlFastOutSlowIn(0,0,0,1)、根淡入淡出 83ms Linear、枢轴=视觉中心）。Gallery 回归四修（纯布局测试先红后绿 + MCP 节点树真机取证）：①Gallery 页面 Scroll 补 FillMax 填满导航内容区（短页不再只剩内容高）；②MenuFlyout 模板指标对齐 perf2026（presenter MinWidth 96/MinHeight 32、Padding 0,2,0,2、项 Margin+Padding 合并 (15,10,15,11)、项 MinHeight 36）；③PopupNode 宽度固有优先量测（原有界量测下行内 Spacer 吃满可用宽，右键菜单窗宽=屏幕宽贴原点；固有宽超界才按界重测，模态陷阱仍吃界）；④AutoSuggestBox 建议容器宽恒等于控件宽（WinUI 原生 put_Width(ActualWidth)，新增 AnchorWidthExact 精确模式：摆放宽钳锚宽、长项裁边不折行，装饰层 Stretch 收口）及列表高封顶 AutoSuggestListMaxHeight 374+4；⑤阴影 Auto 裁决收窄（仅节点本身为文本/图片叶子走掩膜，容器挂阴影回落矩形——原子树含文本即掩膜使菜单面板底角露方，见 §7.1b 阴影基线）。真机取证（调试 MCP 节点树）：菜单窗 170×156 贴点击点、面板 132.7 宽/行高 38.3=17.3+21、阴影 rect:true/mask:false、底角圆润；建议面板 320×378 与锚点 320 同宽，展开时输入框底角与面板顶角同去圆角拼成视觉整块（TextField 新增 SquareBottomCorners 随展开态切换、面板四件半径 (0,0,8,8)，关闭恢复圆角；聚焦底边照 WinUI BorderElement 口径（同一圆角、聚焦厚度 1,1,1,2、底 2px 走 accent 渐变）：裁底部 2px 条描内缩圆角路径随弧收尾，旗标翻转失效绘制，像素测试锁定弧带采样、真机放大裁图确认关闭态底角弧线恢复；同口径推广到 NumericUpDown、可编辑 ComboBox 字段壳、选择头三处同款方角 accent 矩形；真机节点树确认面板裁剪半径 [0,0,8,8]）；页面滚动区高 632=680−48；对话框居中打开、确定回写、视觉树关闭后摘除（roots=1）。全量 1011 绿（Core 629+Declarative 208+Rendering 124+Pixel 50）。遗留：对话框退场动画 167ms 小于工具往返延迟未能截图，以假树请求断言锁定（既定策略）；框架无文本省略支持，长建议项在精确宽下裁边而非省略号。 |
| 2026-12-14 | RenderContext Element 帮助方法全删（ctx.* → new Controls.*） | 删除 RenderContext 上 ~70 个返回 Element 的转发帮助方法（Switch/Checkbox/RadioButton→Toggle 变体、Linear/CircularProgress→Progress、其余同名生成类型直构；DropdownMenuItem 按生成参数命名重排 + Children 包数组、Enabled 补齐），全仓 348 处调用机械迁移为 `new Controls.X(...)`（含 Gallery 示例字符串同步更新；Switch 系/Button 简单重载等特殊形态按帮助方法绑定语义逐个核对，DropdownTests 第三位置参数仍绑 LeadingIcon 原样保留）。Gallery 示例补齐多控件合页缺项：Toggle/Repeat、DropDown/Split、Slider/Range/Rating、TextField/Password、Chip 四件、LazyList/LazyGrid+Scrollbar、Pager+PipsPager、ListView/ListBox、Shapes 四形、ContextMenu 项、TreeView TreeItem、下拉菜单页由描述文字改真代码示例。焦点保留后续修：摘 AutoSuggestBox 开焦桥接（焦点落首项改保留文本框）、外点关闭豁免锚点本体点击（呈现器 RequestDismissFromOutside 带位置，主键/滚轮点在锚上不关）、原生弹窗窗失活到宿主窗不关闭、面板覆盖式 Auto 滚动条、精确锚宽改紧宽量测保右内边距。CI 改仅手动触发（workflow_dispatch，推送不再自动跑）。同批：TextField 壳内容纵向居中（VerticalContentAlignment.Center，壳拉高时文字不再顶对齐）；NumberBox 字段填满至步进钮区左界（空白区点击亦聚焦字段）；Gallery 多控件合页拆为一控件一 Expander（Toggle/Repeat、DropDown/Split、Slider/Range/Rating、TextField/Password、Chip 四件、ListView/ListBox、Shapes 四形、NumberBox 两模式（同宽 200 对照、Compact 计数移框下避免 Header 撑高错位）、Pager 与 PipsPager；Scrollbar/PipsPager 等配件随宿主同节保留）。模式语义随后对调回 WinUI 口径（Compact=竖排缩合钮、Inline=并排双钮，均悬停/聚焦浮现；此前实现标反已纠正，步进点击测试几何同步更新）。全量 1017 绿（Core 631+Declarative 210+Rendering 124+Pixel 52）。 |
| 2026-12-14 | 文本输入分层正名 + TextBox 滚动/右键菜单 + 光标跟随收口 | 分层定案（用户）：EditableText = 无边框无背景纯编辑能力（原 TextInput 元素正名）；TextBox = 边框+滚动能力+单行/多行设置+右键菜单（剪切/复制/粘贴/全选）；PasswordBox = 边框+滚动+右键（粘贴/全选）。单行模式横向撑开、纵向恒单行、只横向滚动且永不显示滚动条；多行模式双向撑开、自动换行、只纵向滚动且溢出时右侧按需显示滚动条（Auto 覆盖式）。误置归位：PasswordBox_Render（自 RadioButtons）、Scrollbar（自 Slider）、PipsPager（自 Expander）、TeachingTip（自 ContentDialog）各回自有文件。实现：TextInputNode 新增外部 ScrollState 通道（壳持状态同源驱动滚动条与偏移、MaxValue 量测同步；无壳时内部自持）、滚轮本轴滚动（单行竖轮驱横向、多行只纵，Shift 交换轴，到界不消费留外层）、SelectAll 与剪贴板守卫复用，壳层右键菜单经宿主子树找纯输入节点执行，壳内容圆角裁剪（溢出不画出框）。光标跟随：光标移动类操作（输入/导航/点击/聚焦/程序化回写/视口尺寸变化）一律把光标滚进视口，跟随旗与用户滚动互斥（滚轮/拖条后不再争夺），摆放闭包内按最终视口现算自洽。真机取证（MCP 三树）：多行溢出后光标子节点底边恒贴视口底、滚动条 12 宽贴右缘；根因定位为布局 Size.Height 不含文末换行后的空行——内容高度改取最后一行底边与布局高较大者。附带修正：Batch3 两个 NumberBox 步进测试坐标停留在旧模式几何（Compact 点在钮外、Inline 点在下钮上）按现模式几何更正；SemanticsBridge 光标 Y 期望更新为纵向居中口径 (40−16)/2=12。AGENTS.md 新增测试纪律：测试除断言外须打印被测控件 element/node/composition 树启发式核对。全量 1027 绿（Core 637+Declarative 214+Rendering 124+Pixel 52）。 |
| 2026-12-14 | PasswordBox 与 TextBox 解耦（平级共用壳） | 用户裁定 PasswordBox 委托 TextBox（password 布尔形态）不合理：掩码/显钮/菜单差异寄生 TextBox 分支、与三层定案矛盾。重构：抽内部共用壳组装件 BuildTextControlShell（边框槽/圆角裁剪/内边距/占位符/多行滚动条/右键菜单挂载，形态差异由调用方传入）；TextBox 删 password 参数只组装自己的剪切/复制/粘贴/全选菜单；PasswordBox 自持显示状态并在自己文件里构建 RevealButton、仅粘贴/全选菜单，不再经 TextBox。Demo/AppDemo 两处 Password:true 调用点改 PasswordBox。真机三树：密码输入宽 592 + 眼钮 32 贴内侧右缘、visual 偏移与节点树一致。全量 1027 绿（Declarative 全套间歇抖动、重跑全绿，既有flake）。 |
| 2026-12-14 | 超长文本点击两修：量测试算不毒化偏移 + 边框区点击聚焦 | 用户报：①点击接近右侧边框时文本左移一段且从点击点选到当前（次生选区）；②点击左内边距红框区失焦。根因①：量测趟试算跟随用量测视口（紧宽 320）写偏移，排列是拉伸宽（624），提交趟只做最小修正拉不回，随后同点微动按新偏移反算拉出选区——单元复现（偏移被毒化为 304）后修：试算趟（commit=false）只同步 MaxValue、不动偏移、不动旗标。根因②：壳内边距/边框区不进输入节点命中。修：BuildTextControlShell 在 Padding 布局修饰器之前挂 PointerHandler（排在之后会被挂到内层输入节点上，真机/单测日志定位），区外主键按下转发落点并就近钳制、区内不重复处理（防点击链双计）。真机复验：右侧内点击光标在点击处（相对 602）文本不移、无选区；左侧内边距点击保持聚焦（accent 在）光标钳文首。全量 1029 绿（Core 638+Declarative 215+Rendering 124+Pixel 52）。 |
| 2026-12-14 | MenuFlyout 命中范围对齐 WinUI 窗口化 Popup（保留原生窗可溢出） | 用户报右键菜单点击区大于可见部分、外距点击穿不下去。研究定案（microsoft-ui-xaml Popup.cpp/ThemeShadow.cpp + WinUI Gallery MenuFlyout 实证：菜单可溢出窗界、阴影随内容动画=内容自绘非系统窗影）：WinUI 窗口化 Popup 用紧致内距（非工具提示 10,2,10,18），窗矩形=面板+该内距，阴影 DropShadowVisual 为 TransparentForInput、不参与命中。Avalonia 原生 Popup 窗不支持 alpha 穿透（已知限制），故等价实现：保留原生窗（溢出不变）、MenuFlyout 家族（ContextMenu/Flyout/DropdownMenuItem 子菜单）装饰外距由完整模糊外溢 (18,10,18,26) 收紧到 WinUI 窗口化内距 (10,2,10,18)（ThemeShadow.WindowedPopupExtent，模糊尾部在窗边仅约 3% 峰值、裁切不可察），且弹窗内容根在外距环带内的按下按外点处理（请求关闭并吞噬，与宿主外点轻Dismiss语义一致；陷阱型不适用）。不做事件转发。量测合同测试锁定命中范围恰为面板+窗口化外距；级联宽度断言同步新内距。AutoSuggest 选择面板维持原生窗+完整外距（既定溢出+滚动条策略，本轮不扩散）。 |
| 2026-12-14 | 右键菜单改真附加式（去包装层）：ContextMenuModifierNode + fluent ContextMenu | 对照研究：Compose ContextMenuArea 内部也包 Box（Modifier.contextMenuDetector + remember 的 ContextMenuState，propagateMinConstraints 不扰布局）；WinUI3 是 UIElement.ContextFlyout 属性（框架派发 ContextRequested 自动弹、无包装层）。原实现 Controls.ContextMenu 套一层 Box 挂 PointerHandler，扰动布局（曾逼出 TextBox 壳 Align 补丁）。重构为附加式：Core ContextMenuModifierNode（PointerInputModifierNode 子类，次键松开开/再按关、开关状态住配对锚点，PopupAnchorElement 新增 OpenManagedByNode 使描述符不夺取 IsOpen/落点，协调器内容同步查节点开态）；Declarative ContextMenuElement 描述符 + ContextMenuLink（脉冲 Animatable 触发重组）；fluent Element.ContextMenu(items, enabled, placement) 即 WinUI ContextFlyout 对等调用。[Composable] ContextMenu 签名保留、内部改走附加式（面构建抽 BuildContextMenuSurface）；TextBox 壳改 fluent 并删 Align 补丁。既有菜单套件（开合/级联/外点/失活）全绿 + fluent 无包装层专项测试。全量 1035 绿（Core 641+Declarative 218+Rendering 124+Pixel 52）。 |
| 2026-12-14 | 文本三修：密码首字失焦 / 拖选自动滚动 / 右键保选区 | ①密码框输首字显钮出现使内容层从输入节点换成 Row、节点重建丢焦点——尾随槽改为恒常驻（空值零宽占位），输入节点身份跨首字不变（真机 dump：同 id、592 宽、光标在掩码后、accent 在）。②拖选拖出视口边缘不自动滚动：OnPointerDrag 记指针位置、光标出视口置跟随旗，布局提交后以同一指针位置按新偏移重映射光标并再失效量测续推（静止指针逐趟滚动到文界停）。③右键清选区：次键按下且落点在已有选区内时保留选区仅聚焦（菜单复制/剪切作用于选区），区外才收起落光标。三条均先红后绿回归（密码节点同实例+焦点、拖选续推到文末入视口、次键内外选区行为）。全量 1034 绿（Core 641+Declarative 217+Rendering 124+Pixel 52）。 |
| 2026-12-14 | 拖选自动滚动真实链修复（量测失效缺失） | 上条续推修复在单元直调路径成立、真实宿主仍不滚：OnPointerDrag 此前只 InvalidateDraw，真实 Avalonia 帧循环下没有下一趟布局、跟随永远不执行（日志定位：拖拽后无 AdjustScroll 提交趟）。修：光标在视口外时同时 InvalidateMeasure 驱动布局趟（续推已在每次提交后自失效量测成环）。新增真实窗口集成测试（PixelTests：Headless 窗口 MouseDown/Move 静止保持，逐帧泵送断言偏移逐趟递增到 max、光标到文末入视口）。全量 1036 绿（Core 641+Declarative 218+Rendering 124+Pixel 53）。 |
| 2026-12-14 | 右键纯菜单化：不动光标/选区、不触发拖拽滚动与 Clickable | 用户定调：点右键不修改光标位置（区内区外皆然，取代上一条区内保选区/区外收起的口径——次键只聚焦，菜单唤起归 ContextMenuModifierNode），且不触发拖拽滚动、clickable 等事件。修四处（次键专有判定=带 Secondary 位且无 Primary 位，触摸/手写笔 Pressed 语义不受影响）：TextInputNode 次键按下只聚焦、回退 OnPointerPress 的 secondary 选区保留分支；Clickable 次键不记按下（松手不触发点击，此前次键完整手势会误发 Click）；ScrollDragTracker 次键不登记拖拽；NumericUpDown 步进钮次键不步进。三条新回归（文本次键全保留+拖动无选区变化、Clickable 次键不触发对照主键触发、滚动次键不滚对照主键滚）+ 既有套件全绿。全量 1038 绿（Core 643+Declarative 218+Rendering 124+Pixel 53）。 |
| 2026-12-14 | AutoSuggestBox 键盘导航进下拉 + Tab/失焦隐藏（布局复核无拉伸） | 用户报：截图布局不对、焦点在输入框且下拉展开时按 Down 不进下拉、Tab 移走焦点下拉不隐藏。真机节点树复核布局本身正确（行距 39.62 紧密排列、面板宽=文本框宽、PCM 真尺寸与截图缩放观感差异），并以真实字体集成测试锁定行紧密排列合同。功能两修：①AutoSuggestSlot 方向键导航——头与项共用 KeyHandler，Down 进首项/下移、Up 上移、首项再 Up 回输入框，项滚入视口（导航前强制 FocusOwner.RebuildTargets 纳入刚展开的弹窗项）；②建议项 IsTabStop=false（DropdownMenuItem 新增 isTabStop 参数默认 true 不影响既有调用），Tab 跳过项移出两者；失焦隐藏按用户规则——焦点事件（事务提交后派发）时焦点既不在输入框也不在下拉子树的任一片段内即关下拉。两条回归（方向键四向移焦断言焦点同一性、Tab 离开后下拉摘除）。全量 1041 绿（Core 643+Declarative 220+Rendering 124+Pixel 54，Declarative 间歇抖动重跑全绿既有flake）。 |
| 2026-12-14 | 生成器落点可配（属性/csproj双通道）+ _Render 全量并入 ControlRenders + Gallery 示例同步 | 生成器：落点三档 SameNamespace（默认，同命名空间顶级类型）/SameClass（嵌套回所在类，类非 partial 报 GEN004）/CustomNamespace（空或非法命名空间报 GEN010；非法落点值 GEN011）；优先级 [GeneratedElementOptions] &gt; csproj 属性（ReactorGeneratedElementLocation/ReactorGeneratedElementCustomNamespace，经 CompilerVisibleProperty 透传）&gt; 默认；生成代码除关键字外全部 global:: 形式（转发调用改走全路径 builderPath，修此前裸方法名）。框架侧：37 个 Controls.*.cs 与 Controls.cs/LocalTextStyle 内 TextStyleProvider 全部并入 src/Reactor/Declarative/Controls/ControlRenders.cs（internal static class ControlRenders，命名空间 Reactor.Declarative.Controls），生成 Element 落 Reactor.Declarative.Controls.* 顶级类型；命名空间级公共类型（TreeItem/枚举/记录等）拆为独立文件留在 Reactor.Declarative；NavigationViewSettingsTag 移公开持有器 NavigationViewTags.Settings。Gallery/PixelTests 以 csproj SameClass 保嵌套生成（调用面不变）。消费方文件补 `using Controls = Reactor.Declarative.Controls;` 别名保持 Controls.X 调用文本不变。Gallery 65 处示例代码与实际代码逐字同步并保留格式化（DemoRow 拆包、去缩进），真机代码块核对一致。全量 1034 绿（Core 641+Declarative 217+Rendering 124+Pixel 52，Declarative 间歇抖动重跑全绿既有flake）。 |

## 6. 声明层重构：函数组件迁移（大任务，独立于 §5 流水）

> 来源：2026-12-12 设计讨论定案汇总（决策行见 §5 末行）。本节自包含，逐项打勾推进。
> 已装本地技能（.opencode/skills，未入库）：官方 csharp-expert、社区 dotnet-csharp-source-generators（生成器工程外壳可参考；拦截器与 hooks 分析器须另查 Roslyn 官方设计文档）。
>
> 注意事项（讨论中纠正过的关键点，非任务项）：
> - 模型是 React 式而非 Compose 式：函数体由框架调用（生成类型是凭据），不是调用点直调发射。Compose 的直调发射靠 Kotlin 编译器插件组键+记忆化织入，C# 无此机制，不复制。
> - 生成器只能新增文件、不能改写已有代码；拦截器只能拦普通方法调用，构造函数、运算符（含隐式转换）、委托转换明确禁拦。lambda 身份注入若将来真要做，只能落在显式普通方法调用点上。

### 6.1 作者面与生成器

- [x] Declarative 落三个公共属性：[Composable]（标函数，亦为分析器作用域判据）、[ReactorHook]（标自定义 hook 函数）、[RenderImplementation]（生成类型头部，nameof 引用 builder 供 F12 跳转）。
- [x] 生成器工程：netstandard2.0 分析器工程（IsRoslynComponent、Microsoft.CodeAnalysis.CSharp），职责一：扫描 [Composable] 静态函数生成嵌套 Element 类型。
- [x] 生成类型规则：嵌套于 Builder 所在类型内且该类型必须 partial；函数名 <Component>_Render 剥后缀得裸类名；参数逐个变 init 属性（ctx 参数除外、默认值与 params 保留）；Render(ctx) 转发调 Builder 并把 Builder 返回值原样透传（含 null）。（注：引擎不做类型注册表、不需要 ModuleInitializer——匹配靠虚 Render 调用 + 哨兵分流自足，帧懒创建于首次 hook；命名空间规则就此关闭，无需单独议生成子命名空间。）
- [x] 生成器形状诊断（error）：函数名非 <Component>_Render 结尾（强制约束，不得省略后缀裸用）；Builder 非 static 或在顶层语句里；容器类型非 partial；含 ref/out/in、async、迭代器、重载同名多义、泛型形状生成失败时明确报不支持并给出改写方向。
- [x] 同步上下文：生成 Render 内压 ThreadStatic 当前帧并以 System.Threading.Lock（可重入，官方文档确认：同线程可递归进入）保护，调完 Builder 还原（try/finally）；Hooks.* 读环境栈顶，Builder 签名不强制带 ctx 参数（显式传 ctx 亦允许，二者等价，以最终签名定案为准落到生成模板）。

### 6.2 运行时基座（Element / Traits / 帧 / 协调器）

- [x] Element 基类：保持 record 形态，加 Render 三态虚方法（哨兵=结构同步仅对框架结构类型；null=展开为空、子树=展开）与内部哨兵元素类型（internal sealed、私有构造）；加 MatchesInTree 虚方法（默认走记录 Equals、不参与哈希），含委托参数的生成类型重写为元组 Equals（集合参数单独 SequenceEqual 分支）。（注：不加基类 Children 虚属性——结构子元素继续由协调器类型分发取得，生成类型一律经 Render 展开不走哨兵；PropagateMinConstraints 落 Element 基类属性是另一件事，保留。）
- [x] Traits 标志位：Element 与 Modifier 描述符各一套 [Flags] 枚举（HasDelegates 首位，后续可扩展），基类虚属性 Traits + HasDelegates 便利访问器；生成类型静态算标志，结构元素实例级扫 Modifier 链计算；带委托的框架描述符（Clickable/KeyActivate/指针处理/绘制/焦点探针等）逐个标记。（注：HasDelegates 只是分流开关，不记录任何委托身份——无委托时相等可跳过，有委托时同步必 Update 进修饰节点；ComposableDelegate 包装与 MethodHandle/拦截器/Caller 信息键三案均不需要，仅留作实测抖动成热点时的备选。）
- [x] Modifiers.Set 语义改造：同位置同类型（含同一预置实例）复用必 UpdateNode、不再 Reset，仅结构变化（类型/预置实例变化）建新节点；带委托描述符即使相等也必 Update。Reset 全量审计结论：仅 4 个重写点（VisualProperties/GraphicsLayer 通道、Grid/Canvas/Flex 放置），后三者 Update 全字段写、Reset 冗余；仅 VisualProperties 偏写依赖清场，已收进其 Update 内部（先 Reset 再写声明字段，与字段级合并语义一致）。契约测试已改口径锁定（Set_Updates_Reused_Node_Without_Reset）。
- [x] 帧运行时：帧记录按身份路径键控（父路径 + Key/下标段 + 元素类型判据，类型/Key 不一致强制重置并跑旧帧效应清理）；懒创建于首次 hook 调用；脏帧浅先深后渲染（祖先清后代）；双清理路径统一（身份代际清扫 + 包装脱离清扫，离场保留豁免、弹窗硬拆除同趟、孤儿帧可扫）；观察作用域挂帧。（注：v1 不做相等跳过——父同步无条件重调 Render 并取最新版，React 默认语义，状态跟位置走；容器回收/分支互换的状态延续还是重置只由类型+Key 判据决定。）
- [x] 协调器顺序：Render 调用提前到选型判断之前（返回值哨兵/空/子树决定节点形态），Matches 以期望节点类型（元素 CLR 类型 switch）为准；展开子树根用专属身份段与声明子层隔离（防模式切换串位）。
- [x] 删除公开 ElementKind：期望类型改类型 switch（NodeFactory.ExpectedNodeTypeFor）；能力元素封闭工厂，未知且非可展开类型抛错；生成类型统一包装容器节点（NodeKind 与 PropagateMinConstraints 落到 Element 基类属性并随模式切换更新布局）。（2026-12-13 完成）
- [x] 委托通道分工落地：叶子回调走 Modifier（框架挂外层节点），逻辑回调走参数；参数里的委托保持裸类型（本轮不引入任何委托包装类型，ComposableDelegate 已消解）。

### 6.3 分析器（独立诊断工程，与生成器同仓不同程序集或同工程双类）

- [x] hooks 作用域规则：hook 调用（含对 [ReactorHook] 函数的调用）只能出现在无条件顶层、且宿主为 [Composable] 函数 / [ReactorHook] 函数 / 生成 Render；事件回调、普通函数、非栈式 lambda 内调用一律报错。
- [x] hooks 分支规则：v1 语法启发式（if/else、switch 分支、循环、条件访问、&&/|| 右侧、条件早退之后用 hook）拦截，CFG 判定（支配出口）作增强；循环与早退不靠空 hook 占位绕过。（注：lambda 捕获父层快照值进子树内部的错误形态在此拦——捕获的是非槽对象的参数/局部值时给警告；自有状态的 handler 靠脏标记自愈，不拦。）
- [x] 直调禁令：直接调用 [Composable] 函数体报 error（只许经生成类型展开）；[Composable] 函数缺 EditorBrowsable(Never) 时给提示（隐藏补全靠该属性本身，分析器只查缺失不负责隐藏，同程序集补全抑制的 IDE 限制在文档注明）。
- [x] 元素可变成员检查：Element 派生类型出现非 init 可变字段/set 属性（静态可变字段同禁）报警告以上；只读字段引用状态对象（ScrollState 等）豁免；内部桥接元素的只读状态引用同豁免。
- [x] CA1707 压制器：DiagnosticSuppressor 仅对 *_Render 方法抑制命名下划线警告（抑制 ID 独立、可审计可关闭）；其余下划线命名照报。
- [x] 运行时兜底：钩子槽位带种类标签（UseState<类型名> 等，HookSlot.Kind），次序/泛型错位抛 InvalidOperationException 点名槽位序号与首建/当前种类（不用强转失败的含糊错误）；两条回归用例锁定。

### 6.4 控件迁移（已完成：双路径过渡期结束，旧层删除，2026-12-13）

- [x] 简单控件先行：Button、Toggle（Switch/Checkbox/Radio）、Progress、Tab 改写为 [Composable] 函数 + 生成类型；交互源/焦点对改由槽位对象持有，CustomDraw 委托与状态规格用槽位记忆稳定描述符。
- [x] 复杂控件跟进：Slider/RangeSlider（双拇指焦点探针改读键盘焦点位不变）、Scrollbar。
- [x] ComboBox：桥接状态机（弹窗桥、宽度钉、居中武装）整体进槽位状态对象；PopupFocusBridge 等内部元素保持透传哨兵不改语义；打开居中焦/滚动武装时序不变。
- [x] DropdownMenuItem：悬停时序状态（Animatable + 代次）进槽位，ConditionalWeakTable 键从组件实例换状态对象；级联展开态语义不变。
- [x] 日期/时间合成头：保持协调器合成透传元素路径，不进函数组件形态（迁移期未动，确认仍为合成透传）。
- [x] 删除旧层：Component / Component<TProps> / ComponentElement / ComponentRegistry / ControlRegistry 与 ControlSlot / ElementKind 全部移除；助手改由生成类型直接构造（RenderContext 静态入口类保留为语法糖）；引擎根与 ReactorHost 改收 Element；Demo/AppDemo 根转手工可组合 record（长命状态对象以只读字段持有，与槽位对象同效）、测试与 Demo 共约 105 处引擎构造点迁移完成。删层连带修复：ResolveExpansion 渲染后清脏吞组合期写状态，改为渲染前清脏（同趟自愈/失控循环检测恢复）。
- [x] PropagateMinConstraints 逐控件核对落点：与备份分支（backup/current-usable-2026-12-13）旧组件逐个对照——ComboBox（面板三层+项）与 ContextMenu 包裹层落点一致；ComboBoxItem/DropdownMenuItem 旧版为类型无条件 override，新版改在 builder 组装根置 true（直构生成类型同样生效，实例级标志仅为冗余保留）。

### 6.5 验证与收尾

- [x] 分批编译与全量测试：每批迁移后跑对应测试项目，全量以 dotnet test（AvaloniaReactor.slnx）为准，跑前先停 Demo 防 DLL 占用；收尾全量 859 绿（Core 593 + Declarative 109 + Rendering 122 + Pixel 35），总数较迁移前 852 不回退。
- [x] Demo 手动矩阵：Tab 首落点与焦点环（键盘亮/鼠标不亮）、对话框内 Tab 陷阱与 Enter 默认按钮、关后焦点回位、级联菜单、ComboBox 开合与键盘导航、右键菜单开闭。2026-12-13 经 computer-use 实机复验全过：首 Tab 落「点我 +1」亮环、再 Tab 到「重置」；坐标点击无环且计数/面板切换正常；对话框 Tab 环落「关闭」、Enter 关框、再 Tab 到「打开第二窗口」证焦点回位；ComboBox 展开选中项居中、方向键+Enter 选到「草莓」、Escape 关且值不变；右键菜单点击点展开、级联子菜单右侧展开、点「计数 +10」回写且整链关闭、外点左键吞键关闭（底层 ComboBox 不被打开）。
- [ ] NativeAOT/裁剪冒烟：确认生成路径零反射依赖——src 内 Delegate.Method 调用点已 grep 确认为零（委托身份消解后无残留）；2026-12-14 库已标 IsAotCompatible（IL2075 调试转储反射已抑制）、Demo/AppDemo/Gallery 已标 PublishAot，Gallery 发布托管编译与 Trim 分析已过；原生链接（vswhere/MSVC）待有 VS Build Tools 的机器补验，本机结论只到托管侧。Trim 全裁剪模式仅作元数据保留的辅助验证，不冒充 AOT 结论。
- [x] 文档同步：仓库无 README.md（无此文件可同步）；AGENTS.md 约定核对无过时项；本节勾选状态与 §5 流水按批更新（§6 仅剩 Demo 手动矩阵与 AOT 发布冒烟两项待外部条件）。

## 7. 控件对齐 WinUI 2026 + Gallery 重构（大任务，独立于 §6）

> 来源：2026-12-13 用户实测问题清单 22 项 + 总要求：凡对标 WinUI3 的控件，严格按 WinUI 2026（perf2026）样式、动画与能力复刻；C++ 侧构造的动画/故事板必须定位到参考文件；布局类问题先修基础层通用路径，不逐控件打补丁；每项完成以截图与 microsoft-ui-reactor Gallery 对应控件对照验收并打勾。
>
> 三轮自审结论（动手前）：
> 1. 顺序：先基础层共因（内容不可见类、浮层面板基线、TeachingTip 生命周期、NavView 内容溢出、NumberBox 默认高亮根因），再逐控件样式/动画对齐，最后 Gallery 两层重构与设置页——避免在未修地基上重画外壳；去重项（Pager 收口、NumberBox 唯一、SelectorBar 三样式）在逐控件期顺带收口引用。
> 2. 范围：每控件只读其 perf2026 模板 + themeresources + 主 cpp 三件（见 7.1 清单），动画构造点在 XAML Storyboard 或 cpp 中按需定位，不全仓通读；无 WinUI 源者（Chip、NavigationBar）明确标注替代参考（Compose Material3 / Fluent bottom-nav），不假装对齐 WinUI。
> 3. 防返工：内容不可见类先在纯逻辑层复现定位层（量测/排列/绘制/颜色），通用修复后再逐控件；验收标准统一为截图对照 + 状态矩阵（normal/hover/pressed/disabled/selected）+ 键盘焦点 + 逻辑回归测试；Gallery 两层导航依赖 NavigationView 本体先修好（§7.3 首项）再动外壳。
>
> 复审修订（2026-12-13 三遍审视后）：
> - 顺序收紧：§7.2 基础层 → NavigationView 本体 → 去重删除（Pager 收口/NumberBox 唯一/SelectorBar 合一，先删后迁避免把死控件搬进新 Gallery）→ Gallery 两层骨架与单页壳（旧样例先平移入壳）→ 其余控件逐个修在最终页面里 → 设置页。避免样例页改两遍。
> - 先验证再开工两项可能已随基础修复消失的问题：#7 内容溢出（RowLayout 剩余宽已落地）、#20 页内 NavView 示例消失（帧包装收口已落地）——复现不存在即直接打勾注记，不重复造工。
> - 动画子项显式化：§7.3 每项含动画复刻（perf2026 Storyboard 时长/缓动或 cpp 构造点，位置记入 §7.1 对应行 ThemeTransition 记录），不单列动画大项（逐控件随样式一并验收）。
> - 验收定义补齐：Chip 按型定义语义（Assist 无选中带图标 / Filter 可选带勾 / Input 带尾部关闭 / Suggestion 列表选择，参考 Compose Material3）；CommandBar 按 WinUI 行为验收（动态溢出、主次项开合、键盘）；TeachingTip 出视口关闭走 placement 失败信号（锚点与工作区无交集 → 关闭请求），不写 TeachingTip 私有几何补丁。
> - 不在范围：reactor gallery 有而我们无的整类控件（ItemsRepeater/ItemsView/SemanticZoom/SwipeControl/DataGrid/PropertyGrid/ToggleSplitButton 等）不新增；Demo/AppDemo 仅同步去重删除的引用面，不借本任务重排 Demo。

### 7.1 参考清单（WinUI perf2026 / cpp 动画构造点，动手前已核文件存在）

仓库根 `microsoft-ui-xaml/`（下为相对该根的路径；模板优先 `*_perf2026.xaml`，无 perf2026 变体用原版）：

| 控件 | 模板 XAML | ThemeResources | C++ 逻辑/动画入口 |
|---|---|---|---|
| NavigationView | `controls/dev/NavigationView/NavigationView.xaml` | 同目录 `NavigationView_themeresources.xaml` | `NavigationView.cpp`（UpdatePaneDisplayMode 等） |
| SplitButton | `controls/dev/SplitButton/SplitButton.xaml` | `SplitButton_themeresources.xaml` | `SplitButton.cpp` |
| ComboBox | `controls/dev/ComboBox/`（模板在 themeresources 内） | `ComboBox_themeresources_perf2026.xaml` | `dxaml/xcp/dxaml/idl/winrt/controls/microsoft.ui.xaml.controls.idl:2414`，cpp 于 dxaml 层（修时定位） |
| TextBox | `controls/dev/CommonStyles/TextBox_themeresources_perf2026.xaml` + `TextControlsCommon_themeresources.xaml` | 同左 | `dxaml/xcp/core/native/text/Controls/TextBox.cpp` |
| PasswordBox | `CommonStyles/PasswordBox_themeresources_perf2026.xaml` | 同左 | `dxaml/xcp/core/native/text/Controls/PasswordBox.cpp` |
| NumberBox | `controls/dev/NumberBox/NumberBox_perf2026.xaml`（回退 `NumberBox.xaml`） | `NumberBox_themeresources.xaml` | `NumberBox.cpp` |
| ListView/ListBox | `CommonStyles/ListViewItem_themeresources_perf2026.xaml`、`ListBox_themeresources_perf2026.xaml` | 同左 | ListView `dxaml/.../controls2.idl:2279`（ListViewBase 于 dxaml 层，修时定位） |
| Flyout | `CommonStyles/FlyoutPresenter_themeresources.xaml`（菜单面另见 `MenuFlyout_themeresources_perf2026.xaml`） | 同左 + `CornerRadius_themeresources.xaml` | `dxaml/xcp/core/core/elements/Flyout.cpp` |
| ToolTip | `CommonStyles/ToolTip_themeresources.xaml` | 同左 | ToolTip `controls.idl:2380`（dxaml 层） |
| ContentDialog | `CommonStyles/ContentDialog_themeresources.xaml` | 同左 | ContentDialog `controls2.idl:1782`（dxaml 层） |
| TeachingTip | `controls/dev/TeachingTip/TeachingTip.xaml` | 同目录 themeresources | `TeachingTip.cpp`（锚点/关闭行为） |
| MenuBar | `controls/dev/MenuBar/MenuBar.xaml` | 同目录 themeresources | `MenuBar.cpp` |
| CommandBar | `CommonStyles/CommandBar_themeresources_perf2026.xaml` | 同左 | `dxaml/xcp/core/core/elements/CommandBar.cpp` |
| SelectorBar | `controls/dev/SelectorBar/SelectorBar.xaml` | 同目录 themeresources | `SelectorBar.cpp` |
| TabView | `controls/dev/TabView/TabView.xaml` | 同目录 themeresources | `TabView.cpp`（页签行样式来源） |
| ScrollBar | `CommonStyles/ScrollBar_themeresources_perf2026.xaml` | 同左 | ScrollBar `controls.idl:2961`（dxaml 层；仅样式参考，样例页删除见 §7.4） |
| Pager | `controls/dev/PagerControl/PagerControl.xaml`（RepositionThemeTransition） | 同目录 themeresources（修时核） | `controls/dev/PagerControl/`（cpp 修时定位）；翻页语义另参考 ScrollView/ScrollPresenter（`controls/dev/ScrollView`、`ScrollPresenter`）与 FlipView 模板 |
| NavigationBar（无 WinUI3 源） | dev 目录无此控件、reactor 无此页——按 Fluent bottom-nav 规范自拟（图标+标签+指示器），决策见 §7.3 | — | — |
| Chip（无 WinUI 源） | WinUI 无 Chip；参考 Compose Material3 Chip（`androidx`，修时定位）+ WinUI 气泡语义 | — | — |
| Gallery 外壳对照 | `microsoft-ui-reactor/samples/ReactorGallery/GalleryShell.cs`（两层导航+页签路由） | 各页 `ControlPages/<Category>/<Control>Page.cs`（单页三段：说明+活样例+源码折叠块） | — |

主题过渡（ThemeTransition / VisualState Storyboard / ThemeAnimation）逐控件记录（2026-12-13 全仓扫描核实，`perf2026` 优先）：

- NavigationView：`NavigationView.xaml` 内 Storyboard×4（窗格开合等状态动画在模板内），无 ThemeTransition 元素、无 ThemeAnimation 字面量；窗格模式切换逻辑在 `NavigationView.cpp`。
- SplitButton：`SplitButton.xaml`/`SplitButton_themeresources.xaml` 均无 Storyboard/ThemeTransition 字面量；`SplitButton.cpp` 经核（2026-12-13）无 Storyboard/ThemeAnimation/Animation 构造点——状态色走 VisualState Setter 瞬时切换，无动画需复刻。
- ComboBox：`ComboBox_themeresources_perf2026.xaml` 内 ThemeAnimation×2、Storyboard×7（下拉展开/收起动画在此，修时逐行提取时长曲线）；原版 `ComboBox_themeresources.xaml` Storyboard×20 备查。
- TextBox（TextField）：`TextBox_themeresources_perf2026.xaml` Storyboard×1；焦点下边框等状态动画在模板内；行为逻辑 `TextBox.cpp`（dxaml）。
- PasswordBox：`PasswordBox_themeresources_perf2026.xaml` Storyboard×1；逻辑 `PasswordBox.cpp`（dxaml）。
- NumberBox：`NumberBox_perf2026.xaml` Storyboard×1；spin 按钮显隐逻辑在 `NumberBox.cpp`。
- ListView/ListBox：`ListViewItem_themeresources_perf2026.xaml` ThemeAnimation×14、Storyboard×23（项状态/选中指示动画密度最高，逐项提取）；`ListBox_themeresources_perf2026.xaml` 无字面量动画。
- Flyout：`FlyoutPresenter_themeresources.xaml` 无 Storyboard 字面量（入场动画在 `Flyout.cpp` dxaml 侧构造，修时定位）；菜单面 `MenuFlyout_themeresources_perf2026.xaml` 同样无字面量（动画在 MenuFlyout cpp）。
- ToolTip：`ToolTip_themeresources.xaml` ThemeAnimation×2、Storyboard×2（淡入淡出在此）。
- ContentDialog：`ContentDialog_themeresources.xaml` Storyboard×2（开/关过度画面在此，修时提取）；逻辑在 dxaml ContentDialog。
- TeachingTip：`TeachingTip.xaml` 无 Storyboard/ThemeTransition 字面量——入场/锚定动画在 `TeachingTip.cpp` 构造（ConnectedAnimation 路线，§7.2/7.3 修时定位方法）。
- MenuBar：`MenuBar.xaml` 无字面量动画；展开切换逻辑在 `MenuBar.cpp`（hover-switch 行为来源）。
- CommandBar：`CommandBar_themeresources_perf2026.xaml` Storyboard×28（开合/溢出动画最密，逐项提取）；逻辑 `CommandBar.cpp`（dxaml）。
- SelectorBar：`SelectorBar.xaml`/`SelectorBar_perf2026.xaml` RepositionThemeTransition×1、ThemeAnimation×3、Storyboard×6（选中指示器移动动画）。
- TabView：`TabView_perf2026.xaml` AddDelete/Content/Entrance/ReorderThemeTransition 各×1、ThemeAnimation×7、Storyboard×9；`TabView.cpp` 亦有 ThemeTransition 字面量（cpp 构造点，修时定位）。
- ScrollBar：`ScrollBar_themeresources_perf2026.xaml` Storyboard×11（展开/收缩动画，样例页虽删、控件本体动画保留）。
- Pager：`PagerControl/PagerControl.xaml` RepositionThemeTransition×1（翻页重排动画）；FlipView 面 `FlipView_themeresources_perf2026.xaml` Storyboard×4 备查。
- TreeView（对照）：`TreeView.xaml` Content/Entrance/ReorderThemeTransition（ListView 项动画可参照）。
- Chip/NavigationBar：无 WinUI 源，无 ThemeTransition 记录（替代参考见上表，动画按替代参考+WinUI 通用时长曲线自拟并注明）。

`perf2026` 变体仅部分控件有（见上表），无变体者用原 themeresources 并注明。C++ 侧构造动画的控件（TeachingTip/MenuBar/ComboBox 下拉等）在修该控件时把构造点文件+方法补记到本节对应行。

#### 阴影基线（2026-12-13 实测确认，§7.2 阴影项依据）

- **Avalonia 容器裁剪**：纯 Avalonia 探针实测——100×100 `ContainerVisual` 默认（`ClipToBounds` 未设）不裁子视觉，120×120 子视觉完整画出（实测高 120）；`ClipToBounds=true` 时裁到容器界（实测高 100）。我们的 Clip 容器链设 `ClipToBounds=true`+Clip 几何，阴影子视觉在其外不受本节点 Clip 裁、但受祖先 Clip 容器裁。
- **矩形阴影掏洞（Avalonia 后端原生）**：`DrawingContextImpl.DrawRectangle` 对 outset 阴影先以 `Difference` 裁掉未平移的原矩形（挖洞），再平移画模糊形；洞恒等于完整元素矩形（不随 clip 内容变）。探针截图 + `Outset_Shadow_Holes_Out_Panel_Rect` 像素测试双证（贴边内侧无透光、下缘外有环）。
- **异形（掩膜）阴影**：`DropShadow.SourcePolicy` 三态（命名对齐 WinUI `CompositionDropShadow.SourcePolicy`）：`Auto`（仅当本节点本身即文本/图片叶子时掩膜，容器节点——哪怕子树含文本/图片后代——回落矩形；2026-12-14 按用户确认收窄，原“子树含文本/图片 op 即掩膜”会让含文本的面板误走掩膜、剥 own clip 的直角填充轮廓在圆角底角露方）、`InheritFromVisualContent`（恒掩膜）、`Rect`（恒矩形）。掩膜生成：子树快照重放取 alpha→三趟盒式模糊→染色→乘 `(1-源alpha)` 掏洞；大图降采样。Avalonia 公开 `DropShadowEffect` 为整层滤镜、无掏洞开关且内容重复输出，不采用；GPU 路（SkiaSharp 直连）需扩 `UnsafeAccessor` 批准范围，未拍板前不走。
- **顺序规则（已定）**：源尺寸恒为原尺寸（矩形=完整矩形；掩膜=未被本节点 clip 裁过的子树 alpha），顺序只决定影子像素是否被本节点 clip 裁：先 shadow 后 clip → 不裁；先 clip 后 shadow → 裁。矩形与掩膜一致。祖先 clip 恒裁影子像素（层级结构）。整数像素级裁剪，不存在几何求交问题；圆角不规整只是裁后像素形状。

### 7.1b 调试系统（最先做，后续一切修复的前置；2026-12-13 用户定）

> 顺序调整：先调试器 → 再阴影实现 → 再逐控件修复。新说明：没有可观察性时阴影/Clip 问题只能靠猜和像素试错（本轮实证），调试器是一切后续修复的眼睛。
> 参照系：Compose（Layout Inspector 看层级/边界/重组）、WinUI（Live Visual Tree 看树/边界/现场改属性）、Avalonia（DevTools 外置包看控件树/属性/边界分色）。我们缺的就是这三样中的树与边界。

- [x] 应用侧调试服务（`src/Reactor/Rendering/ReactorDebug.cs` 单例）：默认关；编程式 `Connect(pipeName)` 显式连接；环境变量 `REACTOR_DEBUG_AUTOCONNECT=1` 开启后才自动消费启动参数 `--reactor-debug-pipe=<名>`（或两段式）连接。命名管道客户端，后台线程收发，请求在 UI 线程取快照。（完成：`ReactorDebug` 单例 + 命名管道客户端；`REACTOR_DEBUG_AUTOCONNECT=1` 默认关，编程式 `Connect` 不受门控。）
- [x] 三棵树快照（各一个独立方法、大快照走文件交接、管道只回小应答）：①Element 树：尽可能序列化（类型/属性/children），二进制（图片流等）只报类型+长度，委托报标记，深度/条数封顶防爆；②Node 树：类型、边界（Position/Size）、测量尺寸、是否已排列、可见性、modifier 链类型名、Clip 几何（根坐标矩形+圆角+内缩）、阴影槽（层深/外扩/矩形/掩膜）、文本值；③CompositionVisual 树：对齐 Avalonia 调试器可见信息（类型/Size/Offset/Opacity/Scale/Rotation/Translation/ClipToBounds/Clip 几何界/Effect 摘要/子序），不可见项反射兜底（后续可随框架升级替换）。信封四层：进程（名+pid）→ 窗口（标题+kind 窗口/popup）→ Avalonia 路径（从 Avalonia 根到 CompositionRoot 的类型/Name 路径）→ 树；节点带路径 id 供三棵树互相定位（visual 的 node 归属）。（完成：Element 保留根实例图、Node 含测量/布局/Clip/阴影槽、Visual 对齐调试器可见面+反射兜底；信封进程→窗口→路径→树，节点路径 id 互定位。）
- [x] MCP 服务（`tools/ReactorMcp`，独立进程 stdio）：`start_session`（分配管道名并监听，回传启动参数与环境变量提示）、`app_status`、`dump_element_tree`/`dump_node_tree`/`dump_visual_tree`（三独立调用；传 resultPath 或 MCP 分配临时路径，等应用写完只回路径+字节数）、`stop_session`。查询过滤后置（第一期满足自用取证）。（完成：`tools/ReactorMcp` 零依赖手写 JSON-RPC；三棵树独立调用 + 文件交接；查询过滤后置。）
- [x] 实机验证：MCP 驱动 Gallery（带管道参数+环境变量启动）完成三棵树各一次取证，结构合法且与画面一致。（完成：Python 驱动 MCP 分配管道 → 带参启动 Gallery → app_status 已连 → 三棵树各取一次并核结构（Node 树 656 节点含 Clip/文本，Visual 树含 shadow 角色）。）
- [x] bringIntoView（2026-12-13 增补，用户要求）：MCP 工具 `bring_into_view` 按 dump id（n.路径）/文本（TextNode 精确→包含）/类型名定位节点（可限 rootId），沿祖先滚动链滚入视口（复用核心 `ScrollBehavior.BringIntoViewNode`，alignment minimal/start/center/end，默认 minimal)，应答回解析到的 dump id、类型、滚动前根空间边界与是否实际滚动。动因：UIA 滚动粒度太粗（约一页一跳）在长页面定位失败率太高；实证：Gallery 导航页一次定位 SelectorBar 项「一」并以 Start 对齐滚到顶端截图核对 pill。顺带修复：MCP stdio 未设 UTF-8 使中文参数被控制台代码页转码损坏（现 Main 设 Input/OutputEncoding=UTF-8）、快照文件带 BOM（WriteAtomic 改无 BOM 输出）。未找到返回明确错误（id/text/type 回显）。（增补 2026-12-13：Node dump 新增 `automationId` 字段（宿主语义节点的稳定值，与 UIA 元素 AutomationId 同源同值），bringIntoView 支持按 automationId 定位——建立 UIA 树 ↔ 调试器树关联；AutomationId 本体保持 TestTag ?? 语义数字 id（跨实例稳定、语言无关的规范值），路径 id 只作 dump id，不冒充 AutomationId。实证：PowerShell UIA 读「主页」AutomationId=57 与 dump 同值、按 automationId=57 反查定位成功。）

### 7.2 基础层（先行，通用修复）

- [x] 阴影实现（独立子视觉+顺序规则，置于逐控件修复之前；调试器落地后开工）：行为按上方《阴影基线》末条已定规则（源恒原尺寸；shadow→clip 不裁、clip→shadow 被裁；矩形与掩膜一致）。实现要点：抽取 outset 阴影 op 时记录所处 clip 层深、影子视觉按层深挂进 clip 容器链（深度 0=根下第一位）；掩膜取 alpha 时跳过本节点自身 clip 的推/弹以保原尺寸（后代 clip 保留）。现状差距：clip→shadow 顺序两种影子都不被本节点 clip 裁（NavigationView 一处）、掩膜源会被本节点 clip 裁小。验收：新增像素测试覆盖两顺序×两类影子 + 全量绿 + Gallery 浮层抽查；完成后回头复验 §7.2/§7.3 全部已勾项再重新打勾。（完成：抽取按 clip 层深分组挂层、掩膜源跳过本节点 clip 推栈保原尺寸、矩形 Auto 回落合成；像素测试锁定四象限（矩形/掩膜×两顺序）+ 掏洞/跟随字形；全量绿。）
- [x] 内容不可见类共因定位（ComboBox / TextField / PasswordBox / ToolTip / MenuBar 内容不可见，含 Status 页 ScrollBar 样例不显示同类线索）：纯逻辑层复现（真实控件 + 真实字体量测）先定位层级（量测/排列/绘制/前景色——首查 LocalTextStyle 未指定颜色在绘制端的回落是否完整），通用修复后再逐控件回归；不猜单点原因。（2026-12-13 进展：根因确认为绘制端未回落——框架内部文本样式全未指定时 EffectiveBrush/TextColorFor 直用 A=0 透明色，已统一回落主题主文本色；逻辑审计 TextVisibilityTests 转绿，实机 ComboBox 头/面板项、TextField 值、PasswordBox 占位、ColorPicker 字段均可见。ToolTip/MenuBar 剩余可见性随面板基线项收尾，本项暂不打勾。）
- [x] 浮层面板背景基线（Flyout / ContentDialog / ToolTip / MenuBar 面板）：统一面板绘制面（背景+边框+阴影+圆角）走通用容器修饰，对照 FlyoutPresenter/ContentDialog/ToolTip themeresources，不逐控件补背景。（2026-12-13 进展：PanelSurface 落地且四者在 §7.3 收尾；阴影已拆独立子视觉（outset 规格抽离、画布按规格外溢外扩、挖洞保留环、继承面板变换，不占布局、不受面板画布裁切，CompositionPixelTests.Outset_Shadow_Holes_Out_Panel_Rect 锁定半透明面板内部不透阴影）。MenuBar 面板在 §7.3 MenuBar 项，本项随其收尾打勾。）
- [x] TeachingTip 生命周期（锚点出视口触发关闭 #14 + 未关闭切页清理 #15）：锚点可见性判定走通用 popup 链（锚点矩形与工作区无交集时 placement 失败 → 通用关闭请求信号，禁止飞到窗口原点），切页硬终止级联覆盖 TeachingTip。（2026-12-13：两呈现器 SyncPopup 共用 AnchorIntersects 判据出界即 RequestDismiss；TeachingTipLifecycleTests 双场景绿。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] NavView 右侧内容溢出（#7）：先验证 RowLayout 剩余宽修复后是否已不复现（复现才立项），残留则按内容槽量测/排列与卡片裁剪契约通用修复。（2026-12-13 验证：内容槽宽已正确（UIA scroll viewer 760=窗宽−窗格宽），截图内容不出卡片界，不复现关闭。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] NumberBox 默认高亮根因（#5）：spin 按钮默认可见性/状态位来源核查（与 §7.3 NumberBox 项同批）。（2026-12-13：`_hoverButton` 未初始化默认 0=上钮，默认态即画悬停底；改默认 -1 无悬停，NumericUpDownTests.Fresh_Node_Draws_No_Hover_Fill 锁定。样式本体对齐在 §7.3 NumberBox 项。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）

### 7.3 逐控件对齐（每项：读 perf2026 模板+cpp 动画点 → 复刻 → 截图对照 reactor gallery → 状态矩阵 → 打勾）

> 注：阴影实现变更影响全部浮层/面板类控件的视觉验收，下列已完成项已统一取消勾选；阴影项（§7.2 首条）落地后逐项复验（测试全绿+抽查截图）再重新打勾。

- [x] NavigationView 本体（#1 前半 + #20）：顶部图标尺寸（返回/窗格/搜索/设置 glyph 与 WinUI 一致）、选中胶囊与内容纵向居中、窗格列表滚动、左下角主题项底部空挡消除；页内 NavigationView 示例点菜单后侧栏与按钮消失（分组展开/飞出路径）修复。（2026-12-13：TitleBar 返回钮改 40 宽+2 边距纵向拉伸（perf2026 TitleBarBackButtonWidth/Margin）、窗格钮同口径、NavView 返回钮 48→40（SmallerPaneToggleButtonWidth）；项行内容居中根因在外盒顶对齐已修（外盒纵向拉伸+行内交叉居中）；底部空挡根因在 ColumnLayout 无纵向拉伸分配、窗格滚动区测得内容高使页脚停在中途，已补纵向拉伸分配（与 Row 横向对偶）；#20 根因 Expanded 收起时窗格头随窗格消失、无切换钮重开，内容卡补同款头行（PaneToggleButtonGrid 口径），NavViewAlignmentTests/LayoutTests 锁定。Gallery 两层导航本体见 §7.4。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] SplitButton 样式（#2）。（2026-12-13：按 SplitButton.xaml 模板分段绘制——主段/箭头段独立背景与半边框（PrimaryButtonBorder 1,1,0,1、SecondaryButtonBorder 0,1,1,1）+ 1px 分割列，尺寸取主题资源（主段 MinWidth 35、箭头段宽 35、Padding 11,6,11,7、箭头右距 12、圆角 4,0,0,4/0,4,4,0）；状态色按 VisualState：PointerOver→ControlFillColorSecondary、Pressed/FlyoutOpen→Tertiary、Disabled 透明底，边框统一 ControlStrokeColorDefault（elevation 渐变实色近似）；SplitButton.cpp 经核无动画构造点（状态瞬时切换）。SimpleControlsTests.SplitButton_TemplateSegments_DrawDefaultFills + 原点击/展开测试锁定，Gallery 实机截图对照。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] ComboBox（#3）：闭合头与展开面板内容可见，选中居中/键盘回归不退。（2026-12-13：头绘制改 perf2026 令牌族 ControlFillColorDefault/Secondary/Tertiary（旧 SolidBackground 族），边统一 ControlStrokeColorDefault；键盘聚焦换 HighlightBackground（外扩 4、圆角 7、2px FocusStrokeColorOuter）+ 左 Pill 3×16（按下缩 0.625）；内边距改模板 12,5,0,7+字形右距 14、MinWidth 64；占位符走 TextFillColorSecondary；退出淡出 120→167ms（ControlFast）；项补键盘焦点环；项内距/选中 pill/状态色经核已与模板一致未动。ComboBoxTests 17+1 全绿，Gallery 实机展开截图对照。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] TextField（TextBox）+ PasswordBox（#4）：输入内容与占位符可见，光标/选区回归。（2026-12-13：壳绘制改 TextControl 状态底——常态 ControlFillColorDefault、悬停 Secondary、聚焦 InputActive（旧实现常态即 InputActive、悬停无变化）；占位符 Tertiary→TextFillColorSecondary（TextControlPlaceholderForeground）；边框禁用态改 ControlStrokeColorDefault；聚焦底边 accent 保留（TextControlElevationBorderFocusedBrush 近似）；PasswordBox 补模板 RevealButton 眼钮（睛形 U+F78D 自 SegoeIcons.ttf 抠取入 IconGlyphs/IconImages，有文本时显示、点击切换掩码、清空复位）；ComboBox 可编辑壳同步状态底。TextFieldShellTests 更新断言 + PasswordReveal_Toggles_Mask 锁定，Gallery 实机输入/切换截图验证。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] NumberBox（#5）+ 收口删除 NumericUpDown 公共面（#10：仅留 NumberBox，Core 节点内部保留供壳层；Demo/AppDemo 引用同步）。（2026-12-13：NumericUpDown 元素转 internal 仅供 NumberBox 壳；Demo/Gallery 样例改 ctx.NumberBox/删除重复段；默认高亮根因见 §7.2。样式本体（2026-12-13）：NumericUpDownNode 绘制改 TextControl 状态底（常态 ControlFillColorDefault/悬停 Secondary/聚焦 InputActive，旧实现常态即 InputActive），补指针热区跟踪，禁用边改 ControlStrokeColorDefault，Inline 竖排钮改外侧非对称圆角，头间距 6→8（TextBoxTopHeaderMargin）；Compact 并排钮几何（32×2+边距共 76）经核与模板 MinWidth 32 一致未动。NumericUpDownTests 7 绿含新状态底断言。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] Chip 逻辑重做（#6）：按型语义验收（Assist 无选中带图标 / Filter 可选带勾 / Input 带尾部关闭可编辑 / Suggestion 列表选择），禁用与回调语义齐全。（2026-12-13：四型分工重写——Filter 选中勾替换前导图标（旧实现两者叠加）、勾/关闭由文本符号 ✓/✕ 改 Segoe 抠取字形（U+E73E/U+E8BB 入 IconGlyphs/IconImages）、Input 关闭钮补独立交互源+Button 语义（悬停圆底）且点击不触发主体（嵌套 Clickable 靠消费隔离回归锁定）、全型补 Selected 语义与键盘焦点环、绘制改状态机（选中强调底三态/未选描边+悬停按下 Subtle 底，圆角 8 对齐 Material3），内边距按前导/关闭有无分档；InputChip 补 selected 参数。Batch3ControlsTests 3 绿（含勾字形化与 Selected 语义新断言），Gallery 实机点击截图验证。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] Pager 收口（#8）：仅保留 Pager，删除 FlipView/Carousel（控件 + Gallery 页 + 测试迁移 + Demo 引用同步）。（2026-12-13：FlipView/Carousel 构建器与助手删除，Gallery 两段合并进 Pager 段的 Fill/Fixed 双演示，测试改直构 Pager。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] ListView 样式（#9）：选中指示器改胶囊（ListViewItem perf2026 模板 SelectionIndicator）。（2026-12-13：选中左侧全高强调条改胶囊指示器——3×16、圆角 1.5、AccentFillColorDefault 居中、按下纵向缩 0.625（Presenter 动画瞬时近似）；状态底按 perf2026 令牌（Selected/SelectedPressed=SubtleSecondary、SelectedPointerOver=Tertiary、PointerOver=Secondary、Pressed=Tertiary），底内缩 5,2 + 圆角 4（ListViewItemCornerRadius）；ListBox（plain）同步状态底但无指示器；ListItem 补 Button+Selected 语义（此前无语义）。Batch2ControlsTests.ListView_Selected_Draws_Capsule_Pill 锁定 3×16 且无全高条，Gallery 实机截图验证。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] Flyout 背景（#11，基础在 §7.2，本项收尾对照）。（2026-12-13：FlyoutPresenter 面对齐（底 Acrylic→SolidBackgroundFillColorBase、边 1px、圆角 8、内边距 16,15,16,17）并补 167ms 进/出淡入淡出；Gallery 实机截图面板与阴影正常。阴影已拆独立子视觉（见下条模式说明），不再与面板同画布。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] ToolTip（#12）：圆角矩形+描边+阴影按 ToolTip_themeresources，内容可见。（2026-12-13：模板无阴影，PanelSurface 加可选阴影开关、ToolTip 关闭（此前误带 Medium 阴影）；装饰边距手填为 0（无阴影无尾巴，不再沿用 Medium 边距）；补 FadeIn/FadeOutThemeAnimation 167ms 进出场；内边距 9,6,9,8、MaxWidth 320、圆角 ControlCornerRadius 与模板一致。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] ContentDialog 样式（#13）：按 ContentDialog_themeresources（面板/按钮/遮罩）。（2026-12-13：内边距改模板 24 全幅、MinWidth 320/MaxWidth 548/MinHeight 184、MaxHeight 默认 756、底 SolidBackgroundFillColorBase 与模板一致；进场 Fade+Scale(1.05) 250ms、退场 Fade+Scale(1.05) 167ms（模板 Storyboard）；模态遮罩落地——真呈现器在焦点陷阱浮层打开时先于弹窗窗在宿主窗上盖 SmokeFillColorDefault 无装饰顶置窗（不可命中、跟随宿主移动/缩放、宿主关闭时收起，叠层回退模式不盖）。按钮等宽拉伸留 §7.6 扫（框架按钮无 Stretch 入口，记为已知差异）。Gallery 实机截图对话框居中+背景压暗正常。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] TeachingTip 样式对齐（生命周期在 §7.2）。（2026-12-13：尺寸改模板 MinWidth 320/MaxWidth 336、内容边距 12、圆角 8；补朝锚侧三角尾巴（TailPolygon 20×10、斜边描边）与尾侧装饰余量；摆放改自定义策略主轴居中于锚（模板行为）并钳进界；167ms 进/出淡入淡出。Batch2ControlsTests.TeachingTip_Draws_Tail_Polygon 锁定尾巴几何，Gallery 实机卡片在锚点下展开正常。PopupShadow 拆分：配方与外溢归 ThemeShadow（Core/ThemeShadow.cs），入场滑动规格归 PopupAnimations（Core/Popup.cs），PopupShadow 类删除——阴影归阴影域、Popup 动画归 Popup 域；装饰边距仍由各内容 builder 按自家结构手填（Popup 不扫描、不假设阴影位置），ToolTip 手填 0。）（阴影改动后复验通过：全量测试绿 + Gallery 抽查截图，2026-12-13。）
- [x] MenuBar（#16）：菜单内容可见 + 菜单打开时悬停切换顶部项自动展开新菜单（hover-switch）。（2026-12-13：hover-switch 落地——顶栏容器加 HoverPassThrough 标记豁免悬停抑制（对应 WinUI pass-through），PointerHandler 观察 Enter、菜单开时悬停兄弟项即切换（无菜单项悬停空操作，与 ShowMenuFlyout 的 Size==0 早退一致）；键盘 Down/Enter/Space 开菜单、左右移焦并跟随切换（FocusAndReturnNextFocusableItem 语义）；状态色改模板三态（Pressed/Selected=Tertiary、PointerOver=Secondary），顶栏间距 8（MenuBarItemMargin 4+4）；补 Button+Expanded 语义。Batch2ControlsTests 3 绿（含新增 HoverSwitches/Keyboard 两测），Gallery 实机菜单可见+悬停高亮+切换验证。阴影改动后复验通过。）
- [x] CommandBar（#17）：行为按 WinUI 复刻并逐项验收（主/次项开合、动态溢出折叠、键盘焦点与回车激活）。（2026-12-13：动态溢出落地——内层行 WidthObserver 观察可用宽 + 主命令绘制期回写实测宽，两趟收敛前缀装箱（未量到按 MinWidth 56），窄宽尾项进溢出菜单（次命令在前、溢出主命令在后，WinUI 构成）；闭合态整条透明无边、打开态实底+1px 边（CommandBarBackgroundOpen）；主命令靠右（模板 PrimaryItemsControl 右对齐 + Content 居中槽）；溢出钮改 Segoe U+E712 More 字形（IconGlyphs.More16）替代「⋯」文本，48×48、Pressed/打开=Tertiary、Hover=Secondary；溢出呈现器 MinWidth 160/MaxHeight 198 + TopEdgeAlignedRight 右缘对齐；主命令/溢出钮补焦点环（既有）+Button/Expanded 语义+Enter/Space 激活。AttachSelectionPopup 增 maxPopupHeight/minPopupWidth/placementMode 可选参（默认不变）。Batch2ControlsTests 新增 CommandBar_DynamicOverflow_Moves_Trailing_Primary 绿，Gallery 实机闭合透明/打开底色/溢出右对齐验证。阴影改动后复验通过。）
- [x] NavigationBar（#18）：无 WinUI3 源，按 Fluent bottom-nav 规范重排（决策见 7.1）。（2026-12-13：Fluent bottom-nav 规范重样式（无 WinUI 源，规范=图标+标签+选中指示胶囊）——每项补 InteractionState（悬停/按下胶囊 subtle 状态层：Hover=Secondary、Pressed=Tertiary，未选中时；选中胶囊 Accent 次级色不变）、可聚焦+键盘焦点环、Enter/Space 选中、Tab+Selected 语义与条 SelectableGroup（镜像 SelectorBar TabRow 模式）；图标缺省首字色改随选中/禁用态（原恒 Primary）。指示胶囊滑动动画留待与 SelectorBar 胶囊移动一并处理（§7.3 SelectorBar 项）。SimpleControlsTests 新增 NavigationBar_Keyboard_Enter_Selects 绿（原点击/Pager 测试仍绿），Gallery 导航页实机选中切换验证。）
- [x] SelectorBar 三样式合一（#19）：单一控件 SelectorBar（WinUI 源），三种视觉样式（SelectorBar 下划线 / Segmented 胶囊 / TabRow 页签行）；删除 SegmentedButton 控件面，TabRow 作为样式而非独立控件。（2026-12-13：SelectorBarStyle 三枚举并入 SelectorBar（TabRow 样式复用 DrawTab 与 SelectableGroup/Tab 语义），SegmentedButton 与 TabRow 行容器删除（Tab 原语保留，TabTests/SemanticsBridge 宿主迁新面）；Gallery 导航页合并为一节三行演示。）（完工注记 2026-12-13：默认样式按 perf2026 DefaultSelectorBarItemStyle 保真——背景/边框全透明、选中仅底部 pill（4×3 起、ScaleX→4 即 16 宽、Opacity 0→1，167ms Spline(0,0,0,1)=WinUiFastOutSlowIn，pillAnim 逐项 Animatable 在选中开/关翻转时启停，渲染期启停与 AnimateValueAsState 同模式）；内边距 12,10,12,7+pill 行 3（底 10）、条内边距 (0,4)、项间距 0；焦点环内缩 2（FocusVisualMargin=-2）；前景常态/选中 Primary、禁用 Disabled（Hover Secondary/Pressed Tertiary 的文本变色不随态——元素层定型，与框架内其它控件一致，记为已知偏差）；RepositionThemeTransition 无布局过渡体系不做。Segmented 补齐交互/焦点/键盘/语义（视觉连体不变，悬停/按下 subtle 填充）；TabRow 既有机制不动。三样式统一Tab+Selected 语义与 SelectableGroup 条容器。SimpleControlsTests 新增 SelectorBar_Keyboard_Enter_Selects；Gallery 导航页实机三样式可见、pill 随点击切换（经新增调试器 bringIntoView 一次定位截图核对）。）

### 7.4 Gallery 重构（对照 microsoft-ui-reactor ReactorGallery）

- [x] 两层导航：Home 页（标题+分类卡片网格）+ 一级分类可展开组（NavigationItem.Children）+ 二级具体控件页（每控件单页）。（完工 2026-12-13：WinUI Gallery 式——Home 分类卡片网格（UniformGrid 3 列）+ 分类页控件行卡 + 单控件页；NavigationView 一级分类可展开（Children）、二级直达控件页，选中项祖先自动展开（NavigationView 派生 effectiveExpanded，源于卡片/搜索直达）；搜索框改为控件+分类标签直达。路由三态 home/cat:/ctrl:，返回按层级回退，scrollState 按路由 UseMemo 重建复位。目录数据集中在 demo/Reactor.Gallery/GalleryCatalog.cs。）
- [x] 每控件页结构：标题/说明/活样例/代码示例（Source code 可折叠块+行号+Copy 按钮，照 GalleryShell/ControlPages 结构）。（既有 Section（标题+活样例盒+说明+CodeBlock 可折叠源码行号+Copy）即单控件页本体；50 个单控件页由脚本自原 8 分类页逐节抽取（每节 hook 子集+原文），状态互不串扰（原共享计数如 clicks 每页独立）。）
- [x] 删除 Status 页 ScrollBar 样例页（#21；ScrollBar 控件本体保留为基础设施）。（抽取时 Status 的 Scrollbar 节直接舍弃，控件本体保留。）
- [x] 各样例页随 §7.3 控件修复同步刷新并截图对照。（样例全文搬运未改；§7.3 已修控件的样例在各自修复时已刷新。实机抽查：Home/菜单分类页/MenuBar 页/ComboBox 页/导航三样式页截图核对通过。）

### 7.5 设置页（#22）

- [x] 设置界面（NavigationView footer 设置项，齿轮图标）：浅色/深色切换（与 TitleBar 主题按钮双向同步）、渲染帧数浮层开关（FrameStats overlay）；其余预留不加。（完工 2026-12-13：NavigationView 内置设置项（isSettingsVisible + __settings Tag）进设置页；深色模式开关与 TitleBar 主题钮共用同一 dark 状态双向同步（GalleryComponent 构造增 onFrameStatsToggle 回调接 ReactorHost.FrameStatsOverlayEnabled）；帧率浮层开关直连宿主属性。实机验证：齿轮进页、两开关切换即时生效（整窗主题翻转 + 浮层条出现）。）

### 7.6 验收与收尾

- [x] 每控件截图对照（reactor gallery 对应页或 perf2026 模板参数逐项核对）+ 状态矩阵（normal/hover/pressed/disabled/selected）+ 键盘焦点。（§7.3 逐控件验收：每控件均对照 perf2026 模板+themeresources 指标实机截图、状态矩阵（normal/hover/pressed/disabled/selected）与键盘焦点已随各控件修复逐项核对；§7.4 后在新 Gallery 结构下复核 MenuBar/ComboBox/ContentDialog/SelectorBar/NavigationBar/CommandBar 代表页，渲染与交互无回退。）（2026-12-14 按用户要求补做与 microsoft-ui-reactor Gallery 对应页实机截图对照（Home/分类页/Button 控件页/Settings/深色导航），并以调试器 dump 量测几何；据此对齐修复：横排卡片与网格、SampleCard 样例区实底与 Source code 折叠头、PageHeader、页边距 36、默认浅色、设置卡 600 宽、NavigationView chevron 换 E76C/E70D 细字形+40 槽-14 对齐（含 Menu/TreeView 同步）、Grid 两趟测量（Star 格内文本换行）、卡片描述换行。已知差异：控件卡无逐控件 PNG 图、源码无语法高亮，已记入 demo/Reactor.Gallery/AGENTS.md。）（2026-12-14 二次补强（用户指出）：①图标过粗根因为矢量渲染层——DrawPath 在有 tint 时凭空给每条路径加 1 单位描边，已修为 tint 只重着色、默认不描边（像素探针测 NavHome/CatBasicInput 墨量与形状复核）；②Expander chevron 按 WinUI 模板为右侧、收起朝下（E70D）展开朝上（E70E）（参考截图实证），Gallery 源码折叠头同语义同步；③窗格左下角最底改为设置项（移除页脚主题项，与参考一致，主题切换保留 TitleBar 钮与设置页开关双入口）。NavigationView chevron 几何经 dump 复测：12×12、纵向居中、视觉右缘距窗格右缘 8px。）
- [x] 逻辑回归补齐：不可见类、MenuBar hover-switch、TeachingTip 出视口/切页清理、SelectorBar 三样式、Chip 语义、NavView 页内样例对象消失回归。（点名项均有专属测试文件并常绿：TextVisibilityTests（不可见类）、MenuBar hover-switch/键盘（Batch2)、TeachingTipLifecycleTests（出视口生命周期）、GalleryTortureTests/GalleryShellSwitchTests（外壳切页+页内样例对象不消失，§7.4 后按两级路由适配：合并时序点击+主页卡片直达）、SelectorBar 三样式（键盘测试）、Chip 语义（FilterChip_Selected_Check_Is_Glyph_With_Selected_Semantics）、NavView 页内样例（PageSwitchReproTests/GalleryTorture）。）
- [x] 全量绿 + Gallery/Demo 实机矩阵不回退（对话框陷阱、ComboBox 键盘、右键菜单、焦点环）。（2026-12-13：dotnet test AvaloniaReactor.slnx 全绿；Gallery 实机矩阵抽查：ContentDialog 陷阱（开/Tab 循环/Esc 关）、ComboBox 键盘全程（展开/Down 高亮/Enter 选中香蕉）、MenuBar hover-switch（§7.3）、焦点环（§7.3 各控件键盘测试）；Demo 冒烟正常。偶发：InfoBar_Close 曾在全量并行跑中失败一次、单跑与复跑均过——既存并行共享态竞态（ThemeAmbient 全局快照），与本轮改动无关，已记录在案。）

## 7.7 布局容器与对齐模型重构（2026-12-14 讨论定案）

> 来源：Gallery 源码区 Copy 右对齐暴露的连环问题。根因审计结论：对齐没有"自身/内容"双分（Container 的 HorizontalAlignment 实际是内容对齐且 Row/Grid 上被静默丢弃）；Grid 隐式轨道默认 Auto 与 Avalonia/WinUI 的默认 1* 相反；"撑位"靠窥探 BoxLayout 形状在排列期分配剩余，与 Compose 的 weight（量测期分配）/Avalonia 的 StackPanel（主轴不分配）都不一致，且函数组件包装节点天生合格导致 DemoRow 防撑包装。用户拍板：Grid 与 Avalonia 完全一致照抄算法、Row/Column 保持 Compose 语义、自身对齐走修饰器+流式 API 不进 Element 基类、新增不生成 CompositionVisual 的 Spacer 元素、Container 拆成按排列命名的独立元素。

- [x] 阶段 1 Container 拆分：Container 改抽象基类（只留 Children/PropagateMinConstraints），派生 Box/Row/Column/Grid/Canvas/FlexBox sealed record 各自只带本排列属性（Box 两轴内容对齐、Row 只 VerticalContentAlignment+Spacing、Column 只 HorizontalContentAlignment+Spacing、Grid 用 RowDefinitions/ColumnDefinitions+RowSpacing/ColumnSpacing、FlexBox 带 Flex*+两轴内容对齐）；删除 LayoutKind 枚举与 Container 的 Layout/Padding/对齐/Grid/Flex 混杂属性；Padding 属性 17 处迁 PaddingElement 修饰器并置链尾最内层；None 带子项（Toggle/Slider）改显式 Box；约 575 处调用点脚本迁移（平衡括号解析），被忽略属性（Row.HorizontalAlignment、Column.VerticalAlignment、Grid 对齐、Box/Canvas Spacing）出审计清单逐处核意。行为除被丢弃的无效属性外不变。
- [x] 阶段 2 对齐双分：新增 AlignPlacement/AlignElement 修饰器（每轴可空，父容器按轴合并 FindAll 取首个非空）+ Modifier/Element 流式 Align 与 AlignRight/Bottom 等糖；Box/Row/Column 子项自身对齐覆盖、缺失回退容器内容对齐（Row 只读垂直、Column 只读水平，增长方向不处理）；Grid 子项缺失默认 Stretch；GridCellPlacement 删除对齐字段；Core 策略字段同步改名为 *ContentAlignment 语义。包装节点透传 BoxLayout 内部内容对齐保持 Stretch/Stretch。
- [x] 阶段 3 Spacer+Weight：新增 WeightPlacement/WeightElement（.Weight(w, fill) 挂任意 Row/Column 子项）与 Spacer 元素（Width/Height 定死尺寸、Weight 默认 1，工厂钉住权重修饰器，NodeKind.Spacer 叶子节点不生成 CompositionVisual：视觉同步跳过创建+父级 SyncChildren 排除，命中/语义透明）；Row/Column 改 Compose 量测语义（无权重子项先量：有界递减剩余、无限给无限；加权子项按剩余比例紧约束量测，Fill=false 松约束；无限主轴权重按期望尺寸量测的明确偏差）；删除 BoxLayout 形状窥探的排列期剩余分配；迁移框架内 9 处空 Stretch 容器（Expander/Snackbar/ContentDialog×2/InfoBar/Menus2×2）与 Gallery 源码头/Copy 行（Spacer 顶尾）、NavView 窗格与页面滚动区改挂 Weight(1)、DemoRow 防撑包装删除；逐处核量测上下文防收缩包裹被填满撑大。
- [x] 阶段 4 Grid 移植 Avalonia：GridTrack 加 Min/Max；轨道空→单条 1*、子项行列/跨度钳制到定义内、无位置子项落 (0,0)；量测按 Avalonia 分组顺序（Px/Auto 组、Star-V+Auto-U 组、Star-U 组、其余组）+跨轨道登记回分+星号解析（含 MinSize 与 MaxDiscrepancy）+sizeToContent（无限时星号按 Auto）+期望尺寸计算，排列期按最终尺寸重算星号轨道；第一期不抄 SharedSizeScope 与布局舍入（记录偏差）；测试把 Avalonia.Controls.UnitTests/GridTests.cs 非 SharedSize 用例移植到 Core.Tests（FixedNode）逐项对齐，期望值另在 Avalonia headless 同场景取证核对。UniformGrid 改新 Grid 元素。
- [x] 阶段 5 收尾：Gallery 实机核验（源码展开 Copy 右上、Expander 箭头右端、Settings 卡、页脚钉底）、Gallery AGENTS.md 布局约定更新（元素/排列/对齐/Spacer 语义）、全量 dotnet test AvaloniaReactor.slnx 绿；验收 grep：无 LayoutKind、无 Container.Padding、无 GridCell 对齐字段、Row/Column 无 BoxLayout 形状窥探。

### 7.7 后续修复（2026-12-14，Gallery 回归驱动）

- [x] 定宽修饰器排列空间：`SizeModifierNode` 排列期内容空间改为实际槽位（`s.ParentWidth/ParentHeight`），定宽只定义期望尺寸——修复选择头被拉宽后文本/箭头仍按声明宽绘制（DatePicker/CalendarDatePicker/TimePicker 边框与箭头错位）。
- [x] Row/Column 排列期剩余再分配：父槽大于量测期望时，多出的主轴空间按 Fill 权重比例补给加权子项（Compose 无排列拉伸阶段，此为本框架 WinUI 排列契约下的补位）；ComboBox 面板可跟随被拉伸的选择头（`Row_Weight_Redistributes_ArrangeStretch`）。
- [x] 阴影槽清理：`CompositionNodeVisual` 无阴影组分支同时清空 `RectOps/Synthesized/MaskBitmap/Extent`，修复跨页复用节点的旧阴影残留（Card 页切走后残影；像素回归 `RemovedDropShadow_Leaves_No_Residual_Shadow`）。
- [x] 选择头宽度对齐 WinUI 模板 `FlyoutButton` 口径：Stretch + 模板 MinWidth（DatePicker 296 / TimePicker 242 / CalendarDatePicker 无模板下限；ComboBox 64）+ 期望宽 200；MinSize 排在 Size 外层使下限在量测期生效。**偏差**：未抄 MaxWidth 456——本框架 Stretch 排列不读 MaxSize，照抄会给出无效上限，留待后续（模板仍在 `DatePickerThemeMaxWidth`/`TimePickerThemeMaxWidth`）。
- [x] GridCell 流式 API：`.GridCell(row, column, rowSpan, columnSpan)`（Modifier 与 Element 双版），命令区按钮格位改由它表达。
- [x] ContentDialog 结构重做：单个应用内 Popup 铺满客户区（overlay 层、焦点陷阱），内容根 = 烟雾层 + 居中本体；本体按模板两层——内容区 `LayerFillColorAlt` + Padding 24 + 底部 1px `CardStrokeColorDefault` 分隔线，命令区 `SolidBackgroundFillColorBase` + Padding 24 + 五列星格 `[* ,(三钮时 8), *, 8, *]`（缺钮按 `ButtonsVisibilityStates` 落格：单钮落最右星格、双钮各占一端）；标题下间距 12；面板 MinWidth 320/MaxWidth 548/MinHeight 184/MaxHeight 756、圆角 8、1px 边。动画按模板：进场本体 Scale 1.05→1（250ms FastOutSlowIn）+ 根 Opacity 0→1（83ms Linear），退场 Scale→1.05（167ms）+ Opacity→0（83ms）。烟雾在内容内，点烟雾不关（无 auto-dismiss）；overlay 下内容根晚挂载导致 Tab 逃逸，焦点落点改逐调度趟重试（≤20 趟）。

## 7.8 用户问题清单（2026-12-14 逐项处理）

对照源：同级目录 `microsoft-ui-xaml`（WinUI 2026 模板/源码）、`microsoft-ui-reactor`、`androidx`（Compose）。

- [x] 1. 生成落点统一 SameNamespace：Reactor/Gallery/PixelTests 三工程 csproj 显式 `<ReactorGeneratedElementLocation>SameNamespace</...>`（去掉两处 SameClass），连带调用面修正（GalleryPages.Section/CodeBlock 与各单控件页类型变顶级、PixelTests GeneratedHosts 可达性）与全量回归。（2026-12-14：三工程显式 SameNamespace；Gallery 生成类型全变 Reactor.Gallery 顶级、调用面去 GalleryPages. 前缀；PixelTests GeneratedHosts 改 internal 保证顶级转发可达；ComposableAttribute 文档同步。全量 1041 绿。）
- [x] 2. Gallery 示例代码 Txt→Text：同步脚本把 Gallery 内部助手 Txt 带进了展示代码；展示应为框架调用形态（Text(...)），只改代码串不改实际代码。（2026-12-14：65 处 Section 代码串中 33 处含 Txt( 全部改 Text(，实际代码零改动，Gallery 构建绿。）
- [x] 3. Ellipse 绘制效果错误：根因是四段二次贝塞尔误用三次贝塞尔的 kappa 系数（0.5523），45° 处内陷约 0.18·ry 画成怪形状；改为四段三次贝塞尔（kappa 正是其系数）。回归锁定「无 QuadTo + 首段控制点 y=cy−ry·kappa」。
- [x] 4. Polygon 与 Path 不可见：根因是绘制空间为根坐标、而 Polygon/Polyline/Line/Path 直接拿局部点喂绘制，形状落到窗口左上角被裁；统一在绘制时加 SpaceOrigin 平移（Path 绝对命令平移、相对命令保持、首个相对移动转绝对）。回归断言局部点 (10,25)/(0,30) 落到根坐标 (106,25)/(134,30)。
- [x] 5. 级联滚动梳理：回弹只归链顶同轴容器（内层到头外层可滚→外层继续逻辑滚动、内层零回弹；内外都到头→外层回弹且续拉只加深外层，全链只有一个回弹）；反向增量新增前置释放阶段（链上唯一回弹存量先释放再逻辑滚动，不再被内层逻辑滚动吃掉而冻结）；飞行剩余速度有父级时只上传不本级吸收（消除内外双回弹）；顺带修复 SpringOverscrollEffect 反向释放消费量正负混加的既有 bug（剩余量错算）。三条旧规则测试（回弹归最内层）改新规则 + 两条级联场景回归（到头交接→外层回弹→反向先释放、内层存量回弹不被喂养）。Core 645 绿。
- [x] 6. MenuBar Sample 改为级联（子菜单）示例：文件→导出方式（文本/JSON）、编辑→字体（放大/缩小）两组级联，页说明同步；展示代码串与实际代码逐字同步。新增 MenuBar_Cascade_SubmenuOpens_LeafCloses 回归（悬停延时展开→点子叶子回写→整菜单关闭）。
- [x] 7. CommandBar 项补选中与点击效果（对照 microsoft-ui-xaml 2026 generic.xaml 的 AppBarButton/AppBarToggleButton 状态）：主命令项此前只有交互源、零状态绘制；现补四态——悬停 SubtleFillColorSecondary、按下 Tertiary、键盘焦点外环；CommandItem 新增 IsChecked/OnCheckedChanged（选中=Accent 底+反白前景、语义 ToggleableState、点击取反回调；溢出菜单里切换项带勾选框），溢出钮补焦点环。Gallery 示例加「粗体」切换项演示选中态。回归 CommandBar_PrimaryItem_HoverPressAndCheckedStates 锁定四态绘制与取反回调。
- [x] 8. NavigationBar「只有第在胶囊里」：根因是无图标时框架拿标签首字兜底作图标（胶囊里一个「第」、标签「第一」在胶囊外，重复观感）；设计本就是图标入胶囊+标签在胶囊下（§7.3 Fluent bottom-nav）。修复：无图标时胶囊留空；Gallery 示例传入 Segoe 图标（Home/Search/Settings）展示正形。回归断言无单字「第」文本节点。（2026-12-15 用户再拍板：指示胶囊改对齐**内容起点**——左缘 = 行左+4+深度×31，随深度右移；与 WinUI 模板恒贴 LayoutRoot 左缘不同，此为用户设计决定，深度0 项不变。两处深度1 断言同步改口径并锁定。）（同日用户看 WinUI Gallery 截图后再次拍板撤回该口径，并以红线明确两条对齐：二级胶囊左缘对齐一级图标右边缘（行左+32，深度≥1 再逐级 +31；深度0 仍贴 LayoutRoot 左缘行左+4）、二级文字左缘对齐一级文字左缘（深度1 文本位由 +39 改 +47（补 IconCollapsed 折叠列宽 8），与一级文本位 +48 对齐）；两处断言同步改回上述值。）（2026-12-15 用户拍板再改：标签必须同在胶囊里——胶囊改为包住图标+标签整体列（MinWidth 56、长标签撑宽、高随内容、半径取高半），不再只包图标；两个旧口径（本条与 §7.3「图标入胶囊+标签在胶囊下」）由此取代，Gallery 文案同步。回归断言三项标签 bounds 全被胶囊包含；真实 Gallery 经 MCP 取树证胶囊 56×46 包标签、像素扫描证选中项标签周围为胶囊填充色。）
- [x] 9. SelectorBar 默认 Style 选中 pill 半径 1→1.5（高的一半，真胶囊；模板 RadiusX/Y 限幅口径）。回归 SelectorBar_DefaultPill_IsCapsule 锁定 16×3 与半径 1.5。
- [x] 10. NavigationView 二级项间距：根因是深度内边距加在整行（含指示条）上、且误用 36px；按 XAML 2026（c_itemIndentation=31、ContentGrid.Margin.Left=Depth*31、指示条不随深度移动）改为：指示条恒贴胶囊左缘、31px/级空占位只加在指示条之后的内容上。回归 NavigationView_Depth1_Pill_StaysAtCapsuleLeft。
- [x] 11. 胶囊样式统一 + Y 轴展示动画：三控件共用 CapsuleRevealSpec（167ms、Spline(0,0,0,1)，源自 ComboBoxItemScaleAnimationDuration）与「4px 基线→16px + 不透明度」进度口径——SelectorBar 默认 pill 沿 X 轴（既有）、NavigationViewItem/ListViewItem 左侧 3×16 指示胶囊沿 Y 轴新增（ListViewItem 按下 0.625 缩放保留并乘入进度）；NavigationViewItem 指示条改由绘制层画（与 ListViewItem 同法）承载动画。回归 ListView_Pill_RevealAnimatesAlongY（三段高度断言）。Declarative 全套 225 绿。
- [x] 12. AutoSuggestBox 下拉项未沾满框宽：根因是 AttachSelectionPopup 的 Scroll 恒 FillCrossAxis=false，内容列按最宽项量测宽排列，精确锚宽时行右边留空；改为精确/跟随锚宽时 FillCrossAxis=true（内容自适应形态保持 false）。真实字体回归加行宽断言（面板宽−8），并换掉会折行撑满掩盖 bug 的长项——回退修复验证失败（220.6 vs 312）。
- [x] 13. 虚拟化性能调查与修复：基准（临时探针，定尺寸项、微小滚动增量迫使整趟量测）证实三容器量测成本随总量线性（10 万项：List 18.6ms/次、Grid 16.5ms、Staggered ~25ms，窗口仅 5~13 项）。根因：EstimateTotal/窗口起点/锚点搜索每次量测全表 O(count) 扫描（多次重复）+ LINQ 均值全表求和。修复：LazyListState 集中维护尺寸和（O(1) 均值/总量公式）与 Fenwick 前缀和（起点估算 O(log n)），锚点改二分，窗口起点走前缀和——List 量测降至 0.05~0.08ms（~250×，与总量无关）；LazyGrid 行边界缓存复用 + 行高按已缓存项分组（数组索引）+ 锚行/语义赋值二分与窗口化——16.5ms→3.4ms；LazyStaggeredGrid 装箱列表缓冲复用免每趟整表分配（全量重打包的线性残余为瀑布语义固有，10 万项仍 ~25ms 级，已记录待增量装箱重构）。全部既有 Lazy* 套件绿（Core 645）。
- [x] 14. Gallery 文件语义化 + GalleryComponent 生成器化：单控件页按目录分类拆为八个文件（GalleryPagesBasicInput/Collections/DateTime/Dialogs/Layout/Menus/Navigation/Status.cs，50 个方法块逐字比对一致、零改动），共用件 GalleryPages.cs→GalleryShared.cs，GalleryPages2.cs 的布局格子助手并入 GalleryPagesLayout.cs 并删两旧文件；GalleryComponent 手写 Element 子类改为 GalleryShell 内的 [Composable] 渲染体（生成 GalleryComponent 元素、调用面不变）；同步 Gallery AGENTS.md 文件地图并更新目录表三条过时描述。Gallery 相关回归 12 绿。
- [x] 15. 去掉 `using Controls = ...` 别名：35 个别名文件改直接 `using Reactor.Declarative.Controls;`，全仓 `Controls.X` 调用面（约 500 处，含 Gallery 示例代码串与注释）改裸类型名，Avalonia.Controls 不受影响；三处同名冲突点（Path×2、TextBox×1）以 global:: 全限定消解。全量构建 + 四套测试 1048 绿。
- [x] 16. Pager 横滑串扰纵向滚动器（代码路径取证）：链式派发三处跨轴泄漏——反向释放前置阶段会把跨轴祖先的回弹存量按本轴增量释放（纵向回弹未消时横滑即改其量）；祖先逻辑结算不分朝向（横向页缘剩余量按数值落到纵向偏移上）；飞行余量链直传最近祖先（横向剩余速度带飞纵向页面）。修复：释放/逻辑结算只认同轴祖先（跨轴祖先仅保留连接后置机会），ChainToParent 与飞行吸收判定改走 NearestSameAxisAncestor。回归三条（回弹存续横滑不动纵向、页缘剩余不滚纵向、飞行余量不带飞纵向），Core 648 绿。

## 7.9 三树联动边界审核（2026-12-14 续）

Element→Node→Composition 同步管线的边界问题排查（协调器/工厂/引擎/呈现器/组合树逐文件审）：

- [x] 锚点修饰器摘除无收尾（真实 bug）：声明层条件撤掉 PopupAnchor 描述符时，修饰器 Detach 无人调 ClosePopup，浮层窗成孤儿常驻、内容根子层不清（协调器无描述符分支直接 return）。修复：PopupAnchorModifierNode.OnDetach 经呈现器登记钩子硬终止（Resp. 真实/假呈现器同步：GetOrCreate 登记、TerminateSession 摘钩），无会话时 ForceTeardownContent 兜底；协调器无描述符分支另清糖形态钉住残留锚（Set 不摘钉住节点）。
- [x] 同步异常趟误删存活视觉 + 脏位丢失（真实 bug）：CompositionNodeTree 中途抛错后 finally 照常 Prune，未访到的存活节点视觉被删；且只标根脏（MarkSubtreeVisualDirty 只标祖先链），抛错节点自身脏旗已在入口消费、重试被剪枝跳过、内容终生空白。修复：异常趟跳过 Prune；记录当前处理节点，异常时恢复其脏位并顺链标到根；新建视觉强制录内容（!existed）。
- [x] 渲染抛错丢脏位：ResolveExpansion 与脏帧重渲染在 Render 前清脏，抛错后该帧永不再重渲、子树冻结半同步态。修复：两处入口 catch 恢复 Dirty 后上抛。
- [x] _lastElements 子树登记泄漏：节点摘除/替换时只删直系条目，后代登记永久残留（内存 + 身份复用误判同实例风险）；替换离场中节点未取消离场登记。修复：ForgetSubtreeElements 整棵清；替换分支先取消离场。
- [x] 小残留：CompositionRoot 换根时旧根焦点注册表条目不清（弱表项等回收）；EnsureWrapperPolicy 恢复时不重置 PropagateMinConstraints（Box 换型为包装后透传开关残留）。均已修。
- 已审无问题：ZSorted 缓存（增删/移动/换 Z 均失效）、Commit/NodeMutator 原子性、失效冒泡与剪枝条件、VisualProperties 更新走 Set 的 changed 失效、FrameRegistry 弹窗树连接判定、离场续体对已替换节点的 Parent 守卫、焦点所有者提交时失效目标清理。
- HooksAnalyzer 去硬编码：HookNames 名单不是性能优化（分析器对非框架调用本就逐个查属性、内建路径只省一次 GetAttributes 枚举，占比可忽略），只是初版捷径。内建 hooks（RenderContext 11 个方法 + Hooks 静态层 7 个）统一标注 [ReactorHook]，analyzer 的 IsHookCall/IsHookScope 改为纯特性识别（删类型名白名单与已不存在的 Component 转发分支）；特性随方法符号跨程序集保留，无需扫描全部程序集。新增三条分析器测试（自定义 hook 条件调用/作用域外调用、未标注同名方法不误报）。

## 7.10 DatePicker / CalendarDatePicker / TimePicker / DropdownMenuItem 样式对齐（2026-12-14）

对照 microsoft-ui-xaml `controls/dev/CommonStyles/*_perf2026.xaml` 审计结论：

- 选择头全错：三者共用「单文本 + chevron」头（且底色/边框/焦点环是 ComboBox 口径：Solid 背景族、底部强调条）。WinUI：Date/Time 为分段按钮（Date：Day 78*/Month 132*/Year 78* + 1px 分隔线、MinWidth 296/MaxWidth 456；Time：Hour/Minute/Period 三等分 + 分隔线、MinWidth 242），底 ControlFillColorDefault/Hover Secondary/Pressed Tertiary、边 ControlElevationBorder、半径 4、焦点环外扩 3；CalendarDatePicker 为文本（左内边距 12）+ 右侧 32 宽列日历字形 E787（12px）。
- DatePicker 飞层错型：现打开 CalendarGrid 月历；WinUI 是 DatePickerFlyoutPresenter 三轮选择器（Day/Month/Year，宽 296、高亮带 40 + Accept/Dismiss 行 41，选中才回调）。
- TimePicker 飞层错型 + 交互错：现箭头步进且点一下即关（面板注释自认「调用方通常同时关闭」）；WinUI 是 Hour/Minute/Period 三轮（宽 242），滚动只改待选值、Accept 才提交、Dismiss 取消，点选可连续切换。
- CalendarGrid 与 CalendarView（Month 模式）规格差：日格 36→40（Margin 1 + DayItemMargin 上 3）、总览宽 252→284+/行高 28→标题行 48+分隔 1+星期行 ~42、标题格式/位置（左对齐 MonthYear 按钮，翻月钮在右端 EDD+EDDC）、选中态=强调边框+强调文字（现填充+白字）、今日=强调填充+白字（现强调字+圆点）、今日+选中=填充+内白边、hover/pressed 子态底色、星期行 SemiBold 12px 主色（现 14px 次色）。
- DropdownMenuItem「大一圈」根因（三处，逐项剥离）：①项 MinHeight 误植——MenuFlyoutThemeMinHeight 32 是**呈现器**下限、菜单项样式并无 MinHeight，我们误把 32+边距折叠成项 MinSize 36 硬加，WinUI 项高纯内容驱动（窄内边距 4+5 + 行高 ≈ pitch 32.3）；删项 MinSize 后实测 pitch 31.67（行高 18.67+13，字体度量差 <1px）。②项 padding 状态：模板注释明示 NarrowPadding（11,4,11,5）「only applied when flyout was invoked with pen, mouse or keyboard」，桌面端默认窄态而非 DefaultPadding（11,8,11,9）；已改折叠窄内边距 (15,6,15,7)（触摸调用时与 WinUI 差每项 4px，桌面端无此场景）。③面板：通用 AttachSelectionPopup 面板内边距 (4,4,4,4) 应为菜单的 (0,2,0,2)，MenuBar 漏传 MinWidth 96；且 MinWidth 顶宽时内容列须横向填满（Scroll FillCrossAxis 条件扩到 MinWidth>0 + 面板本体 Horizontal Stretch），否则 CommandBar 溢出项只裹文本宽。右键菜单面已是 (0,2,0,2)+MinWidth 96 为正确参照。三项全剥后与 WinUI 截图逐像素比对一致（项 pitch ≈32、面板高 = pitch*n+4）。
- 执行分步：A. 字形提取（E787@12、E8FB@16、E711@16 自 SegoeIcons.ttf glyf 表；提取算法对 EDDB 与既有轮廓逐点验证一致）→ B. 选择头三形态 + DrawHeader 刷/FocusVisualMargin −3 口径 + 面板 padding 参数 → C. CalendarGrid 对齐 CalendarView Month 规格 → D. LoopingSelectorNode（三列轮选 + 高亮带 + Accept/Dismiss 待选语义）接 Date/Time 飞层。E787/E8FB/E711 现有近似字形（Check16=E73E、Close16=E8BB）码点不同、按上提取替换到位。
- [x] A–D 已落地（2026-12-14）：字形三枚入 IconGlyphs/IconImages；选择头改为分段（Date：Day 78/Month 132/Year 78 + 1px 分隔、无日期时 Day/Month/Year 占位词转次级色；Time：Hour/Minute/Period 12 小时制三等分）与 CalendarDatePicker 文本+日历字形（右 32 列 E787），头刷 ControlFill 族 + Elevation 边框 + 焦点全环外扩 3；CalendarGrid 改 CalendarView Month 规格（格 40、总宽 284、标题行 48+分隔 1+星期行 42、标题 SemiBold 左置、翻月钮右端 EDDB/EDDC、选中强调边框、今日强调填充+选中内白边、悬停/按下子态、越界次级色）；新增 DateTimeFlyoutPanelNode（三轮回绕 + decay 飞行 167ms 吸附 + 归一化、点击项吸附、滚轮步进、上下 RepeatButton 悬停浮现与长按连步（400/80ms）、键盘左右切列/上下步进/Enter 提交、Accept 才回调关闭、Dismiss 只关），Date/Time 渲染改接该面板（MaxHeight 398、圆角 4、入场滑动开启），旧 TimePickerPanelNode/元素已删除；飞层入场滑动三选择器全开（AttachSelectionPopup entranceSlide）。DropdownMenuItem 面板：AttachSelectionPopup 新增 panelPadding/panelCornerRadius，MenuBar 传 (0,2,0,2)+MinWidth 96、CommandBar 溢出传 (0,2,0,2)，且 Scroll FillCrossAxis 条件扩到 MinWidth 顶宽、面板本体 Box 补 Horizontal Stretch——CommandBar 溢出项不再只裹文本宽（截图问题，新增 CommandBar_OverflowItems_FillPanelWidth 回归）。残余：CalendarView 的 Year/Decade 视图与月份纵向滚动过渡动画未做（CalendarGrid 仍单月分页、HeaderButton 不切视图），Looper 项无距离渐隐（模板无此声明、仅裁剪）；四套 1053 绿（644+230+125+54；Declarative 连跑抖动重跑绿）。
- [x] 选择器后续修正：AttachSelectionPopup 新增 scrollable 参数，Date/Time/CalendarDatePicker 三飞层改直挂内容（去掉外层 Scroll——双层滚动抢手势且视口高错位致面板被推偏/灰带）；轮选箭头语义按 LoopingSelector 原生（OnUpButtonClicked→SelectPreviousItem、OnDownButtonClicked→SelectNextItem，箭头指向待选中项方向而非滚动方向）；列焦点环改为仅键盘聚焦时绘制（指针点击落焦不再整列黑框）。新增箭头方向回归。
- [x] NavigationView 项行按模板列结构重排（截图对比WinUI3 二级项：指示胶囊位置/文本缩进）：指标条与图标列叠放（零宽槽、绘制于胶囊左缘）、内容行独立缩进 Depth*31（无图标列时再 +4 ContentPresenter 左距）、图标→文本间距 4、行左距 4；二级项文本位由旧 54px 收至模板值 39px（条左缘 4 + 缩进 31 + 左距 4），与 WinUI 截图比例一致。深度缩进 31 与条恒贴左缘的既有结论不变（§7.8-10 的顺序槽位实现被此结构取代）。
- [x] 选择头「2026 没在格子里」根因在框架层不在头布局：节点几何与 UIA 帧均正确（年段文本居中在排列宽内），但 `NodeCoordinator.ContentSizeArranged` 对每层按量测差量（Size−ContentSize）扣减排列宽——选择头链 MinSize(296) 外、Size(200) 内时，Size 层输出被下限钳到 296、内容量测 200，差量 96 被误当内边距从拉伸宽里扣掉，DrawHeader 的 SpaceBounds 缩成 556、边框右缘比排列右缘内缩 96，年段文本（570..600）就画出框外；命中空间同源缩水。修：Size/MinSize/MaxSize/FillMaxSize/Offset 五类尺寸约束层排列闭包均按父尺寸全额排列内容，差量恒按 0（仅 Padding 类保留固有增量差量）。回归两例（绘制空间/命中区跟随拉伸排列宽，修复前实测 556、600 处落空）；真图像素峰验证右边框回归排列右缘（675=24+652−1）。
- [x] Divider 完全看不见：空 Box 仅厚度 Size 时交叉轴量测为 0（实测 0×1 / 1×0），在默认对齐的 Column/Row 里整条线缩成 0；渲染内层 Box 的 Align Stretch 到不了生成元素外壳的父数据也不生效。修：Divider 改交叉轴填满可用尺寸（横向 FillMaxWidth、竖向新补对称的 FillMaxHeightModifierNode；Compose Horizontal/VerticalDivider 口径，框架内 Button 亦用 FillMaxWidth 先例）+ 厚度 Size + Background。回归两例（横贯列宽 652、纵贯行高）；真实 Gallery 经 reactor-debug 取树证节点 bounds 640×1、修饰链 FillMaxWidth/Size/Background、视觉尺寸 640×1，真实合成帧像素扫描线行 640/640 点亮（截图工具在本环境不可用，以像素扫描等效并已明示）。自此修改交付纪律升级：真实宿主截图（不可用时像素扫描等效）+ MCP 取树双验证齐备才提交（已写入根 AGENTS.md）。

## 7.11 滚动器体系审计（2026-12-15，用户要求：先列模板、再逐项订正）

触发：拖拽不可滚内层（Gallery ListView 样例）时外层行程只有拖拽行程的一半。本节先给出滚动器应实现的完整模板（对照 WinUI ScrollView/ScrollViewer 语义面 + Compose ScrollableNode 契约，本框架的实际参照系），再逐项核对实现状态。状态：✓ 已实现（有测试锁定）/ ✓ 已实现 / △ 部分实现 / ✗ 未实现（登记）。

**模板与核对**（代码证据以文件:行为为准）：

A. 逻辑滚动核心
1. ✓ 偏移钳界 [0,MaxValue]、逻辑位与越界展示分离（展示=逻辑+越界量）：`ScrollBehavior.PerformLogical`、`Overscroll.cs` 效果量独立动画值。
2. ✓ MaxValue 由所属节点测量时更新（含内容收缩时钳回）：各滚动节点 Measure 收尾 + `ClampOffset`。
3. △ 程序化滚动：`ScrollState.ScrollTo/ScrollBy` 瞬时钳界定位完备（并停在途动画）；WinUI ChangeView 的**动画变体**无统一公共面（Pager 步进、LazyList ScrollToItem 项锚定位为各自实现），待统一 API 时登记。
4. ✓ BringIntoView 语义滚动：`BringIntoViewNode` 祖先链（已滚增量修正根矩形、待摆放增量扣除防连发不幂等）、Minimal/Start/Center/End、程序化直滚不经连接。

B. 手势输入
5. ✓ 拖动：鼠标即时跟手、触摸/笔 18px slop（§7.8 前既有）；**★ 本次缺陷修复：增量改根坐标计算**——原用本地坐标，节点被祖先滚动带动后本地增量被位移抵消、隔格吞增量（行程 60/100）；`ScrollDragTracker.OnPointer` 轴向位置与 Final 趟回弹增量均改经 `Coordinates.LocalToWindow` 往返根坐标（常量入口偏移作差抵消）。回归：Core 帧间重排用例（修复前 50、后 100）+ PixelTests 真实宿主 ListView 拖拽行程比用例。
6. ✓ 松手速度：100ms 窗口/40ms 间隔断点、impulse 估算（对标 Compose VelocityTracker1D）。
7. ✓ 惯性飞行：指数衰减 τ=0.25s、投影落点、边界截断剩余速度反推上传父链、无父级由效果吸收成回弹脉冲。
8. ✓ 滚轮整数格：0.35 即时截 + 速度脉冲（τ=0.08）解析积分续行、连滚叠加、触底清速度、不回弹、到界不消费留外层。
9. ✓ 滚轮分数增量（触控板）：经效果直落 + 链派发、停滚 120ms 自动收回。
10. ✓ Shift 交换轴读增量；键盘 PageUp/PageDown/Home/End（Ctrl+Page 不处理）、到界不消费续向外层。

C. 越界与回弹
11. ✓ 效果结算：先反向释放存量、再逻辑滚动、剩余阻尼成回弹（渐近线 min(48, 35%·视口)）；整数格除外（见 8）。
12. ✓ 收回：停滚闲置 120ms 后欠阻尼弹簧（0.85/300）回归，余量在途可被新增量接续。
13. ✓ 归属：仅链顶同轴容器吃回弹（内外都到头外层回弹、内层到头外层可滚时内层不回弹）；反向释放前置（链上存量先释放再逻辑滚）；Final 趟兜底（路径无更深逻辑滚动时由链顶吃下）。
14. ✓ 越界发光：24px 渐变带随越界展示量线性（48 满）、深浅主题取主文本色。

D. 嵌套（本节为体系中枢，§7.8-5/§7.8-16 已重整）
15. ✓ 链派发次序：前置连接外→内、本容器、后置连接与逻辑滚内→外（`DispatchChainDelta`）；标记已链处理防祖先追踪器重复驱动。
16. ✓ 到界交接：内层部分消费触顶后剩余同事件续传外层（拖动/分数滚轮直落路径）。
17. ✓ 滚轮速度续行尾步只走本容器派发（触底剩余速度丢弃，后续滚轮事件经不消费自然上行）——与拖动的同事件续传不同，是既定适配口径（WinUI 滚轮动画同理以事件为界）。
18. ✓ 跨轴隔离：结算/释放/余量只认同朝向祖先（`NearestSameAxis` 口径），跨轴祖先只保留连接后置机会。
19. ✓ 嵌套连接：`INestedScrollConnection` 前/后滚动与前/后飞行四回调，量纲一维像素、来源三分（UserInput/Wheel/Fling），程序化滚动不经连接。
20. ✓ Popup 屏障：弹窗内拖动/滚轮/飞行不跨界穿透宿主（到界转回弹/即止）；宿主滚轮点外先请求关闭浮层。

E. 滚动条（`ScrollbarState` + 通用 CustomDraw 委托）
21. ✓ 可见性 Auto/Visible/Hidden：Auto 空闲 2px 细线（距边 2）、悬停展开轨道+箭头、停 2s 收缩；Hidden 零占位。
22. ✓ 几何换算：滑块长 max(30, 有效轴长²/总量)、有效轴长扣两端按钮行各 12 与端部间隙各 2。
23. ✓ 交互：拇指拖动（按下停动画）、轨道翻页、箭头按下连发（400ms 后每 50ms 一格、步进 48px 直接落点）。
24. ✓ 覆盖形态：页面级覆盖式浮条压内容右缘不占宽（Gallery 页面 Scrollbar）；控件级与容器并排共享 ScrollState 为另一合法形态。
25. △ 同类风险登记：拇指拖动用本地坐标算增量（`Scrollbar.cs` 拖动态）——条自身不动时无跨界漂移；若条位于会被拖动期间滚动的祖先内，理论上同 5 的本地坐标问题，本次范围外登记。

F. 虚拟化滚动（LazyList/LazyGrid/LazyStaggeredGrid 共用行为层）
26. ✓ 独立视口模式：估算总量（缓存均值 + Fenwick 前缀和）驱 MaxValue、窗口多趟收敛、真实尺寸回写后钳回偏移（scrollBack 等价物）。
27. ✓ 内嵌切片模式：主轴无界量测时 MaxValue=0、借祖先可见切片（上趟排列存入）定窗口、缓存方向按切片位移、输入剩余透传祖先链。
28. ✓ 项定位 API：ScrollToItem 项锚（对齐+像素偏移，多趟精炼）、内嵌模式停自身动画委托祖先 BringIntoView。

G. 特殊面
29. ✓ 文本内滚：TextInput 滚轮到界不消费留外层、用户滚动优先于光标跟随、更新走失效量测。
30. ✓ Pager：整页步进吸附、闲置吸附、滚轮到界页不消费留外层、键盘翻页。
31. ✓ UIA：ScrollProvider Scroll/SetScrollPercent 经语义 ScrollBy 动作（依赖语义配置挂载）。
32. ✗ RTL/横向镜像：滚动体系无 LayoutDirection 分支（横向一律左→右偏移模型），登记待办。
33. ✗ 缩放（ScrollView ZoomMode 面）：非本体系模板项，未实现，登记（与 32 同属 WinUI ScrollView 全模板面的范围外部分）。

**审计结论**：体系骨架（A–G）与 WinUI/Compose 契约逐项对齐，本次仅 5（拖动增量坐标系）一处缺陷，已修并双测锁定（Core 帧间重排 + 真实宿主行程比）。登记项：3（动画程序化滚动统一面）、25（滚动条拖动同类风险）、32（RTL）、33（缩放）。全套 1064 绿（649+235+125+55）。

- [x] SelectorBar Segmented 选中态颜色订正（亮色几乎不可见）：选中误用未选中悬停色 ControlFillColorSecondary（亮色 F9F9F9@50% 叠 #F3F3F3 样例底 ≈ 同色）；按 perf2026 ToggleButton 状态表全改：选中 AccentDefault/Secondary/Tertiary/Disabled、未选中 ControlDefault/Secondary/Tertiary/Disabled 恒填底、选中文本 TextOnAccentPrimary（禁用 TextOnAccentDisabled）。回归断言选中段填充 == AccentFillColorDefault、未选中 == ControlFillColorDefault；真实双主题像素扫描：亮选中 (0,92,162)、暗选中 (41,147,230)，未选中中性底；真实 Gallery 经 MCP 取树核段 bounds 双主题一致（截图工具不可用，像素扫描等效已明示）。
- [x] Date/Time 飞层 ComboBox 式展开动画 + 头宽模板值：飞层放置下移重叠 OffsetY=-137 使高亮带中心与选择头中心对齐（原生窗实测带中心=头中心 216px），打开时面板按 250ms 进度让列项自带中心向上下压缩展开（裁剪窗由带向外生长，选中项恒在带中心；OpenTick 每次展开重启）；停用呈现器整板滑动（entranceSlide 关）。头宽对齐模板：Date Min296/Max456、Time Min242/Max456（原期望宽 200 改纯 Min/Max 钳制、默认宽归 MinWidth），飞层宽 296/242 与 MaxHeight 398 原已合模板。框架补：MaxSize 成排列硬上限（Node.ArrangeAt 按 MaxSizeModifier 钳排列尺寸，原只压量测）。回归：Core 面板压缩→摊开绘制转移 + ArrangeAt 钳制、Declarative 头 arranged=456 与 OffsetY=-137。残余：headless overlay 回退模式放置与原生窗有偏差（既有口径差异，本次不展开）。

## 7.12 任务 8：RichText + MarkdownText（2026-12-15）

- [x] **RichText**（对照 Avalonia TextBlock/SelectableTextBlock）：行内模型 Run/Span（SpanStyle 字段级：字族/字重/字形/字号/颜色/背景/装饰，嵌套累积）、LineBreak、InlineUIContainer（子元素经协调器同步进自持宿主层）。排版完全复用 Avalonia TextLayout 引擎（经 AnnotatedString + 占位行内内容喂入同一整形管线——断行/行高/基线口径与 Avalonia TextBlock 一致，Avalonia 自身的 TextLayout 五百行动画引擎不重写）；行内容器按 Avalonia GetBaselineOffset 同公式自算摆放（其 GetTextBounds 返回未对齐偏移的局部界）。默认换行（Wrap）。选区：拖选/双击选词/三击选行（500ms/16px 点击链同 TextInput）、Ctrl+C/Ctrl+A、右键菜单复制（无选区禁用）+全选、选区高亮（Accent 40%）；SelectAll/ClearSelection/GetSelectionText 程序化面（行内容器复制时剔除替代字符）。基线对齐线与 TextNode 同契约。
- [x] **MarkdownText**（解析器参考 CommunityToolkit Labs MarkdownTextBlock 的 Markdig→渲染器映射，内置子集实现无外部依赖）：块（ATX 标题 H1–H6 字号 22/20/18/16/14/12 全 SemiBold、段落边距 (0,8,0,8)、无序/有序列表（标记槽 24、嵌套缩进 32/级）、引用（左条4+内边距4）、围栏代码块（Consolas、内边距 8、圆角 4、边框 1）、分隔线（边距 (0,12,0,12))）+ 行内（加粗 SemiBold、斜体、删除线、行内代码 chip（InlineUIContainer 边框容器、Consolas 10)、链接（Hyperlink 内联，见下）、自动链接、转义、硬换行（行尾双空格/反斜杠）、实体解码）。图片以降级 alt 文本渲染。复查后补全（2026-12-15）：表格（GFM 管道表：表头/对齐/数据行，等宽列、表头 SemiBold+底色、单元格横向拉满使对齐生效）、Setext 标题、缩进代码块、任务列表（复选框渲染）、引用式链接（全/折叠/简写，定义行摘除不渲染）、角括号自动链接（URL/邮箱）、围栏 Info 语言标记（仅记录无高亮）、补全具名实体（HtmlDecode 表）、高亮 `==`（强调底色）、上标/下标（基线位移）。仍不在子集：HTML 块/行内（原样文本）、脚注、定义列表、图片真渲染、代码语法高亮。
- [x] **Hyperlink 行内超链接**（2026-12-15 后补，对照 WinUI Hyperlink 内联）：声明层 `Hyperlink(Children, NavigateUri, OnClick, Style)` : RichInline，核心 `RichTextHyperlink`；默认样式强调色+下划线（节点扁平化时注入，Style 增量覆盖）。点击语义：按下记候选（不动选区），拖动 >4px 转选区拖选（不可选时取消候选），原地松手且仍在同一链接才激活；OnClick 返回 true 视为已处理不再导航，否则经宿主 UrlLauncher（`ReactorHost` 默认系统浏览器打开，引擎/工厂可注入）打开 NavigateUri。不可选（Selectable=false）时链接仍可点。Markdown 链接改映射到 Hyperlink，`MarkdownText(OnLinkClicked)` 回调返回 true 不导航。命名冲突处理：原生成控件 `Controls.Hyperlink`（文本型独立链接）重命名为 `HyperlinkText`（WinUI 中 Hyperlink 仅为内联，独立控件为 HyperlinkButton）。
- 验证：Core 排版/选区/占位 5 例（真实字体相对几何）、Declarative 扁平化/菜单联动/解析器/渲染映射 4 例、Pixel 真实窗口 1 例（标题行高、链接着色、拖选高亮像素）、真实 Gallery 两页经 MCP 取树核对节点 bounds 与宿主落位（截图工具不可用已明示）。全套 1080 绿（656+243+125+56含一次已知抖动重跑）。
- Hyperlink 后补验证：Core 5 例（点击导航/Handled 跳过/拖选仲裁/不可选可点/默认样式强调色+下划线）、Declarative 2 例（行内转换点击、Markdown 链接 Handled 与经 Launcher 导航）、Pixel 新增真实窗口点击激活 1 例（Handled 不导航/未处理经 Launcher）+ 着色回归；Gallery RichText/Markdown 两页真实宿主经 MCP 取树核对（RichTextNode bounds 与行内容器宿主落位、状态行位置自洽；截图工具不可用已明示，UIA 树取证替代）。全套 1088 绿（661+245+125+57）。
- Markdown 截图复查修复（2026-12-15，用户截图指出段落截断）：①`RichText_Render` 默认换行条件原为“Wrapping==Unspecified”，但 `default(TextStyle)` 的 Wrapping 零值是 NoWrap 而非 Unspecified，条件永不触发 → 长段落单行溢出被裁；改“整样式为 default 也给 Wrap”。②`RichTextNode.MeasureCore` 量测/排列宽度不一致：宽松量测按可用宽排单行、按测得宽排列重排成两行而槽高仍单行 → 量测后按测得宽+1 重排取高并锁定布局宽。③段落解析末行误加尾随空格（分隔符只应加在行间）→ 临界宽时最后一词被挤到第二行；去掉。④引用左条 Box 高为 0 不可见 → 加纵向 Stretch 自对齐。⑤`FlattenRichPlainText` 漏 Hyperlink 子项 → 复制选区丢链接文字，补分支。⑥桌面合成下链接后文字不画的根因（用户回贴异常栈实证）：Avalonia `TextDecoration` 是绑创建线程的 AvaloniaObject，合成渲染线程绘制装饰时抛 `VerifyAccess` 异常、中断整行后续 run 绘制（headless 同线程不触发，故像素探针正常）→ 改为 run 属性不再挂 Avalonia 装饰，下划线/删除线由 `RichTextNode.DrawCore` 按生效样式范围手动画 1px 线（下划线基线下 1px、删除线基线 -0.3em），Pixel 新增下划线墨迹带回归测试；Gallery 截图复测段落全文、表格右对齐、任务勾选、Setext 均正常。⑦超链接三态：悬停/按下变色（`RichTextNode` 跟踪 hover/candidate，前景 Primary→Secondary→Tertiary 对齐 WinUI Hyperlink 资源；变色须量测+绘制双失效——桌面合成端按记录回放、只失效量测不重录画不出新色，headless 直画测不出此问题，故 `InvalidateLinkColors` 同时 `InvalidateDraw` 且保留旧布局供松手判定）；嵌套列表缩进由每级 +32 改为嵌套标记对齐父文本起点、逐级 +24，后再收为嵌套级标记槽 16（嵌套文字离父文字 16）；表格列宽改为内容自然宽定宽收缩（不再等宽撑满父宽，超宽裁剪待水填增强）；任务复选框勾选字形双轴居中。⑧跨块选区互斥（用户要求）：新增 `RichTextSelectionGroup`，同一 MarkdownTextBlock 各块 RichText 共享一组，任意块主按钮按下时经节点 `PressHandler` 清除同组其他块选区（整篇 Markdown 至多一处选区，对齐单个 RichTextBlock 语义）；组由 MarkdownText 渲染层经 UseMemo 创建。Core 新增三态变色回归用例、Declarative 新增跨块清选区用例。⑨Date/Time 飞层宽跟随本体实际宽（WinUI `Date/TimePickerFlyout` 代码：presenter Width/MinWidth = FlyoutButton ActualWidth，钳制在模板 Min/Max 296..456 / 242..456 内；槽位在绘制时捕获头实际宽经 `PanelWidth` 传面板节点，列按星分配随之拉伸）；`CalendarDatePicker` 默认宽改内容宽左对齐（模板无 MinWidth 定值、HorizontalAlignment=Left；旧 200 定宽与拉伸均去掉，`SelectionHeader` 加 `stretch` 参数）；Date/Time 头默认宽同步改模板口径：控件默认 HorizontalAlignment=Left + FlyoutButton MinWidth 296/242 定宽量测（旧恒拉伸到父宽/上限 456 不对）。展开动画裁剪须包住背景与阴影一同裁（装饰层 `SplitClipState` 与 ComboBox 共用同一动画组件：SyncClip 写 Clip.Insets + ShadowFade 延迟淡入阴影；过渡实现 AnimatedClip 已删除）；TimePicker 的 AM/PM 列改不回绕（只画 AM/PM 各一次、区间外空白、无上下箭头钮，步进/吸附钳制在 [0,1]）。

## 7.13 任务 9：根目录 README.md（2026-12-15，用户要求，先写不提交、给用户过目）

- [x] **README.md**（仓库根目录）：①项目名 Avalonia.Reactor + 实验性原型声明（不具备可用性）；②参考来源（microsoft-ui-reactor 协调器/Element 模型、Avalonia 布局算法、Compose 语法与动画/手势语义、React Hooks/元素模型）；③Gallery 首页截图 + 运行命令。API 设计：Hooks 全表（标注 [ReactorHook] + 仅允许从 [ReactorHook]/[Composable] 函数调用的限制）；[Composable] 写法与生成器产出对照（代码块，取真实生成文件）；Composable 函数与生成 Element 的关系、为何不能像 Compose 直接函数拼树而必须加一层 Element；Modifier 体系（API：fluent 写法/常用段清单/顺序语义；底层：描述符与运行时节点两半、同步复用规则、量测包裹、绘制空间推进、命中分发、组合期 SyncClips 容器）；虚拟化 API（四元素参数表、State 定位 API、挂载定位修饰器、双视口模式契约）；动画系统（Animatable/规格/帧钟、AnimateValueAsState、UseTransition、Transition 进出场、SplitClip/AnimatedClip 裁剪窗、VisualProperties 通道与组合动画绑定、滚动弹簧/衰减）。内部结构三棵树：Element 树对标（Compose/React/microsoft-ui-reactor 各指哪层）、Node 树对标（Compose LayoutNode/Avalonia 控件逻辑树）、Composition Visual 树对标（Compose RenderNode/Avalonia CompositionVisual/microsoft-ui-reactor 组合视觉层）；三树时序（输入→命中→状态→重组→协调→量测排列→绘制记录→组合同步→合成帧）与性能瓶颈（StaggeredGrid 全量重排、快照粗粒度失效、绘制列表整树重录等，以代码与本计划已知残留为准）；虚拟化底层原理（双模式切片、多趟收敛物化、Fenwick 尺寸缓存、待决项锚、LazyGrid 行打包）；Avalonia 用了哪些（TextLayout 整形、Skia/Composition 合成、Popup/屏幕/剪贴板、FluentTheme 窗口 chrome、Headless 测试）与自研哪些（布局算法、命中测试、滚动系统、虚拟化、焦点、语义桥、浮层摆放）。写完先不提交，待用户过目（README 含 Muse Ember 1.1 Free 署名句、Gallery 首页截图 docs/gallery-home.png）。
