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
  Component.Render()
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

- **上半部分**：`Component`、`Element`、`RenderContext`、`Reconciler`、`NodeFactory`、`Commit`、`Recomposer`。
- **下半部分**：`Node`、`NodeList`、`ModifierNode`、`MeasurePolicy`、`DrawList`、`HitTester`、`PointerInputEventProcessor`、`FrameClock`、`SemanticsTree`。
- **缝**：`NodeMutator`。协调器只通过它改 `Node` 树；它以下不再认识 `Element`。
- **Avalonia 只出现在 `Reactor.Rendering.Avalonia`**：`CompositionRoot`、`DrawReplay`、`AvaloniaTextShaper`。

详细类清单见：`microsoft-ui-xaml/docs/design-notes/reactor-architecture-two-halves.md`。

---

## 2. 项目结构

```text
avalonia-reactor/
  Plan.md
  AvaloniaReactor.slnx
  Directory.Build.props
  src/
    Reactor.Core/                 # 下半部分：Node / 布局 / 绘制 / 命中 / 输入 / 文本接口
    Reactor.Declarative/          # 上半部分：Element / Component / Reconciler
    Reactor.Rendering.Avalonia/   # 唯一允许引用 Avalonia NuGet 的项目
  tests/
    Reactor.Core.Tests/           # 不依赖 Avalonia
    Reactor.Declarative.Tests/    # 不依赖 Avalonia
```

### 依赖方向

```text
Reactor.Core                      零 Avalonia
      ▲
      │ 只引用 Node / NodeMutator / NodeFactory 等缝类型
Reactor.Declarative               零 Avalonia

Reactor.Rendering.Avalonia
      ├── Reactor.Core
      ├── Reactor.Declarative   （只用 IRecomposerScheduler 接口接帧调度）
      └── Avalonia (NuGet, 12.2.1)
```

硬规则：

1. `Reactor.Core` 不引用 `Reactor.Declarative`。
2. `Reactor.Declarative` 不引用 `Reactor.Rendering.Avalonia`。
3. 只有 `Reactor.Rendering.Avalonia` 能出现 `Avalonia.*` 命名空间。
4. 不引用本地 `avalonia/` 源码工程，只引用 NuGet 包。
5. 测试用 mock 替代文本整形、命中测试等外部参与组件。

> 说明：NuGet 上没有独立的 `Avalonia.Composition` 包；Composition API 在 `Avalonia` 包的
> `Avalonia.Base.dll` / `Avalonia.Controls.dll` 里。因此后端项目只引用 `Avalonia` 12.2.1。

---

## 3. 实施清单

### M0 脚手架

- [x] 创建 `avalonia-reactor/` 根目录和 `Plan.md`
- [x] 创建 `src/Reactor.Core` 空项目
- [x] 创建 `src/Reactor.Declarative` 空项目
- [x] 创建 `src/Reactor.Rendering.Avalonia` 空项目
- [x] 创建 `tests/Reactor.Core.Tests`
- [x] 创建 `tests/Reactor.Declarative.Tests`
- [x] 创建 solution 并建立项目引用
- [x] 加边界测试：`Reactor.Core` 的引用里没有 Avalonia
- [x] `dotnet build` 通过

### M1 `Reactor.Core`：Node 与运行时

#### 1.1 几何与约束

- [x] `Point` / `Size` / `Rect` / `Thickness` / `CornerRadius` / `Color`
- [x] `Constraints`：`Loose` / `Tight` / `Constrain` / `Deflate`
- [x] 几何单元测试

#### 1.2 Node 树

- [x] `Node`：父子、尺寸、位置、可见性、透明度、`ZIndex`、命中开关
- [x] `NodeList`：`Add` / `Insert` / `Remove` / `Move` / `IndexOf`
- [x] `Node.Measure` / `Place` / `Draw` / `HitTest` 四个入口
- [x] 脏标记：`InvalidateMeasure` / `InvalidateArrange` / `InvalidateDraw`
- [x] `PaintOrder`：`ZIndex` 升序，同 z 保持文档顺序

#### 1.3 布局

- [x] `MeasurePolicy` 接口（M5 P3 已替换旧的 `LayoutBehavior`）
- [x] `ColumnLayout`
- [x] `RowLayout`
- [x] `BoxLayout`
- [x] `Padding`（`MeasurePolicy` 包装器）
- [x] `MeasureScope` / `PlacementScope` / `MeasureResult`
- [x] 布局单元测试：尺寸、间距、内边距、嵌套、intrinsics、基线、RTL

#### 1.4 Modifier

- [x] `ModifierNode`
- [x] `ModifierChain`：顺序即语义
- [x] `Background`
- [x] `Border`
- [x] `Clip`
- [x] `Clickable`（M5 P1 已改为 `PointerInputModifierNode` 上的手势）
- [x] `PointerInputModifierNode`
- [x] `Focusable`（先做标记，不做键盘）
- [x] `Semantics`（先存数据，不接 UIA）
- [x] `GraphicsLayer`（先做标记，不做合成）
- [x] modifier 单元测试

#### 1.5 绘制

- [x] `DrawList`
- [x] 7 个绘制原语：`FillRoundedRect` / `StrokeRoundedRect` / `DrawText` / `DrawImage` / `DrawPath` / `PushClip` / `PushTransform`
- [x] `Pop` 配对栈操作
- [x] `DrawScope`
- [x] `DrawTextOp` 持有 `ITextLayout`，不持有字形
- [x] 绘制测试：op 数量、顺序、push/pop 平衡

#### 1.6 文本

- [x] `TextStyle`
- [x] `ITextLayout`
- [x] `ITextShaper`
- [x] `TextNode`：按文本/样式/最大宽度缓存 layout
- [x] 测试用 `FixedTextShaper` mock

#### 1.7 命中与输入

- [x] `HitTester` + `IHitTester` 接口
- [x] `HitTestResult` / `HitTestEntry`：返回命中路径（M5 P1）
- [x] 逆绘制序、半开边界、最小触摸目标
- [x] 处理 `Clip`、`HitTestVisible`、`ZIndex`、越界拦截、兄弟共享
- [x] `PointerRouter`：只做平台事件门面，hover/press/capture 交给处理器
- [x] `PointerRouter` 依赖 `IHitTester`，测试中 mock
- [x] `PointerEventPass` 三趟 + `PointerInputChange` 消费
- [x] `Clickable` 手势 + hover `Enter/Exit`
- [x] 命中/输入单元测试

### M2 `Reactor.Declarative`：协调层

- [x] `Element`
- [x] `ElementKey`
- [x] `Component`
- [x] `Component<TProps>`
- [x] `RenderContext` + `HookSlot`
- [x] `UseState`
- [x] `UseEffect`
- [x] `UseMemo`
- [x] `NodeFactory`
- [x] `NodeMutator`
- [x] `Reconciler`
- [x] `ChildReconciler`
- [x] `Commit`
- [x] `ReactorHost`
- [x] `Recomposer`（原 `RenderScheduler`，M6 改名并接入帧调度）
- [x] 协调层单元测试：创建、更新、删除、移动、Key 复用

### M3 `Reactor.Rendering.Avalonia`：Avalonia 后端

- [x] 引用 `Avalonia` 12.2.1（不引用源码工程）
- [x] `AvaloniaTextShaper` + `AvaloniaTextLayout`
- [x] `DrawReplay`
- [x] `LayerHost`
- [x] `ReactorRoot`
- [x] `InputTranslator`
- [x] `CompositionPresenter`
- [x] `RasterCacheBinder`（`LayerCachePolicy.Bitmap` → `Visual.CacheMode = new BitmapCache()`）
- [x] 冒烟测试：渲染一张 DrawList 到 `RenderTargetBitmap`
- [x] 每个 `Node` 一个 `CompositionCustomVisual`（`CompositionNodeVisual`），子视觉按 `ZSortedChildren` 挂接
- [x] `CompositionNodeTree` 同步 Node 树：复用视觉对象、更新尺寸/偏移/透明度/裁剪、剪枝已删除节点
- [x] `Node.DrawSelf` 只记录自身内容；`Node.DrawSelfSections` 再切成“子节点下/子节点上”两层
- [x] `NodeContentHandler` 用不可变快照重放；Border 等后绘制内容放进可选覆盖视觉，保持 Compose 绘制顺序
- [x] `CompositionRoot` 薄 Control 宿主：只挂根视觉，不重写 `Render`、不重放 DrawList
- [x] `CompositionTransformMapper`：平移/缩放/旋转映射；切变明确拒绝
- [x] `ImmediateDrawingContextAdapter`：把 Composition 的立即绘制上下文桥到 `DrawingContext`
- [x] Composition 路径单元测试：视觉树形状/复用/z 序/剪枝、自内容失效、像素重放、变换映射

### M4 演示与验收

- [x] 把 `demo/Proto.*` 迁移到新项目：新增 `demo/Reactor.Demo`，界面由 `DemoComponent`（声明层）和 `CompositionRoot` 承载，点击/进度/重置都走新 Core；补齐声明层缺失的 `ClickableElement` 描述符
- [x] ~~`--selftest`：demo 内 19 项无 UI 检查~~（2026-12-09 已移除：demo 只保留纯 GUI 窗口，验收工具文件删除；性能与重录数据保留在 `ComposeAlignment.md` 第 14 节）
- [x] ~~`--screenshot [path]`：headless 帧缓冲导出 PNG~~（2026-12-09 同上移除）
- [x] ~~`--layerlab`：分四段统计自身内容重录次数~~（2026-12-09 同上移除）
- [x] ~~`--textbench`：文本整形与绘制终段成本测量~~（2026-12-09 同上移除）
- [x] 记录性能数据：`ComposeAlignment.md` 第 14 节记录 Release 口径的文本整形/绘制区间、`--layerlab` 的重录次数、313 个测试和 18 项 selftest 的规模；结论是整形约占文本成本大头，复用 `TextLayout` 比 `FormattedText` 每次重画快约 10 倍，层变换不触发内容重录

### M5 Compose 对齐（协调器以下、光栅化器以上）

> 详细审计与判定见 `ComposeAlignment.md`。原则：先修行为会错的，再改形状不对的。

#### P0 基线语义

- [x] `Rect.Contains` 改半开区间，补边缘测试
- [x] 命中不看 `Opacity`，改用 placed/visible
- [x] `PaintOrder` 缓存 z 序，zIndex 变脏才重排

#### P1 命中测试 + 指针输入

- [x] `HitTestResult` / `HitTestEntry`（路径，不是单节点）
- [x] `PointerInputModifierNode`（三趟、取消、越界拦截、兄弟共享）
- [x] `PointerEventPass`（Initial / Main / Final）
- [x] `PointerEvent` + `PointerInputChange`（id、消费、scrollDelta、buttons）
- [x] `HitPathTracker` + `PointerInputEventProcessor`（Down 记录路径）
- [x] `Clickable` 改为 pointer input 上的手势
- [x] hover 改为 Enter/Exit
- [x] 命中/输入对齐测试

#### P2 层 / 合成

- [x] Node 级合成：每个 `Node` 一个 `CompositionCustomVisual`，子树按 z 序挂接
- [x] 自内容独立快照/失效：`Node.DrawSelf` + `IsSelfDrawValid`，子节点不混入同一 DrawList
- [x] `GraphicsLayer` 的 alpha/translate/scale/rotate 写到 `CompositionVisual`
- [x] `GraphicsLayer.TransformOrigin` 默认节点中心，枢轴烘进有效矩阵，渲染和命中共用；`CompositionPresenter` 旧路径映射到相对 `RenderTransformOrigin`
- [x] 决定不引入 `LayerNode` / `OwnedLayer` / `LayerPlanner` / `LayerPlan`：每个 `Node` 的主 `CompositionNodeVisual` 就是层，`CompositionNodeTree` 已负责复用/排序/失效/剪枝
- [x] 内缩/圆角 clip 映射到 `CompositionVisual.Clip`（`UnsafeAccessor` + `StreamGeometry` 圆角矩形）
- [ ] 位图缓存映射到 `CompositionVisual`（**阻塞，已决定不做**：Avalonia 12.2.1 的 `CompositionVisual.CacheMode` 及 `CompositionCacheMode` / `CompositionBitmapCache` / `ServerCompositionBitmapCache` 全为 internal，没有公开工厂；只能靠反射构造内部 server 对象，超出已批准的 `Clip` / `PlatformImpl` 私有访问范围。`LayerCachePolicy.Bitmap` 继续只在旧 `RasterCacheBinder`（`Visual.CacheMode`）路径生效）
- [x] `LayoutCoordinates` + 相对坐标 + 命中逆变换
- [x] `CompositionRoot` 指针输入接线：`InputTranslator` + `PointerInputEventProcessor`，按下捕获、离开清 hover
- [x] 决定 `ReactorRoot` / `LayerHost` 保留为旧 `Control.Render` 路径，不再按 `LayerPlan` 迁移；新路径是 `CompositionRoot`
- [x] 层/合成测试（Composition 路径的像素级端到端）：独立 `Reactor.Rendering.Avalonia.PixelTests` 项目，启动 Avalonia headless 平台 + Skia，把 `CompositionRoot` 放进窗口后直接从帧缓冲读像素；覆盖子视觉顺序/相对偏移、z 序重排、圆角 clip、覆盖视觉（`Border` 在子视觉之上）和 `GraphicsLayer` scale/opacity。独立进程是为了隔离 headless 与离屏合成器的进程级渲染状态

#### P3 布局 API

- [x] `MeasurePolicy` / `Measurable` / `Placeable` / `MeasureResult`
- [x] `PlacementScope` + placement block
- [x] 相对坐标、intrinsics、基线、RTL、Density
- [x] 布局对齐测试

#### P4 Modifier / Coordinator

- [x] 不可变 `Modifier` 描述符 + 可变 `ModifierNode` 运行时（`Host` 挂载生命周期、`Reset`、按描述符相等复用节点）
- [x] `LayoutModifierNode` 测量分派：节点内容经 `ContentMeasurable` / `LayoutModifierMeasurable` 包裹，`MeasureResult` 适配为 `Placeable`；intrinsics 同步折叠
- [x] `PaddingModifierNode` / `PaddingElement`（约束内缩、尺寸加内边距、内容偏移）
- [x] `SizeModifierNode` / `SizeElement`、`FillMaxModifierNode` / `FillMaxElement`、`OffsetModifierNode` / `OffsetElement`
- [x] `TextNode` 的 intrinsic 改为 `Content*Intrinsic*` 钩子，经过 layout modifier 折叠
- [x] 旧 `MeasurePolicy` 包装器（`Padding`/`FixedSize`/`FillMax`/`Offset`）继续保留兼容
- [x] Draw / PointerInput / Semantics / Focus 分派基类
- [x] `NodeCoordinator` 链：每个 layout modifier 一层坐标空间，命中/输入沿链累计 `ContentOffset`
- [x] 绘制/裁剪跟随 coordinator 空间：`DrawScope.SpaceBounds` 在穿过 layout modifier 时切换；`Background` / `Border` / `Clip` / `TextNode` / `ImageNode` 都使用当前空间；`CompositionClipMapper` 按 clip 空间矩形映射
- [x] modifier 顺序/生命周期测试
- [x] layout modifier 测试（紧约束内缩、尺寸加内边距、叶子包裹、intrinsic、最外层优先、描述符复用）
- [x] `NodeCoordinator` 测试（`Padding(8).Clickable{}` 与 `Clickable{}.Padding(8)` 命中区不同、嵌套坐标空间、输入本地化、clip 顺序）
- [x] 单视觉 clip 作用域：主视觉不再直接承载 `Clip`；有 clip 时自内容拆到独立内容视觉，子节点放进按顺序嵌套的 clip 容器，覆盖内容留在容器之外。clip 之前的 draw modifier 不再被误裁，多个 clip 通过嵌套容器求交，`Padding(8).Clip()` / `Clip().Padding(8)` 的裁剪范围随 modifier 顺序变化；无 clip 的节点仍只有一个主视觉，不付额外视觉成本

#### P5 语义 / 焦点 / 动画 / 文本

- [x] `SemanticsOwner` + 合并（`mergeDescendants` / `clearAndSetSemantics`）
- [x] UIA bridge：`ISemanticsBridge` + Avalonia `ControlAutomationPeer` 子 peer、角色/名称/状态/Invoke/SetFocus 映射
- [x] UIA 补齐（一）：节点移除后 peer 回收并断开父链、`Toggle`/`SelectionItem`/`ExpandCollapse` provider、名称/状态/标题/ID/边界/开关/选中/展开的增量属性事件
- [x] UIA 补齐（二）：`Scroll` provider（`Horizontal`/`VerticalScrollAxisRange` + `ScrollBy`）、`ISelectionProvider` 选择容器（`SelectableGroup`/`SelectionMode` + `CollectionInfo`/`CollectionItemInfo`）、多选动作（`OnAddToSelection`/`OnRemoveFromSelection`）、滚动/选择增量属性事件
- [x] `FocusOwner` + 键盘两趟（Tab 遍历、方向移动、失效清理、Avalonia 键盘接线）
- [x] 焦点补齐：focus transaction / `In`/`Out` 完整语义 / focus group 与 properties / 声明式 `FocusRequester` modifier
- [x] `MonotonicFrameClock` + `WithFrameNanos`
- [x] `AnimationVector` / `TwoWayConverter` / `Easing` / `TweenSpec`
- [x] `Animatable`：逐帧推进、`SnapTo` / `Stop` / 取消
- [x] `Transition`：状态切换时从当前值重定向动画，全部完成后结算 `State`
- [x] 生产帧时钟：`AvaloniaFrameClock` + `IFrameScheduler`，基于 `TopLevel.RequestAnimationFrame`
- [x] `TextMeasurer` + `AnnotatedString` 子集（span 样式、LRU 缓存、Avalonia run 映射）
- [x] 文本补齐（一）：`ITextLayoutQuery` + `TextLayoutResult` 查询门面（offset ↔ 坐标、行索引、行度量、光标矩形、字符包围盒）；纯文本惰性查询布局；RTL 显式拒绝
- [x] 文本补齐（二）：逐段 `ParagraphStyle`（部分重叠校验、缺口/嵌套/完全重合归一化、每段合并进 `TextStyle` 后单独整形、`MultiParagraphLayout` 纵向堆叠、全局行号/offset 映射、逐段绘制原点平移）；逐 run `letterSpacing` / `baselineShift`（自定义 `ITextSource` + 预整形）；`InlineTextContent` / `Placeholder` 行内占位框；`LayoutDirection` 贯通 `TextNode` → `TextMeasurer` → 后端，RTL/BiDi 查询；`ITextLayoutRangeQuery` + word boundary、`FillBoundingBoxes`、`GetPathForRange`（`RectPath`）、`GetRangeForRect` 与选择范围框

#### M6 状态与失效调度

> 起因：此前 `SetState` 同步立即渲染，同一帧多次写入就是多次完整重组合，动画每帧一次 `SetState` 等于每帧一次全量重组合。M6 把“标记待组合”和“执行组合”解开。

- [x] `Recomposer`：状态写入只标记待办；同一批多次 `Invalidate` 合并成一次组合；组合期再写入则在同批内再跑一轮直到收敛（上限 `MaxPassesPerDrain=100`，超限抛异常）；`Committed` 只在整批结束时触发一次
- [x] `IRecomposerScheduler` 调度抽象：同步立即执行（测试与无帧宿主）、手动推进（受控实验）、`AvaloniaRecomposerScheduler`（`TopLevel.RequestAnimationFrame`，与 `AvaloniaFrameClock` 同拍；未挂窗口或非 UI 线程退到 `Dispatcher` 投递）
- [x] `ReactorHost` 改用 `Recomposer`：`Mount`/`Render` 同步入口不变；新增 `CompositionCount`（已执行组合次数，含初次挂载）、`HasPendingRecomposition`、`RequestFrame()`；删除旧的 `RenderScheduler` 同步合并空壳
- [x] `CompositionRoot.CreateRecomposerScheduler()`；`Reactor.Rendering.Avalonia` 引用 `Reactor.Declarative` 只取调度接口（其余项目引用关系不变，Avalonia 命名空间仍只出现在渲染项目）
- [x] Demo 计时器（16ms `DispatcherTimer`）改走帧调度：`AdvancePulse` 只写状态，组合与提交在下一帧发生
- [x] 重组合测试（Declarative）：挂载同步 1 次、批内多次写入组合 1 次、组合期写入同批再跑一轮但对外只提交 1 次、无调度器帧时空转、显式 `Render` 后排队帧变空操作、`Dispose` 后排队帧变空操作、无限写状态抛异常；共 9 项新测试
- [x] 快照状态对象与读取跟踪（`measure`/`draw` 读状态自动失效）：Core 新增 `SnapshotState<T>`（弱引用观察者、按阶段失效、`Peek` 无跟踪读）+ `StateObservationTracker` 线程静态帧栈，挂在 `MeasureInternal`（缓存命中不跟踪）/`PlaceAt`/`Draw`/`DrawSelf`/`DrawSelfSections`/intrinsics 入口；声明层新增 `UseSnapshotState` 钩子（写入不触发重组合）；新增 9 个 Core 测试 + 1 个 Declarative 测试

#### M7 命名与组装层

> 命名定稿（2026-12-09 讨论确认）：逻辑引擎、显示控件、组装成品三名各归其位，不再用 `ReactorView`/`RenderNodeHost` 等候选名（显示控件不持有任何组件，叫 View 名不副实；`CompositionRoot` 保持原名）。

- [x] 声明层 `ReactorHost` 改名为 `ComponentEngine`（文件与类改名，同步声明层测试与引用；保持 Avalonia-free 边界，测试注入接缝不变；构造新增可选帧时钟参数供动画钩子使用）
- [x] 渲染层新增组装类 `ReactorHost`：内部持有 `ComponentEngine` + `CompositionRoot`，接线调度器（`CreateRecomposerScheduler`）与帧时钟（`FrameClock`），对外只暴露构造（根组件）与 `View` 属性；`textShaper` 由组装层内部创建 `AvaloniaTextShaper`，用户不再传
- [x] `CompositionRoot` 保持原名与职责不变（只认 Node 树不懂组件）
- [x] Demo 改用组装类 `ReactorHost`，删除手动接线（宿主创建 + 事件转发 + 调度器传递）；时钟/调度器都不向用户暴露创建方式

#### M8 动画系统

> 设计定稿（2026-12-09 讨论确认）：参考 Compose（快照状态 + 显式动画/声明式转换）与 SwiftUI（只有隐式动画绑定的思想）；不用组合层隐式动画集合（触发语义不可控：任意赋值都触发、初始布局误触发、中间值不可读）；不常驻定时器/帧循环；时钟由宿主内部持有（无窗口时 Core 按需定时器时钟、生产经渲染层 RAF 时钟、测试注入手动时钟），不暴露给用户创建；同一属性只许一层驱动。

- [x] `Animatable` 快照化：值存进 `SnapshotState<T>`（与 Compose 实现同构），`AnimateTo`/`SnapTo` 写快照，读值即订阅；验收：节点在 measure 中读动画值，动画推进自动失效
- [x] Render 读取跟踪：组合阶段的快照读建立订阅，值变即请求重组合，停止读取自动撤销；验收：Render 读状态、写入后挂起重组、推帧后计数变化
- [x] 显式钩子 `UseAnimatable` + 声明式钩子 `AnimateValueAsState`（目标变化自动重定向）+ `UseTransition` 自动同步重定向（渲染时同步状态即自动 `SetTargetState`；`Transition<S>` 已改名 `StateTransition<S>` 避开进/出过渡同名）
- [x] 环境动画事务 `AnimationAmbient.WithAnimation`（SwiftUI 式）：`AsyncLocal` 传递 + setter 写下时捕获快照，下一轮渲染首个声明式动画消费并覆盖声明处规格；快照直写不捕获（其 setter 无钩子入口，后续按需扩展）
- [x] 组合显式动画绑定层：`GraphicsLayer` 增加动画规格字段与 `GraphicsLayerElement` 描述符（Tween → 后端显式 `StartAnimation`，终值先行写入、停播无缝，重定向以当前显示值为起点；未知缓动与 Spring/Repeat 本期按立即生效）；同属性禁止双驱动（组合或立即二选一，绑定器内保证）
- [x] 规格补齐：`SpringSpec`（刚度/阻尼比，Core 直驱，闭式解含速度连续；组合烘焙后置）、`RepeatableSpec`/`InfiniteRepeatableSpec` 包装（Core 层切片轮换；组合绑定器已支持解包映射次数/方向）
- [x] 滚动容器与惯性飞行（Core 层）：`ScrollNode`（单子节点无限轴测量、视口钳制、偏移摆放并裁剪，内置裁剪+拖动钉住节点不被描述符重建清掉）+ `ScrollState`（快照背靠动画值，拖动写/松手按速度投影转 Tween 惯性，时钟由工厂注入、缺省直接落点）+ `PointerInputChange.TimestampNanos`；`Node.Invalidated` 事件让宿主在纯快照失效时也重排（滚动不经重组上屏的关键信号）
- [x] 滚轮滚动：容器内指针节点（`ScrollPointerInputNode`，由 `ScrollDragNode` 改名）与拖动同处处理 `PointerEventType.Scroll`（宿主/翻译器只翻译与路由）——Avalonia 12.2.1 的 `PointerType` 没有 Touchpad（触控板统一报 Mouse），故以增量粒度区分：整数格（棘轮鼠标）按 64px/格走 180ms 动画补间（目标累计、重定向不跳，组合执行器自动接管）、分数增量（触控板形态）按比例直通落点；到顶滚不动不消费事件，外层容器在同一 Main 趟接住，内层已消费外层不重复滚；横向容器只吃 X；新滚轮/按下打断在途动画；6 个新测试（Core 245）
- [x] 动画执行器接缝与组合抛掷：`Animatable` 加内部执行器属性（默认时钟执行器抽为 `ClockAnimationExecutor`）；渲染层 `CompositionAnimatableExecutor` 在同步滚动节点时把动画值绑到内容视觉的 Offset 上，服务端插值、隔帧回写快照（命中/读数差 ≤1 节拍）、终值先行+停播无缝；非 Tween/未知缓动规格回落时钟执行器
- [x] Demo 改造：进度条走声明式动画（布局值，Core 层，已完成）；标题透明度走组合层动画演示（点击奇偶切换淡入淡出，桌面实测）；`DispatcherTimer` 脉冲与同步时钟补丁已删除，静止时零帧请求；按钮按压反馈待手势状态透传后补
- [x] 进/出过渡播放：`Transition` 描述（`Fade`/`Slide`/`Scale` 预设 + 并行/非对称组合，见 `Transitions.cs`）经 `TransitionElement` 挂到元素后，渲染层在视觉同步时显式播放入场、协调器标记离场时播向离场终值（终值先行、停播无缝，与图层动画同槽不双驱）；引擎按同规格时长以帧时钟逐帧看表到点真正摘除保留节点（期间不参与命中），离场中复活取消保留并停播恢复自然值；Spring/未知缓动按立即生效、无限规格保留时长钳 300ms；Demo 条件面板（淡入 + 上滑）桌面验证显示→隐藏→消失全周期；新增 15 个测试（Core 描述语义 8 + Declarative 保留/复活 4 + Rendering 播放 3）

---

#### M9 虚拟列表

> 设计（2026-12-10 讨论确认）：学 Compose 的聚合形态——窗口测量（`LazyListNode`）与滚动行为（`ScrollBehavior`+指针节点）组合接线，状态适配器居中翻译，不用继承。两种范式都支持：父子共享一个滚动器（扁平化单列表，如 TreeView）与各自独立滚动器（嵌套有界列表；无界时窗口退化为全部，与 Compose 同）。

- [x] `ScrollBehavior` 抽取：拖动/滚轮/惯性/钳制逻辑从 `ScrollNode` 移入组合对象，`ScrollPointerInputNode` 提为顶层与行为解耦；`ScrollNode`/`LazyListNode` 各持一份，渲染层经 `IScrollViewport` 接缝绑组合执行器；嵌套事件链修复——移动实际滚动才消费（到顶不消费让外层接住），内层消费外层只保持跟踪不双滚
- [x] `LazyListNode` + `LazyListState`（滚动状态 + 尺寸缓存 + 首可见项）：测量期估算总量/窗口（尺寸缓存或均值）、只物化 [offset−缓冲, offset+视口+缓冲]、真实尺寸重算窗口至多三轮收敛；项数变化清空缓存；无界高度退化全量
- [x] 声明层 `LazyListElement`（项数/项工厂/键选择器/朝向/间距/缓冲）+ `LazyListMaterializer`（Core 的 `ILazyListMaterializer` 接缝）+ `Reconciler.ReconcileList`（绝对索引段身份，窗口滑动复用节点）；树协调跳过懒列表子层防误删内部内容节点
- [x] 两种嵌套范式测试：扁平化单列表（Core 假物化器窗口/偏移/修正/计数/横向/空表 + Declarative 引擎窗口滑动）与独立嵌套滚动器（有界内层只物化约 5/100 项、嵌套拖动只滚内层、到顶交接外层、嵌套滚轮逐级让位）11 个新测试，全量 389
- [x] Demo 双范式展示：1000 行虚拟列表（拖动验证窗口滑动）、扁平化 TreeView（点根节点收起/展开桌面验证）、嵌套独立滚动器（外层根 + 内层限高子列表；桌面端该区在窗口下沿下方，嵌套手势以单元测试为准）

#### M10 越界回弹与页面滚动

> 起因：嵌套快速拖动虚拟列表时画面错位（组合执行器终值先行写视觉偏移，与窗口按快照偏移同步冲突）；且拖/滚到边界硬停、没有回弹。参考 Compose 的 `OverscrollEffect`（`applyToScroll` 装饰 `performScroll` 吃剩余量、`applyToFling` 作结束信号、平台工厂给默认效果）适配落地。

- [x] 全面回归 UI 线程滚动：删除组合执行器绑定（`CompositionAnimatableExecutor` 整类移除，`IScrollViewport` 回归纯契约），所有滚动动画恒走快照时钟执行器、偏移即画面，与布局/命中同源真值（`GraphicsLayer` 纯视觉动画绑定不受影响）
- [x] `IOverscrollEffect` 接口 + 内置 `SpringOverscrollEffect`（递减抵抗曲线，渐近上限 35% 容器轴/至多 96px）+ `IOverscrollEffect.None` 硬钳制：默认开启（构造未传效果时给弹簧效果，元素层传 null 保持既有、传 None 关闭）；行为层双层偏移模型——原始量可越界、展示按曲线抵抗，逻辑消费过的事件丢弃钳制余量防与效果累计脱节；越界在 Final 趟由最外层容器吃下（无人消费才回弹，与既有让位链一致）；拖动松手弹簧收回、滚轮停滚 120ms 自动收回；测量钳制不打断手势中越界；适配说明：容器尺寸由行为层传入（效果无布局节点）、当前越界量可读（单动画值模型）、`ApplyToFling` 返回剩余速度
- [x] Demo 最外层页面滚动器：整页-column 套 `ScrollElement`（内层优先、到顶让位页面、页面到顶回弹），窗口高度回 900
- [x] 测试：拖动越界抵抗值+松手弹簧回位、滚轮越界停滚收回、嵌套双层到顶最外层回弹+反向跟手释放、关回弹恢复硬钳制不消费、虚拟列表快速飞行落点与窗口首项一致；全量 395（Core 261 / Declarative 34 / Rendering 89 / Pixel 11）
- [x] 窗口摆放修复：内容按 `-(偏移−窗口起点)` 摆放（此前按 `-偏移`，错位随窗口起点增大，快速甩动时整窗飞出框外只剩空白、慢拖错位小而不易察觉）+ 位置断言回归；无头真实管线快速飞行回归（PixelTests）；时间戳换算独立为 `MapTimestamp` 锁回归（Avalonia `Timestamp` 为 ulong 毫秒）；桌面由快速甩动 + 偏移读数/UIA 帧确认（偏移 2980、行落框内）

#### M11 嵌套惯性链

> 背景：组合滚动拆除后嵌套飞行只剩“各自飞、边界丢失余量”。本期补齐塌陷链：内层飞行被边界截断时剩余速度上传父级（对应 Compose 的 onPostFling 链），且新按下/滚轮消费时取消祖先在途飞行。

- [x] 指数衰减飞行替换 Tween 投影：位移 `v·τ(1−e^(−t/τ))`（τ=0.25s，落点与旧投影一致）、速度连续；被边界截断时剩余速度 `v·(1−已飞/总投影)` 在飞行结束后传给最近滚动祖先（父解析器沿父链找 `IScrollViewport`），层层接续；已贴边界的投影全额上传
- [x] 按下/滚轮消费时取消所有祖先滚动器的在途飞行与回弹；零速松手不再误杀刚链上来的祖先飞行
- [x] 测试：内层近界快速甩动链式落外层顶、按下取消祖先飞行；全量 397（Core 263 / Declarative 34 / Rendering 89 / Pixel 11）

#### M12 滚动条

> 样式取 WinUI ScrollBar（`microsoft-ui-xaml/controls/dev/CommonStyles/ScrollBar_themeresources.xaml`：轴宽 12、滑块最小长 30、圆角 3、轨道半透明、滑块 ControlStrongFillColorDefault）；API 学 Compose Desktop 的 `VerticalScrollbar(adapter)` 适配器形——滚动条与容器共享同一份滚动状态、几何由状态+自身轴长换算。

- [x] `ScrollbarNode`（Core）：滑块几何（总量=轴长+MaxValue、最小长 30、起点按偏移比例钳制）、轨道+滑块绘制（钉住的 DrawModifierNode、悬停高亮）、滑块拖动按总量/轴长比例改偏移、轨道点击翻页动画（无时钟直落）、横向同构；滚轮不消费（穿过落到容器）
- [x] `ScrollbarElement`（朝向/厚度/滑块与轨道颜色）+ 工厂创建/重绑；7 个新测试（Core 几何/绘制/拖动/翻页/横向 + Declarative 重绑），全量 404（Core 269 / Declarative 35 / Rendering 89 / Pixel 11）
- [x] Demo 虚拟列表右侧并排滚动条（共享 LazyListState）

#### M13 滚轮手感（WinUI 式速度脉冲）

> 依据 WinUI ScrollView 源码：滚轮走 `AddScrollVelocity` 把速度注进 InteractionTracker 惯性衰减（连滚叠加、首帧即响应），不是逐格重启动画。本期照此改：回弹分来源（整数格鼠标滚轮不回弹，触控板分数增量与拖动回弹），衰减积分用解析步长防总行程漂移。

- [x] 鼠标整数格速度脉冲模型：即时落 35% + 剩余转速度脉冲衰减续行（τ=0.08s，总行程恒等于格像素数、解析积分与步长无关）；连滚脉冲叠加速度连续；抵界速度清零、不留死区；触控板分数增量仍直通低延迟
- [x] 回弹来源门控：Final 趟整数格不吃回弹（到界停住、事件留给外层）；触控板分数增量与拖动照旧回弹。回弹归属为最内层容器（Final 按命中路径让位判定，此前最外层先吃、内层拖到边会拉伸整页）；越界存续期的增量统一经效果结算（展示 = 逻辑钳制位 + 当前越界量），原始量只在本容器消费时记账，杜绝嵌套下幻影余量脱节
- [x] 测试：首格即时响应、连滚单调平滑、整数格到顶不回弹不消费、嵌套回弹归最内层（拖动/触控板两种、续拉加深）、既有分数回弹/让位全回归；全量 408（Core 273 / Declarative 35 / Rendering 89 / Pixel 11）

---

#### M14 待办顺序（2026-12-10 定）

1. [x] 虚拟列表按 Compose 设计重做（2026-12-10）：删除自创的滞回跳过同步与速度预取；测量改 Compose `measureLazyList` 口径——项锚（首个可见项+其内偏移）填满视口 + `BeyondBoundsItemCount` 越界项（像素缓冲 API 替换为项数、默认 0）+ 缓存窗口（`LazyLayoutCacheWindow` 默认：ahead=可见项平均尺寸钳制在视口 10%~50%、behind=0、方向随测量间增量翻转并持久、首趟向前预取）；测试：方向跟随/静止持久、下限钳制、首项特高时屏外项重算释放、嵌套内外窗口；全量 411（Core 276 / Declarative 35 / Rendering 89 / Pixel 11）。适配差异（命令式整窗同步代替逐项子组合+异步预取、像素偏移代替项锚状态、保留总量估算供滚动条）见 LazyListNode 类文档
2. [x] 滚动定位 API（`ScrollToItem`/`AnimateScrollToItem`，2026-12-10）：落在 LazyListState 对齐 Compose 同名 API——项锚 pending（首测前调用、动画在途时由节点在无动画测量解析并精炼）+ 已知项数时立即像素落位；动画定位远距离 teleport（>100 项且 >1500px 先跳邻近项再弹簧接近）、终点对齐项锚；帧时钟与取消钩子由 ScrollBehavior 挂到状态；拖动/滚轮/外部 ScrollTo 取消未决项锚；测试 5 则（落位/附加偏移/首测前/钳制与负索引异常/动画落点/拖动取消）；全量 416（Core 281 / Declarative 35 / Rendering 89 / Pixel 11）。Compose 的 requestScrollToItem 在像素模型下与 ScrollToItem 立即落位等价，未单列
3. [x] 完整 `NestedScrollConnection` 协议（2026-12-10）：`INestedScrollConnection`（OnPreScroll/OnPostScroll/OnPreFling/OnPostFling，一维像素口径、消费量同号钳制）；ScrollBehavior 以 DispatchRawDelta 包裹逻辑滚动（前置→逻辑/效果结算→后置），BeginFling 经剩余速度变换插入前/后飞行回调（后置消费从链式上传余量中扣除）；容器经构造参数与元素属性 NestedScrollConnection 挂接、重绑更新；后置消费吃下剩余即抑制 Final 回弹；测试 7 则（前置全拦/部分+超幅钳制/后置吃剩余防回弹/前置飞行全拦/后置飞行吃余量不断链外层/虚拟列表与声明层挂载）；全量 423（Core 287 / Declarative 36 / Rendering 89 / Pixel 11）。适配差异：连接挂容器自身而非任意布局节点经调度器传祖先链；程序化滚动不经连接；整数格滚轮速度脉冲路径不经连接；后置飞行在派发时以投影消费量报告（非飞行结束后）；部分消费事件剩余仍不传外层（既有让位粒度）

---

#### M15 虚拟网格 LazyGrid（2026-12-10 定）

> 按 Compose `LazyGrid` 设计：`GridCells`（Fixed/Adaptive/FixedSize）定泳道，项按 span 行优先打包成行，行高=行内最大项主轴尺寸；测量=行锚填充可见行 + 越界项数 + 缓存窗口（与 LazyList 同口径）；状态/行为/物化接缝复用既有套件。

- [x] `LazyGridNode`/`LazyGridState`/`GridCells`（Core）：泳道尺寸划分（Fixed/Adaptive/FixedSize）、span 打包、行锚可见填充、多趟收敛测量、横向同构、ScrollToItem 行起点估算重写
- [x] `LazyGridElement` + 工厂/重绑 + 声明层网格物化器（Core/Declarative）
- [x] 测试：Fixed/Adaptive 泳道、span 整行、偏移换行、横向、空网格、拖动、定位（Core 8 + Declarative 1）；Demo 网格区；全量 432（Core 295 / Declarative 37 / Rendering 89 / Pixel 11）

---

#### M16 Popup/Dialog/Menu 与多窗口（2026-12-10 定）

> Compose 的 Popup 在桌面端是独立顶层层；本框架适配为窗内叠层节点：`PopupNode` 占满宿主（须置于 Box 类叠层宿主的末子节点）、内容按 placement 摆放并钳进宿主范围；打开期间模态（下层兄弟不再命中），外点关闭（Initial 趟拦截+消费）、Escape 经焦点路径关闭（焦点在浮层内时）。多窗口为应用层多 ReactorHost（各引擎/帧时钟独立），Demo 演示第二窗口。

- [x] `PopupNode`（Core）：placement 摆放与钳制、外点关闭、Escape 关闭、关闭态零尺寸
- [x] `PopupElement` + 工厂/协调（Core/Declarative）
- [x] 测试：摆放/钳制、外点关闭且下层不响应、内点不关闭、Escape、关闭态不拦截、声明层开关（Core 6 + Declarative 1）；Demo 菜单+对话框+第二窗口（多窗口为多 ReactorHost 应用层模式）；全量 439（Core 301 / Declarative 38 / Rendering 89 / Pixel 11）

---

#### M17 Pager 水平吸附分页（2026-12-10 定）

> 按 Compose `HorizontalPager`/`VerticalPager` 设计：`PagerState`（CurrentPage/SettledPage/TargetPage/CurrentPageOffsetFraction 由像素偏移现算）+ `PageSize.Fill/Fixed` + 页距 + `PagerSnapDistance.atMost`（默认 1）+ SnapFlingBehavior 目标页计算（衰减投影 → snapDistance 修正 → 速度阈值 400px/s 与位置阈值判定）以弹簧动画单段达成（Compose 两段式 approach+snap 的可观察落点一致）；滚轮整数格步进一页、分数增量停滚后吸附。

- [x] `PagerState`/`PageSize`/`IPagerSnapDistance`/`PagerNode` + 吸附行为（Core）：页面物化窗口（可见页+越界页+缓存 ahead 一页）、ScrollToPage/AnimateScrollToPage（远距 teleport）
- [x] `PagerElement` + 工厂/重绑 + 声明层分页物化器（Core/Declarative）
- [x] 测试：物化窗口、慢释放吸附最近页、快释放前进一页（atMost）、滚轮步进、页距、定位/动画、末页限位（Core 9 + Declarative 1）；Demo 分页区；全量 449（Core 310 / Declarative 39 / Rendering 89 / Pixel 11）

---

#### M18 输入完整性（2026-12-10 定）

> Shift+滚轮按 WinUI 惯例交换轴向（竖直容器不响应、横向容器接住）；键盘 PageUp/PageDown/Home/End 滚动（对齐 Compose Scrollable 的 Page 键口径：±视口直滚、不用动画，Home/End 为扩展，方向键仍移动焦点），滚动容器成为可聚焦目标；触摸/笔拖动增 18px 滑动阈值（鼠标豁免），超限部分才滚动。

- [x] Shift+滚轮轴交换、键盘滚动（容器可聚焦 + Page/Home/End）、触摸滑动阈值（Core）
- [x] 测试：Shift 轴交换双向、Page/Home/End 与到界不消费、触摸阈值内外、列表/分页键盘滚动；全量 454（Core 315 / Declarative 39 / Rendering 89 / Pixel 11）

---

#### M19 滚动条可见性（2026-12-10 定）

> 对齐 WinUI ScrollView 的 `ScrollingScrollBarVisibility{Auto, Visible, Hidden}` 与 ScrollBar 指示器 2 秒无指示倒计时：Hidden 不绘制且collapsed 为零尺寸（Auto 且不可滚动时同）；Auto 时滚动中/悬停/拖动滑块显示，停后 2 秒淡出（120ms 补间）；Visible 常显（既有行为）。

- [x] `ScrollbarVisibility` + Auto 显隐状态机（Core）与元素属性（Declarative）
- [x] 测试：Auto 静止隐藏/滚动显示/超时淡出、悬停显示、Hidden 折叠、Visible 不可滚常显；全量 458（Core 319 / Declarative 39 / Rendering 89 / Pixel 11）；Demo 虚拟列表滚动条改 Auto

---

#### M20 列表项动画 animateItem（2026-12-10 定）

> 对齐 Compose `Modifier.animateItem` 的可观察行为（列表级开关适配）：数据变化使存活项文档坐标变化时以弹簧位移补间归位；偏移不变时的新入窗项淡入；纯滚动不触发。消失项淡出留待既有 Transition 元素离场机制，不在此期。

- [x] LazyList 项动画核心（Core）：文档位移检测、位移弹簧、入场淡入、滚动豁免、关闭时零开销
- [x] `LazyListElement.AnimateItems`（Declarative）+ Demo TreeView 展开/收起演示
- [x] 测试：插入顶项存活项位移归零、新项淡入、滚动不触发、关闭开关无层；全量 461（Core 322 / Declarative 39 / Rendering 89 / Pixel 11）

---

#### M21 越界发光（2026-12-10 定）

> 对齐 Android EdgeEffect 发光（WinUI 无此惯例，拉伸仍保留）：新增线性渐变绘制原语（Core op + 后端重放），滚动容器叠层在越界端绘制 24px 发光带，透明度随越界量（48px 渐近线）缩放；IOverscrollEffect.None 的容器天然无发光。

- [x] 渐变原语（Core Drawing + Rendering DrawReplay）
- [x] 发光绘制节点挂入三类滚动容器（Core）
- [x] 测试：Core 发光 op 方向/透明度、后端渐变像素；全量 463（Core 323 / Declarative 39 / Rendering 90 / Pixel 11）

---

#### M22 UIA 集合语义（2026-12-10 定，含硬限制）

> 硬限制（已查 Avalonia 12.2.1 源码）：公共自动化 API 没有 IGridProvider/IGridItemProvider，Win32 后端模式开关也无 Grid 分支——UIA Grid/GridItem 模式在现行 Avalonia 下不可达（需上游支持或 UnsafeAccessor 进内部互操作类型，超出既定批准范围）。本期补齐可达部分：LazyList/LazyGrid/Pager 容器自动赋 CollectionInfo（行列数）、物化项自动赋 CollectionItemInfo（行/列/跨度，用户自设值不覆盖），控件类型按现有映射呈现 List/DataGrid 与 ListItem/DataItem，为将来后端补 Grid 模式留数据。

- [x] 容器与项的集合语义自动赋予（Core 三类容器）
- [x] 测试：容器行列数、项行列位置与 span、滚动换窗后索引更新、用户自设不覆盖、DataGrid 控件类型映射；全量 468（Core 327 / Declarative 39 / Rendering 91 / Pixel 11）。UIA Grid/GridItem 模式本身受 Avalonia 12.2.1 公共 API 缺失所限不可达（见节首硬限制），待上游补齐后再接

---

#### M23 BringIntoView 与滚动语义接线（2026-12-10 定）

> 对齐 Compose 的 BringIntoViewRequester + Scrollable 的 BringIntoViewSpec 与语义滚动：请求器把矩形沿祖先链逐个滚动容器最小滚动使其可见（分页按页锚定）；三类滚动容器自动设置 ScrollAxisRange/ScrollBy（ScrollToIndex 仅列表/网格/分页），使既有 IScrollProvider 真正暴露；UIA BringIntoView 落到同一路径。

- [x] `BringIntoViewRequester` + 祖先链滚动（Core）：最小滚动、嵌套逐层、分页整页对齐
- [x] 容器滚动语义接线（AxisRange/ScrollBy/ScrollToIndex）+ UIA BringIntoViewCore 落地
- [x] 测试：最小滚动三态（下方/上方/已可见）、嵌套双容器、列表项、分页页对齐、滚动语义暴露与 UIA BringIntoView；Demo 标记行跳转；全量 477（Core 335 / Declarative 39 / Rendering 92 / Pixel 11）

---

#### M24 瀑布流惰性网格 LazyStaggeredGrid（2026-12-10 定）

> 对齐 Compose `LazyVerticalStaggeredGrid/Horizontal`：固定泳道数（GridCells 定道宽）、项按 span 依次装入当前最短泳道区间（FullLine 独占整行并重置各道尾端）、行距/道距、窗口=可见项±越界项数+缓存 ahead；装箱模拟为节点/策略/状态估算共用（最短道选择规则同一份）；集合语义行数未知（−1）、列为泳道（横向对称）。

- [x] `LazyStaggeredGridState`/`LazyStaggeredGridNode` + 装箱策略（Core）：最短泳道装箱、跨道 span、分离状态估算、横向同构
- [x] `LazyStaggeredGridElement` + 工厂/物化器接线（Declarative）
- [x] 测试：最短道落位、FullLine 跨行、偏移换窗、横向、定位起点、空项、集合语义；Demo 瀑布流区；全量 484（Core 342 / Declarative 39 / Rendering 92 / Pixel 11）

---

#### M25 文本输入框 TextField（单行，2026-12-10 定）

> 对齐 Compose BasicTextField 的受控模型：`TextFieldElement(Value, OnValueChange)` 受控文本，节点内握光标/选区；指针点选+拖选、键盘输入/删除/方向/Home/End/Ctrl+A（Shift 扩展选区）、焦点闪烁光标、占位符、禁用态；多行与 IME 组字/剪贴板菜单不在本期（TextInput 直达提交文本）。语义 Text 暴露文本内容，UIA Value 模式留后续。

- [x] `TextFieldNode`（Core）：整形/测量、选区与光标绘制、指针点选拖选、键盘编辑、闪烁、禁用
- [x] `TextFieldElement` + 工厂子节点接线（Declarative）+ CompositionRoot 文本输入直达
- [x] 测试：打字/删除/方向/选区替换/Home/End/Ctrl+A、点选定位、拖选、占位符、禁用；Demo 输入框演示；全量 491（Core 349 / Declarative 39 / Rendering 92 / Pixel 11）

---

#### M26 多行文本框（2026-12-10 定）

> TextField 增加 SingleLine 开关（默认 true 保持 M25 口径）：多行时按宽换行、Enter 插入换行、上/下移行、Home/End 到行首尾、光标可见性内部纵滚；选区按范围查询分行绘制。

- [x] TextFieldNode 多行（Core）：换行测量、内部纵滚、行级键位、选区多行绘制
- [x] `TextFieldElement.SingleLine`（Declarative）+ Demo 多行演示
- [x] 测试：换行高度、Enter 插入、上/下行移动、光标纵滚可见、点选第二行定位；全量 496（Core 354 / Declarative 39 / Rendering 92 / Pixel 11）

---

#### M27 图片元素链路（2026-12-10 定）

> ImageNode 已存在但 Stretch 被忽略（恒铺满）。本期补齐 rect 计算（Fill/None 居中/Uniform 等比/UniformToFill 裁剪）与失效，声明层 ImageElement + 工厂接线 + 内容描述语义，Demo 以程序生成位图三行对比四种 Stretch。

- [x] ImageNode Stretch 落地 + 属性失效（Core）
- [x] `ImageElement`（Declarative）+ Demo 图片区（程序生成位图）
- [x] 测试：四种 Stretch 的目标矩形、UniformToFill 裁剪、属性变更失效、声明层挂载；全量 502（Core 359 / Declarative 40 / Rendering 92 / Pixel 11）

---

#### M28 UIA Value 模式（2026-12-10 定）

> 对齐 Compose 的 EditableText/SetText 语义与 UIA Value 模式：TextField 语义带可编辑文本与设置动作（禁用时只读），SemanticsNodePeer 暴露 IValueProvider（Value/IsReadOnly/SetValue），静态文本不暴露。

- [x] `EditableText`/`SetText` 语义键 + TextFieldNode 接线（Core）
- [x] Peer 的 IValueProvider（Rendering）
- [x] 测试：值读写、禁用只读、静态文本不暴露；全量 507（Core 361 / Declarative 40 / Rendering 95 / Pixel 11）

---

#### M29 文本框剪贴板（2026-12-10 定）

> Ctrl+C/X/V 经 Core 的 IClipboard 接缝（宿主按需从顶层解析、工厂/引擎注入，可测替身）；复制选区、剪切=复制+删除、粘贴异步取文本后插入。TextInput 通道保持不变（Avalonia 桌面 Ctrl+V 不走 TextInput，无双插入）。

- [x] `IClipboard` 接缝 + TextField Ctrl+C/X/V（Core）
- [x] AvaloniaClipboard 包装与宿主解析注入（Rendering/Declarative 引擎参数）
- [x] 测试：复制/剪切/粘贴、无剪贴板不崩；全量 510（Core 364 / Declarative 40 / Rendering 95 / Pixel 11）

---

#### M30 双击选词 / 三击选段（2026-12-10 定）

> TextField 指针点击链：500ms 内近距连点逐级升级为选词（范围查询单词边界，无查询时空白/单词分段回退）、选整行段；拖动仍以锚点扩展选区。

- [x] 点击链与选词/选段（Core）
- [x] 测试：双击选词、三击选行、间隔超窗退化为点选、拖选不受影响；全量 512（Core 366 / Declarative 40 / Rendering 95 / Pixel 11）

---

#### M32 IME 组字支持（2026-12-10 定）

> 对齐 Avalonia 的 TextInputMethodClient 模型（TextBox 同款）：CompositionRoot 注册类处理器按焦点取客户端（无文本框焦点不提供）；客户端桥接 TextFieldNode 的选区/周围文本/光标矩形；组字文本在选区处渲染并加下划线、光标落在组字内，提交走既有 TextInput 插入并清组字，取消只清组字不改值。

- [x] TextFieldNode 组字状态（Core）：组字显示/提交/取消、IME 选区与光标矩形内部接口
- [x] TextInputMethodClient 桥与宿主注册（Rendering）
- [x] 测试：组字下划线绘制、提交插入、取消恢复、客户端选区读写与光标矩形；全量 518（Core 371 / Declarative 40 / Rendering 96 / Pixel 11）

---

#### M33 示例应用（登录 + 搜索列表，2026-12-10 定）

> 用已建组件串一个小应用并补途中缺口：TextField 的 onDone（单行 Enter 回调）。应用：登录页（用户名/密码/错误提示/禁用按钮，Enter 提交）→ 主页（搜索框过滤虚拟列表 + 选中详情 + 登出）。

- [x] TextField onDone（Core + Declarative）
- [x] Reactor.AppDemo 应用（登录校验、搜索过滤、选中详情、登出）
- [x] 测试：onDone 触发与未设时不消费；全量 519（Core 372 / Declarative 40 / Rendering 96 / Pixel 11）；应用人工验收（登录对错、搜索过滤、选中）待用户手测

---

#### M34 开关类控件 Switch/Checkbox/RadioButton（2026-12-10 定）

> 对齐 Compose Material3 三件套的受控模型（Checked + OnCheckedChange）：复用 Clickable 做按下/抬起触发、Focusable+Space/Enter 键盘触发、语义 ToggleableState 与角色；Switch 滑块弹簧位移，Checkbox 对勾、Radio 圆点随动画值绘制；禁用态灰显且不响应。

- [x] 三类 Toggle 节点（Core）：受控切换、滑块/对勾/圆点动画、键盘触发、语义接线
- [x] `SwitchElement`/`CheckboxElement`/`RadioButtonElement`（Declarative）
- [x] 测试：指针切换、界外抬起不切换、键盘 Space、禁用、动画终点、语义状态；Demo 控件区；全量 524（Core 377 / Declarative 40 / Rendering 96 / Pixel 11）

---

#### M35 滑杆 Slider（2026-12-10 定）

> 对齐 Compose Material3 Slider：受控 Value + OnValueChange/OnValueChangeFinished、Steps 离散档位、轨道点击跳转+拖动、键盘方向/Page/Home/End、语义 ProgressBarRangeInfo + SetProgress 与 UIA RangeValue 模式。

- [x] `SliderNode`（Core）：拖动/点击、档位吸附、键盘、禁用、语义接线
- [x] `ProgressBarRangeInfo`/`SetProgress` 语义键 + Peer 的 IRangeValueProvider（Core/Rendering）
- [x] `SliderElement`（Declarative）+ Demo 滑杆区
- [x] 测试：拖动值与完成回调、档位吸附、键盘步进、禁用、RangeValue 读写；全量 534（Core 385 / Declarative 40 / Rendering 98 / Pixel 11）

---

#### M36 进度指示器 Linear/Circular Progress（2026-12-10 定）

> 对齐 Compose Material3 LinearProgressIndicator/CircularProgressIndicator：确定型按分数 0..1 绘制、语义 ProgressBarRangeInfo（0..1，只读 RangeValue）；不确定型（Progress=null）由帧时钟驱动相位动画（仅在有钟且不确定时运行，转确定即停）。新增 Core `StrokeArcOp` 弧线原语（0°=3 点钟、顺时针为正）支撑圆弧。

- [x] `StrokeArcOp` + DrawScope 弧线 API 与后端重放（Core/Rendering）
- [x] `LinearProgressNode`/`CircularProgressNode`（Core）：确定/不确定、钳制、语义接线
- [x] `LinearProgressElement`/`CircularProgressElement`（Declarative）+ Demo 进度区
- [x] 测试：确定填充比例、弧扫掠角、不确定相位推进、语义有无、RangeValue 只读；像素测弧线落点（2026-12-10 复核纠正：Avalonia/Skia 端点参数化经隔离实验确认四种标志组合均正确，此前"不稳定"系未提交实验的调用方误用；后端已改回正确映射的 ArcTo，大弧分支有 0.75 像素测试覆盖）；全量 542（Core 390 / Declarative 40 / Rendering 100 / Pixel 12）

---

#### M37 标签页 Tab/TabRow（2026-12-10 定）

> 对齐 Compose Material3 Tab/TabRow（SecondaryTabRow 形）：Tab 受控 Selected + OnClick，选中底部 accent 指示条、聚焦描边；TabRow 行排 + SelectableGroup 语义；Space/Enter 与方向键焦点导航走现有焦点体系（漫游式 roving tabindex 不做，本期每 Tab 均可 Tab 聚焦）。

- [x] `TabNode`/`TabRowNode`（Core）：选中指示、点击/键盘激活、语义 Selected 与选择分组
- [x] `TabElement`/`TabRowElement`（Declarative）+ ChildrenOf 子节点枚举
- [x] 测试：点击/键盘激活、界外抬起不激活、禁用、语义选中与 UIA SelectionItem；Demo 标签页区；全量 548（Core 395 / Declarative 40 / Rendering 101 / Pixel 12）

---

#### M38 按钮 Button（2026-12-10 定）

> 对齐 Compose Material3 Button 三变体（Filled/Outlined/Text）：内容居中子节点 + Clickable 按下/抬起激活 + 焦点 Space/Enter；悬停/按下底色反馈（专用观察节点触发重绘）、聚焦描边、禁用灰显；语义 Role=Button（OnClick 由 Clickable 自动抄入，UIA Invoke 可用）。

- [x] `ButtonNode` + `ButtonVariant`（Core）：三变体绘制、悬停/按下反馈、禁用
- [x] `ButtonElement`（Declarative）+ ChildrenOf 子节点枚举
- [x] 测试：点击/键盘激活、界外抬起、禁用、三变体绘制差异、按下态底色、UIA Button/Invoke；Demo 按钮区；全量 555（Core 401 / Declarative 40 / Rendering 102 / Pixel 12）

---

#### M39 下拉菜单 DropdownMenu（2026-12-10 定）

> 对齐 Compose Material3 DropdownMenu：锚点按钮 + 浮层菜单（复用 PopupNode 的模态/外点关闭/Escape）；菜单项 MenuItem 可点击、悬停底色、焦点 Space/Enter 激活，打开时首项自动聚焦、方向键靠默认焦点搜索导航。DropdownMenuNode 本体只占锚点尺寸，菜单溢出绘制与命中（命中测试递归越界子节点）。

- [x] `MenuItemNode`/`DropdownMenuNode`（Core）：打开沿聚焦首项、菜单置于锚点下方
- [x] `MenuItemElement`/`DropdownMenuElement`（Declarative，合成 PopupElement）+ ChildrenOf
- [x] 测试：菜单项激活/禁用、菜单落位锚点下方、本体尺寸只占锚点、UIA Invoke；Demo 下拉区；全量 560（Core 404 / Declarative 41 / Rendering 103 / Pixel 12）

---

#### M40 对话框焦点陷阱 FocusTrapping（2026-12-10 定）

> 对齐 Compose Dialog 的模态焦点行为（Popup 本身不陷阱）：PopupNode 新增 FocusTrapping——打开沿记住此前焦点并把焦点给首个可聚焦后代、Tab/Shift+Tab 在浮层内循环（消费、不逃逸）、关闭沿恢复原焦点。菜单等场景不开启则行为不变。

- [x] `PopupNode.FocusTrapping`：打开/关闭沿焦点进出、Tab 循环（Core）
- [x] `PopupElement.FocusTrapping` 透传（Declarative）+ Demo 对话框开启
- [x] 测试：Tab 循环不逃逸、Shift+Tab 反向环绕、打开沿聚焦与关闭沿恢复、未开启时 Tab 照常逃逸；全量 564（Core 407 / Declarative 42 / Rendering 103 / Pixel 12）

---

#### M41 只读下拉选择器 ExposedDropdown（2026-12-10 定）

> 对齐 Compose Material3 ExposedDropdownMenuBox 的只读形：锚点为输入框样选择头（当前值文本 + ▾/▴ 箭头），点击/Space/↓ 展开、选项点选回写并关闭（复用 M39 菜单合成）；锚点语义 Role=DropDownList + Expanded + OnExpand/OnCollapse（UIA ComboBox + ExpandCollapse）。可编辑过滤形（输入过滤选项）不在本期。

- [x] `ExposedDropdownAnchorNode`（Core）：绘制框/值/箭头、点击与键盘展开意图、语义接线
- [x] `ExposedDropdownElement` + 锚点元素（Declarative，合成锚点 + Popup 菜单）+ ChildrenOf
- [x] 测试：锚点量测/激活/方向键、Expanded 语义与 ExpandCollapse、UIA ComboBox、集成点选回写；Demo 选择器区；全量 571（Core 412 / Declarative 43 / Rendering 104 / Pixel 12）

---

#### M42 复选框三态 Indeterminate（2026-12-10 定）

> 对齐 Compose Material3 Checkbox 的 ToggleableState 中间态：`CheckboxNode.Indeterminate` 时语义为 Indeterminate、动画值停在 0.5、绘制 accent 半透填充 + 白色横杠；从中间态激活报告 true（同 Compose）。ToggleNode 抽出状态/动画目标虚方法供子类覆写，Switch/Radio 不变。

- [x] `ToggleNode` 虚方法抽出 + `CheckboxNode.Indeterminate`（Core）
- [x] `CheckboxElement.Indeterminate`（Declarative）
- [x] 测试：中间态语义/动画值/横杠绘制、激活报告、UIA Toggle Indeterminate；Demo 父子全选三态演示；全量 573（Core 413 / Declarative 43 / Rendering 105 / Pixel 12）

---

#### M43 双端滑杆 RangeSlider（2026-12-10 定）

> 对齐 Compose Material3 RangeSlider：双拇指区间受控值（Start/End 不交叉、钳到值域并按 Steps 吸附），拖动按落点就近选拇指、交叉时停在另一拇指处；每拇指独立语义（RangeInfo 分别为 (Start,Min,End) 与 (End,Start,Max)、各自 SetProgress/键盘方向键），同 Compose 的双拇指 semantics 拆分。

- [x] `RangeSliderNode`（Core）：双拇指拖动/键盘/吸附/语义拆分（Slider 吸附逻辑抽共用；两拇指各为内部子节点，避免同节点双语义键冲突）
- [x] `RangeSliderElement`（Declarative）
- [x] 测试：就近选拇指拖动、不交叉钳制、双拇指键盘与语义 SetProgress、档位吸附、禁用、语义树构建回归；Demo 区间滑杆；全量 581（Core 421 / Declarative 43 / Rendering 105 / Pixel 12）

---

#### M44 可编辑下拉选择器 EditableExposedDropdown（2026-12-10 定）

> 对齐 Compose Material3 ExposedDropdownMenuBox 的可编辑形（输入框内编辑、展开过滤列表、选定回写）：选择头为真实文本框 + 尾随展开箭头；输入变化即过滤展开中的选项（子串、忽略大小写）；点击选项/Enter 提交过滤首项（无匹配时提交原文）；↓/点击箭头展开；打开沿聚焦首项（复用 DropdownMenuNode）。只读形（M41）保留不动。

- [x] `EditableDropdownAnchorNode`（Core）：内嵌 TextField 输入、箭头点击展开、输入/展开意图、语义 DropDownList + EditableText
- [x] `EditableExposedDropdownElement`（Declarative）：合成锚点 + Popup 菜单（按输入过滤选项）
- [x] 测试：输入过滤、点击选项回写、Enter 提交、箭头展开、禁用、UIA ExpandCollapse；Demo 可编辑选择器区；全量 588（Core 426 / Declarative 44 / Rendering 106 / Pixel 12）

---

#### M45 数值步进框 NumericUpDown（2026-12-10 定）

> 对齐 WinUI `NumberBox`（Compose 无同名组件，API 取受控值模型）：选择头形态为「文本框 + 右侧上下双箭头」；Value 受控、Min/Max 钳制、Step 步长（默认 1）；文本可直接编辑（解析失败回退、Enter/失焦提交）、↑/↓ 键与箭头点击步进、PageUp/PageDown 大步（10×Step）；语义同 Slider：Role=Slider + ProgressBarRangeInfo + SetProgress（UIA RangeValue），文本经内嵌字段。

- [x] `NumericUpDownNode`（Core）：内嵌 TextField 编辑、双箭头步进、键盘步进、钳制、语义接线
- [x] `NumericUpDownElement`（Declarative）
- [x] 测试：箭头步进/到界、键入解析提交、非法文本回退、禁用、RangeValue 读写；Demo 数值框区；全量 594（Core 431 / Declarative 44 / Rendering 107 / Pixel 12）

---

#### M46 日期选择器 DatePicker（2026-12-10 定）

> 对齐 WinUI `CalendarDatePicker` / Compose Material3 DatePicker 的只读选择形（Compose 无同名只读选择头，以 ExposedDropdown 形态承载）：选择头显示当前日期 + 日历箭头，点击/Space/↓ 展开月历浮层（复用 Popup）；月历 7 列网格（周一起）、上下月补位灰显、今天圆点标记、方向键格间导航（跨月自动翻页选中）、点选回写并关闭；语义容器 CollectionInfo + SelectableGroup、每格 CollectionItemInfo + Selected。

- [x] `DatePickerNode`（Core）：选择头、月历网格量测/绘制、翻月、方向键导航、语义集合接线
- [x] `DatePickerElement`（Declarative）：合成选择头 + Popup 月历
- [x] 测试：展开/点选日期、方向键跨月、翻月、今天标记、集合语义、禁用；Demo 日期区；全量 602（Core 438 / Declarative 45 / Rendering 107 / Pixel 12）

---

#### M47 时间选择器 TimePicker（2026-12-10 定）

> 对齐 WinUI `TimePicker`：选择头显示当前时间 + 时钟箭头，点击/Space/↓ 展开时分步进面板（复用 Popup）；面板两列（时/分各上下箭头）、分钟按步长对齐、小时 0–23/分钟 0–59 回绕；焦点在时/分两列间移动，↑/↓ 按当前列步进；值受控 `Value`（`TimeOnly`），选定回写并关闭。日期选择器（M46）保留不动。

- [x] `TimePickerNode`（Core）：选择头、时分步进面板、回绕步进、语义
- [x] `TimePickerElement`（Declarative）：合成选择头 + Popup 面板
- [x] 测试：箭头/方向键步进与回绕、分钟对齐、禁用、集成点选回写；Demo 时间区；全量 608（Core 443 / Declarative 46 / Rendering 107 / Pixel 12）

---

#### M48 进程健康度检查（2026-12-10 定）

> 背景：桌面验收时旧 Demo 进程曾假死（窗口在但无响应），重启命令的多个后台 shell 叠加更难分辨真假。新增一次性诊断能力：`--health` 命令行分支枚举同名进程、检查 Responding 与主窗口标题，输出可判定结论（健康/无响应/未运行）；同时保留 PowerShell 一行枚举作交叉验证。工具仅用于本地验收，不进产品路径。

- [x] Demo 与 AppDemo 的 `--health` 分支（枚举同名进程并报告）
- [x] 实际运行一次，记录当前两个应用的健康状态；全量 608（Core 443 / Declarative 46 / Rendering 107 / Pixel 12）

---

#### M49 对话框真模态收尾（默认按钮）（2026-12-10 定）

> 对齐 WinUI/Compose Dialog 的默认动作语义：`ButtonNode.IsDefault` 标记默认按钮（双描边绘制）；`PopupNode` 陷阱开启时，Enter 在浮层内优先触发默认按钮（未设默认按钮则走焦点按钮既有激活），Escape 仍关闭；打开沿优先聚焦默认按钮。菜单等非陷阱场景行为不变。

- [x] `ButtonNode.IsDefault` + `PopupNode.DefaultButton` Enter 转发（Core）
- [x] `ButtonElement.IsDefault` / `PopupElement.DefaultButton`（Declarative）
- [x] 测试：Enter 触发默认按钮、禁用默认按钮不触发、Escape 优先、打开沿聚焦默认按钮；Demo 对话框补默认按钮；全量 613（Core 447 / Declarative 47 / Rendering 107 / Pixel 12）

---

#### M50 SVG 式路径数据能力补全（2026-12-10 定）

> 对标 Compose 的矢量模型三层：`PathNode`（对应 SVG `d` 的 19 条命令，绝对/相对成对）+ `PathParser`（`ParsePathString`）；容器 `ImageVector`（Viewport + 组树：组变换/透明/裁剪路径，路径填充/描边属性与 `fill-rule`）；渲染经后端 `StreamGeometry` 回放（含已复核正确的 `ArcTo` 端点参数化）。坐标用 `double`（框架惯例，Compose 为 `float`）。与 Compose 的差异：弧标志按 SVG 规范读单字符（Compose 读浮点，兼容但不支持无分隔粘连写法）；不做完整 SVG 文档解析（`rect/circle/use/defs` 等须离线转路径数据，Compose 亦然）；`trimPath` 与渐变刷填充暂缺，留扩展点。

- [x] Core：`PathNode` 命令族 + `PathParser`（隐含重复、紧凑写法、弧粘连标志）与 `FillPathOp/StrokePathOp/PushPathClipOp`、`DrawScope.FillPath/StrokePath/PushPathClip`
- [x] Core：`VectorImage/VectorGroup/VectorPath` + `VectorImageBuilder` + `VectorImageNode`（Stretch/Tint/内容描述）
- [x] Backend：路径数据 → `StreamGeometry` 回放（相对命令、反射控制点、弧、填充规则、几何裁剪）
- [x] Declarative：`VectorImageElement` + 工厂创建/更新同步；Demo 图标区（多尺寸/Tint/组变换与裁剪示例）
- [x] 测试：解析器全命令与边界、构建器树结构、节点绘制指令、像素（填充/描边/EvenOdd 镂空/反射曲线/组裁剪）；全量 647（Core 472 / Declarative 49 / Rendering 107 / Pixel 19）

---

#### M51 Brush 画刷抽象（2026-12-10 定）

> 对标 Compose 的 `Brush`：密封层次的不可变数据——纯色 `SolidColor`、线性/径向/扫掠渐变（颜色列 + 可选色标 + `TileMode`），工厂方法 `Brush.LinearGradient/HorizontalGradient/VerticalGradient/RadialGradient/SweepGradient/Solid`；梯形坐标为形状本地像素偏移（原点在被填形状 bounds 左上），哨兵值：分量 `+∞` 解析为 bounds 宽高、径向/扫掠中心 NaN 解析为中心、半径 `+∞` 解析为 min/2（同 Compose）。统一替换绘制指令的颜色载荷：`FillRoundedRectOp/StrokeRoundedRectOp/StrokeArcOp/DrawPathOp/FillPathOp/StrokePathOp` 改携 `Brush`，删 `FillLinearGradientOp` 特例（越界发光改走通用线性渐变）；`DrawScope` 保留 Color 重载内部转纯色。`VectorPath.Fill/Stroke` 升为 `Brush?`，组/路径透明度经 `Brush.WithAlpha` 连乘到各色标。文本仍携 `Color`（与 Compose `TextStyle.brush` 的差距单记）。后端映射：纯色走缓存的不可变画刷，渐变按形状 bounds 解析为相对分数构造 Avalonia `LinearGradientBrush/RadialGradientBrush/ConicGradientBrush`，`TileMode.Clamp→Pad、Repeated→Repeat、Mirror→Reflect、Decal→Pad`（Avalonia 无 Decal，近似差异记录在案）。扫掠以 Conic 的 Angle 对齐 Compose"3 点钟起扫"约定并像素验证。

- [x] Core：`Brush` 层次（SolidColor/三渐变）+ 工厂与校验 + `WithAlpha`；绘制指令与 `DrawScope` 改携 Brush，老的 Color 重载保留
- [x] 越界发光与全部调用方改走通用渐变；`VectorPath` 与构建器填充/描边升为 Brush
- [x] Backend：bounds 解析 + 三类 Avalonia 渐变回放与缓存
- [x] 测试：工厂默认与校验、alpha 连乘、既有指令断言迁移、像素（线性/径向/扫掠朝向/渐变图标）；Demo 渐变图标；全量 658（Core 480 / Declarative 49 / Rendering 107 / Pixel 22）

---

#### M52 文本 Brush（2026-12-10 定）

> 对标 Compose 的 `TextStyle.brush`：`TextStyle` 新增可空 `Brush`（非空时压过 `Color`，经 `EffectiveBrush` 解析），`DrawTextOp` 改携 `Brush`，`DrawScope.Text` 加 Brush 重载（Color 重载内部转纯色保留）；`ITextLayout.Draw` / `ITextDrawingContext.DrawTextLayout` 加 Brush 默认实现（纯色回退颜色路径，渐变由后端覆盖否则明确抛错）。后端：纯文本布局在绘制阶段以新鲜 `FormattedText` 挂解析后的渐变刷（bounds 取布局尺寸，单条缓存避免逐帧整形；绝不先测宽再画，避开已实测的已测量 FormattedText 丢字坑）；带 span 的 AnnotatedString 与字距/基线位移路径仍在绘制阶段抛 `NotSupportedException`（与既有 span 颜色覆盖限制同级，样式应在整形时设定）。`TextNode`/`TextFieldNode` 绘制改用有效画刷；chip 类内部小字（勾选标记/箭头字形）保持 `Color` 路径。

- [x] Core：`TextStyle.Brush` + `EffectiveBrush`；`DrawTextOp`/`DrawScope.Text` 改携 Brush；`ITextLayout`/`ITextDrawingContext` Brush 默认实现；TextNode/TextField 改用有效画刷
- [x] Backend：`AvaloniaTextLayout.DrawToBrush`（新鲜 FormattedText + 单条缓存）与 `DrawReplay`/`TextDrawingContext` 接线
- [x] 测试：样式解析、绘制指令携带、像素渐变文本（左右端色偏）；Demo 渐变文本行；全量 661（Core 482 / Declarative 49 / Rendering 107 / Pixel 23）

---

#### M53 WinUI3 Fluent 主题对齐与主题切换（2026-12-10 定）

> 对标 WinUI3 的 `ThemeDictionaries`（Light/Dark，随系统强调色派生）：新建 `UiTheme` 色板（值逐项转录自 `Common_themeresources_any.xaml` 的 Default=Dark 与 Light 段，`AccentFillColor*`/`AccentTextFillColor*` 由基色经明度派生，Windows 算法近似）+ `ThemeAmbient` 快照环境值（控件绘制时读取并登记阶段观察，切换主题自动失效重绘）+ `ReactorHost.Theme` 出入口。控件样式对齐 WinUI3：第一/标准/ subtle 三类按钮状态色、边框 1px、圆角 4（`ControlCornerRadius`）、按钮内边距 11,5,11,6、最小高 32；TextBox 内边距 10,5,6,6 与聚焦下边框 2px；Slider 轨道高 4/拇指 20、ToggleSwitch 轨道 40×20 拇指 12、CheckBox 盒 20×20 高 32、ProgressBar 轨道高/圆角按资源、ProgressRing 最小 16、Tab 项最小高 32。HighContrast 暂不实现（其资源为占位红，需系统色解析，单记待办）。

- [x] Core：`UiTheme`（Light/Dark 色板 + 强调色派生）+ `ThemeAmbient` 快照环境值（值相等不通知；`ReactorHost.Theme` 出入口）
- [x] 控件对齐第一批：Button、Toggle 家族（Switch/Checkbox/RadioButton）、Slider/RangeSlider、Progress、TextField、Tab（外加 Scrollbar 主题默认色与越界发光跟主题）
- [x] 控件对齐第二批：Dropdown/ExposedDropdown/MenuItem、NumericUpDown、DatePicker/TimePicker（外加合成菜单面板底/边取主题 Card 色）
- [x] Demo：Light/Dark 切换开关（页首，驱动 `ThemeAmbient` 并同步页面底色与各处文字色）
- [x] 测试：主题切换失效、强调色派生、第一批控件的 WinUI 色板/尺寸断言迁移；全量 679（Core 493 / Declarative 49 / Rendering 113 / Pixel 24）

---

#### M54 弹出层样式修复（2026-12-10 定，用户实测后延期）

> 背景：M53 主题对齐后用户在 Demo 浅色主题实测，菜单/对话框/下拉/日期时间弹出层「半透明巨丑」（截图存档于会话记录）。根因：合成菜单面板（`Reconciler.DropdownChildren`）底色用 `CardBackgroundFillColorTertiary`、Demo 菜单/对话框容器用 `Button`（`ControlFillColorDefault`），均为 6%~8% 不透明度的平面填充色，直接套在浮层上导致背后页面文字透出重影；WinUI 的 Flyout/ContentDialog 底为不透明的 Layer/Acrylic 表面（有背景模糊与投影）。本期只记录，先修非弹出问题（Switch/进度条浅色、Scrollbar 箭头与收缩、CheckBox 对勾、NumericUpDown 浅色、实心按钮文本色、可编辑下拉文本色）。

- [ ] 浮层表面色改为不透明：新增 Flyout/Dialog 表面语义色（如 `SolidBackgroundFillColorQuarternary` 或 `ControlSolidFillColorDefault` 近似 LayerFill），合成菜单面板、Demo 菜单面板与对话框容器统一引用；边框 `CardStrokeColorDefault` 保留，无投影原语期间以边框+不透明底近似 elevation
- [ ] 下拉菜单（DropdownMenu / 只读 ExposedDropdown / 可编辑 EditableExposedDropdown）：条目内边距与最小高对齐 WinUI `MenuFlyoutItem`（padding 12、minHeight 32），选中/悬停底色 Subtle 三级，箭头/文本色随主题；可编辑形输入文本色问题已先行修复（字段样式传播），仅剩列表样式
- [ ] 日期选择器浮层：月历面板不透明底 + 内边距，标题行/星期行/日格层次对齐 WinUI `CalendarView`（选中填充、今天标记、补位灰显已在 M53 走主题色，本期补面板级样式）
- [ ] 时间选择器浮层：步进面板不透明底 + 列间距/箭头区底色对齐 WinUI `TimePicker` flyout
- [ ] 对话框：对齐 WinUI `ContentDialog`——不透明 Layer 底、圆角 8、内边距 24、标题/正文/按钮区布局，默认按钮位置与双描边；Demo 对话框文案/按钮按此重排（默认按钮文本色已先行修复）
- [ ] NumberBox `SpinButtonMode`（Hidden/Compact/Inline）单控件三模式（不拆两个控件，与 WinUI 同款）：Inline 现状已是并排双按钮常显形态；Compact 待本期 Popup 重写后补——右侧堆叠箭头指示字形（E486、12px、距右 8），获焦开浮层（36px 上下双 RepeatButton、按住连发、失焦/外点关）、Popup 表面随本期浮层样式统一

---

#### M55 Node 内部化与简单控件去 Node 化（2026-12-10 定）

> 方向（用户定）：`Node` 不暴露给库使用者；库内不太复杂的控件不为每个控件维护一个专属 Node 类，改由通用容器节点 + 修饰符链组合（布局/绘制/指针/键盘/语义各归其 modifier 节点，动画状态由绘制修饰符节点持有，工厂负责组装与更新接线）。须保留专属 Node 的：`TextFieldNode`（编辑状态机）、`LazyListNode`/`LazyGridNode`/`LazyStaggeredGridNode`/`PagerNode`（窗口物化量测）、`CalendarGridNode`/`TimePickerPanelNode`（管理子节点集合）、`ScrollNode`、`PopupNode`（布局级状态机）。

- [x] Node 内部化：`Node` 及其子类、`NodeFactory`/`Reconciler`/`ComponentEngine`/`INodeMutator` 改 internal（程序集间经 `InternalsVisibleTo`），公开面收敛为 `ReactorHost` + Declarative 元素/组件 + Core 数据类型（Color/Brush/TextStyle/状态对象/修饰符描述符）；`ReactorHost.Root`/`ComponentEngine.Root` 的 Node 返回一并隐藏
- [x] Toggle 家族去 Node 化（试点）：删除 `ToggleNode`/`SwitchNode`/`CheckboxNode`/`RadioButtonNode`，改为容器节点（新 `NodeKind.Toggle` 防跨型复用）+ 开关绘制修饰符（持有弹簧/悬停动画值）+ Clickable/Focusable/Semantics/键盘触发/观察节点组合，工厂组装更新（`ToggleControl.Create/Update`）；行为与测试迁移（指针/键盘/三态/悬停动画/语义不变），全量 683 个测试无回归
- [x] Button 去 Node 化：容器 Box 居中 + 内边距/最小高布局修饰符 + 绘制修饰符（变体状态色/默认按钮双描边）+ 观察/键盘节点组合（新增通用 MinSizeModifierNode 对应 Compose defaultMinSize；PopupNode.DefaultButton 改为绘制节点类型）
- [x] Tab/TabRow、MenuItem 去 Node 化：行排容器 + 内边距/最小高 + 绘制修饰符（指示条/Subtle 底色）组合（Tab=Box 居中容器+绘制节点，TabRow=RowLayout 容器+SelectableGroup 语义，MenuItem=RowLayout 居中容器+绘制节点；新 NodeKind.Tab/TabRow/MenuItem）
- [x] Progress 去 Node 化：固定尺寸容器 + 绘制修饰符（相位动画值由绘制节点持有）
- [x] Slider/RangeSlider 去 Node 化：指针拖动修饰符 + 绘制修饰符 + 双拇指子容器定位布局修饰符（拇指子容器改为通用容器+Focusable/键盘/Semantics 钉住，定位由 RangeThumbLayoutModifierNode 布局修饰符负责）
- [x] Scrollbar 去 Node 化：绘制/指针修饰符共享展开与连发状态，量测退化为容器尺寸约束或布局修饰符（量测与绘制合一为 ScrollbarDrawModifierNode 布局+绘制双修节点）
- [ ] 弹出层选择头收尾：`DatePickerNode`/`TimePickerNode`/`DropdownMenuNode` 薄包装改为元素合成（消一层 Node），选择头绘制节点化（与 M54 弹出样式同期）

---

#### M56 InteractionSource 与功能/视觉分层（2026-12-10 定，待审方案拍板后实施）

> 决策（用户定）：纠正 M55「每控件一个专用绘制修饰符」的做法，对齐 Compose 的功能/视觉分层。
> - **功能元素**：产生状态、响应事件、改变行为（输入、焦点、语义、滚动、激活）；判据：读输入、写状态、可被他人观察。
> - **视觉元素**：只消费参数 + 状态快照绘制，无事件处理、无回调（背景、边框、裁剪、焦点环、图层变换）。
> - **几何元素**：只变量测/摆放（Padding/Size/MinSize/FillMax/Offset），已通用、不变。
> - 状态单向流：功能层生产快照状态 → 视觉层绘制时读取。`InteractionSource`（快照布尔三态：悬停/按下/聚焦，只读公开、写入限库内；由 `Clickable` 写入悬停按下、焦点变化转写聚焦）是功能↔视觉的唯一通道，控件工厂只负责组装（建 source、递给功能节点与视觉解析器）。
> - 目标：消灭全部 `*DrawModifierNode` 专用类。简单控件（Button/Tab/MenuItem）拆为通用件拼装（StatefulBackground/StatefulBorder/FocusRing + 通用 KeyActivate）；自定义几何控件（Toggle/Slider/RangeSlider/Scrollbar/Progress）收敛为通用 CustomDraw 节点 + 纯状态持有对象（视觉状态合法，指针跟踪与激活逻辑移出到参数化通用功能节点）。
> - 用户自研控件样式时全是现成积木：功能件接交互、视觉件配颜色规则、新几何写一段绘制委托，不再需要也不应有 per-control 专用节点类。
>
> 待办（审全库后细化，拍板后逐项实施、逐个提交）：
> - [x] InteractionSource 快照对象 + Clickable 写入（Enter/Exit/Press/Release/Cancel 与移出清按下）+ Focusable 聚焦转写
> - [x] 通用视觉件：StatefulBackground（填充解析委托）、StatefulBorder（边框解析委托）、FocusRing（焦点双环）、CustomDraw（绘制委托 + 纯状态持有）
> - [x] 通用功能件：KeyActivate（Space/Enter 激活，Enabled+回调属性）、PointerHandler（指针事件委托转发）
> - [x] Button/Tab/MenuItem 拆解为通用件拼装，PopupNode.DefaultButton 改走句柄
> - [ ] Toggle/Slider/RangeSlider/Scrollbar/Progress 改通用 CustomDraw + 状态对象，参数化通用拖动功能节点
> - [x] 保留型复杂节点（TextField/Calendar/Time/Numeric/Dropdown 头/Popup）内的观察节点自跟踪改走 InteractionSource 或保留并说明
> - [x] 删除全部 *DrawModifierNode 与对应 *Observe/*Key 兄弟类，测试迁移，全量绿 + Demo 目视

#### M59 进度环与 WinUI 对齐的完全 composition 动画（2026-12-10 探索记录，待用户批准实施）

> 背景：圆形不确定型当前跟随 ModernWpf 托管替代实现（扫掠固定 160°、CompositionRef 服务端刚性旋转，
> UI 零通知）。WinUI 原版弧长是变化的：2s 周期内旋转 900°，弧长 0→180°→0
> （`ProgressRingIndeterminate.cpp`：旋转关键帧 `:289-295`、TrimEnd `:302-307`、TrimStart `:314-320`、
> 双形状中点交替 `:186-205`/`:271-284`；其 CubicBezier(0.167,0.167,0.833,0.833) 控制点共线，等效线性）。
>
> 探索结论：
> - WinUI 式「几何 TrimStart/TrimEnd 关键帧 + 容器旋转」无法 1:1 落地：Avalonia 12.2.1 公开面没有
>   CompositionEllipseGeometry/SpriteShape/Trim 属性（NuGet XML 与本地源码均无命中，仅 WinRT interop idl 有）。
> - `CompositionRef` 只能动画视觉属性（Opacity/RotationAngle/Translation/Scale），表达不了几何弧长变化。
> - 可行路径：专用 `CompositionCustomVisualHandler` 在合成线程逐帧重绘弧——Handler API 齐备
>   （`CompositionNow`、`RegisterForNextAnimationFrameUpdate`、`OnAnimationFrameUpdate`、`Invalidate`，
>   见 `CompositionCustomVisualHandler.cs:22,67-97`；`FrameStatsOverlayHandler` 已是同模式先例，
>   `FrameStatsOverlay.cs:148-181`）。相位公式 = WinUI progress-bound 关键帧的解析展开：
>   周期 2000ms、旋转 900°/周期、前半 TrimEnd 线性 0→0.5、后半 TrimStart 线性 0→0.5，
>   周期始末零长弧无缝循环。绘制在 UI 线程只下发参数（半径/描边/颜色/启停，经快照引用+消息，
>   同 `NodeContentHandler.cs:46-61` 模式），相位纪元由 Handler 在合成线程首次激活时记录。
> - 挂接点：`CompositionNodeVisual` 增加懒创建的 spinner 子视觉（仿 `_contentVisual`/`_overlayVisual`，
>   `CompositionNodeVisual.cs:410-436`），`SyncChildren`（`:282-321`）把它排在自内容之后、覆盖层之前；
>   Core 侧 spinner 激活时快照只录轨道全圆。前景弧端帽按 WinUI 用 Round（端点参数化 ArcTo，
>   与 `DrawReplay.cs:170-217` 同约定；确定型快照弧端帽现状为默认平头，不在本项变更）。
> - 代价/风险：可见期间合成器以显示刷新率持续产帧（与 WinUI composition 动画同等，GPU 侧）；
>   每帧重绘一段小弧成本低；相位按墙钟走（遮挡/最小化不冻结，与 WinUI 一致）；像素测试需可控时钟
>   （Handler 需留测试时间钩子，headless ServerNow 不可控）。
> - 被否备选：形状视觉 1:1 移植（API 不存在）；刚性旋转 + UI 低频重录 morph（线程混合，不算完全 composition）；
>   纯相位 UI 逐帧重录（非 composition）。
>
> 待办（批准后实施）：
> - [ ] `ProgressRingSpinnerHandler`：相位公式纯函数（角度/扫掠随相位）+ Handler 自注册逐帧重绘
> - [ ] `CompositionNodeVisual` spinner 子视觉挂接与 SyncChildren 排序、参数下发与启停同步
> - [ ] Core：spinner 激活时快照只画轨道；相位兜底改 WinUI morph 公式（无渲染层/测试一致）
> - [ ] 测试：公式端点连续性单测 + 像素测试（可控时钟钩子）+ 全量绿 + Demo 目视手感

#### M60 增量遍历：小节点更新不触发整棵树重算（2026-12-10 定，用户批准按序实施）

> 目标：单点更新只沿脏路径工作。现状三处整树重算：
> 1. 绘制同步：任一绘制失效冒泡到根后 `UpdateTree` 全树遍历，每节点执行 `UpdateVisual`（含多次 Find/列表分配），
>    仅重录一步有新旧跳过（基线诊断：空闲 Demo 每 flush 仅 5 节点重录、全树到访）。
> 2. 摆放：`ArrangeOverride` 无条件全树 Place；`PlaceAt` 位置未变也执行摆放闭包（`Node.cs:330-336`）。
>    量测已准增量（缓存命中跳过），不动。
> 3. 重组：任一 `UseState` 写入触发根组件整树 Render + 全树协调（`ComponentEngine.cs:87-98`）；
>    框架目前只有根组件形态（无组件元素，嵌套的唯一入口是方法返回 Element），作用域化需成对引入
>    组件元素 + 每组件 RenderContext + 脏组件调度 + 子树协调入口。
>
> 步骤（逐项提交、逐项验证）：
> - [x] 第一步 绘制同步剪枝：Node 增子树视觉脏标记（失效冒泡/量测重跑/摆放移位置位），
>   `CompositionNodeTree.Update` 干净子树整棵剪掉（Popup 节点不剪，保证 SyncPopup 每趟）
> - [x] 第二步 摆放剪枝：`PlaceAt` 在位置未变且子树摆放合法时跳过闭包下钻
> - [x] 第三步 重组作用域：引入组件元素与每组件时钟/状态槽，状态写只重渲染所属组件子树
> - [x] 诊断对比：同场景 [rates]/[nodetree] 遍历计数与帧率前后对照，记入进度日志
>
> 已有可复用骨架：三阶段失效冒泡（InvalidationPhase）、量测约束缓存、语义指纹跳过、draw flush 合并、
> 纯视觉下沉 composition（M58/M59）。

#### M57 Clock 归位与测试注入收敛（2026-12-10 定，按 Compose Choreographer 模式）

> 决策（用户定）：时钟是宿主运行时服务（Recomposer/Choreographer），可替换它做测试即可，
> 不应由每个状态对象携带（现状五处 State 各存一份 `_clock`、空钟回退散落各动画方法；
> `ToggleState.Clock` 等可写属性实际从未中途修改，是假可变；唯一真迁移在 ScrollBehavior 转写）。
> - `Animatable` 创建时可选绑定时钟（执行环境的一部分，对应 Compose 的 frame clock 由运行时按组合作用域供给）；
>   `AnimateTo` 时钟参数改可选、缺省用绑定钟、仍无钟则直接落位，空钟回退收敛到 Animatable 一处；
>   hooks 创建 Animatable 时绑 RenderContext 的时钟（ComponentEngine 持有、可替换测试时钟）。
> - 各 State/Behavior 删除 `_clock` 字段：动画只调 `AnimateTo(target, spec)`；需要帧时间循环的
>   （Scrollbar 连发/收缩倒计时、滚动飞行、Pager 吸附、TextField 光标闪烁）从所属 Animatable 的绑定钟取；
>   `ScrollBehavior` 构造时把钟绑进 `ScrollState.Animatable` 与回弹效果，不再自存、换绑时经绑定传播；
>   `LazyListState.ScrollToItem`/`PagerState` 的时钟参数删除（用已绑定钟）。
> - 同步审同类「为测试而泄漏」的注入线并收敛：剪贴板提供者不再穿过选择头/NumericUpDown 构造器
>   （工厂组装后经内部属性设到内嵌字段，引擎层仍是可替换点）；`ITextShaper` 在工厂边界注入（组装服务，
>   非状态字段）保留；调度器与呈现器覆盖等宿主级可替换点保留。
>
> 待办（逐项实施、逐个提交）：
> - [x] Animatable 绑定钟 + AnimateTo 可选时钟（无钟落位）+ hooks 绑定上下文时钟
> - [x] Toggle/Slider/RangeSlider/Scrollbar/Progress 状态对象删钟字段
> - [x] ScrollBehavior/回弹效果/LazyList/Pager 时钟传播改绑定式
> - [x] TextField 光标闪烁与 StateTransition/过渡的钟改绑定式
> - [x] 剪贴板提供者去构造器穿线（工厂组装后设置）
> - [x] 全量测试 + Demo 动画冒烟（弹簧/悬停/飞行/相位/闪烁）

#### M31 文本框密码模式（2026-12-10 定）

> TextField.Password：显示掩码为 •（换行符保留，多行行数不变），光标/选区按真实偏移绘制（掩码后查询同源）；复制/剪切禁用（粘贴照常）；语义 Text/EditableText 只暴露掩码长度，SetText 动作仍写真实值，UIA Value 因而读到掩码。

- [x] Password 显示掩码 + 剪贴板门控 + 语义掩码（Core）与元素属性（Declarative）
- [x] 测试：掩码绘制文本、编辑仍按真实值、复制禁用、粘贴可用、语义掩码；全量 514（Core 368 / Declarative 40 / Rendering 95 / Pixel 11）

#### M71 量测/排列分离（WinUI 模式）迁移（2026-12-11 定，计划待批准后逐阶段实施）

> 决策（用户定，讨论后）：走 WinUI 的测量+排列分离，替代 Compose 式融合量测（量测即定尺寸+放置）。
> 背景：菜单/级联宽度问题反复出现（行顶满要靠 Column Stretch 二趟、MinWidth 传播链、PopupNode 注入三处补丁
> 逐层续命，真实窗口量测与测试量测还不一致）——根因是融合契约下「定宽」必须在量测前发生，而 WinUI 在排列时
> 由期望尺寸汇总自然得到槽宽。简单控件的专用 Node 已移除（M61–M64），迁移面只剩通用策略与叶子节点，成本可控。
>
> 已评估（Scroll 家族无阻碍）：
> - ScrollNode 本就是 ScrollViewer 形状（内容无限轴量测、视口钳制、按偏移平移+Clip，`Scroll.cs:1355`），
>   分离后 ContainerAxis/MaxValue 改由 Arrange 最终尺寸推导，更准；
> - LazyList/LazyGrid/Staggered 的窗口同步、锚修正多趟收敛全在量测期（`LazyList.cs:398`），与 WinUI
>   虚拟化面板在 Measure 期 realize 一致，原样保留；唯一新增规则：Arrange 槽尺寸与量测视口不一致时触发一趟重测；
> - Pager 页尺寸量测期即视口确定值、Scrollbar 比例吃量测期齐备的 MaxValue/视口，均无碍。
> - 真实成本在容器策略（分配决策推迟到排列）与文本叶子（按槽宽重排、溢出语义），与虚拟化无关。
>
> 分阶段（每阶段全量测试 + Demo 冒烟，可独立提交）：
> - [x] 阶段 0 契约设计：MeasureResult 拆 DesiredSize + Arrange(finalSize) 回调；Place 遍历传最终尺寸；
>   量测缓存/失效语义保持不变；
> - [x] 阶段 1 容器策略：Column/Row/Box 的分配与拉伸决策推迟到 Arrange 按最终尺寸计算，删除 Stretch 二趟重测；
>   新增 Grid（Auto/Pixel/Star、跨越、单元格对齐）与 Canvas（Left/Top/Right/Bottom）与 Flex（方向/换行/Grow/Shrink/对齐）策略及声明式入口；
>   命中/绘制空间改排列尺寸逐层扣减层差量（NodeCoordinator.ContentSizeArranged），排列尺寸不清失效保留至下次排列；
> - [x] 阶段 2 叶子：TextNode 排列时按槽宽重排版（槽宽≠量测宽时触发、零/无穷宽保留量测布局，溢出语义同 WinUI）；Image 本按排列 bounds 绘制无碍；TextField 量测多为紧约束、排列宽与量测一致，未做重排（已知限制）；PopupNode 窗口尺寸仍由期望尺寸决定；
> - [x] 阶段 3 Scroll 家族：ScrollNode 视口量改排列推导；Lazy 家族加 Arrange 不一致重测守卫；Scrollbar/Pager 确认（全量回归）；
> - [x] 阶段 4 菜单链路收尾：Column/Row 二趟重测已删，行根靠 Arrange 拉伸顶满；MatchAnchorWidth 保留（语义即 WinUI 父 Presenter 宽前传，改用排列后锚宽）；
>   固有尺寸 API（Min/MaxIntrinsic）保留：现为期望尺寸查询面（策略按轴聚合），菜单定宽不再依赖它，去留后续评估。
>
> 验收：级联菜单等宽顶满 + 纵向滑入、ComboBox 居中/滚动锚、虚拟列表滚动与 BringIntoView、Pager 吸附、Demo 全页冒烟。

---

## 4. 验收命令

```powershell
cd C:\Users\Administrator\work_space\winui3-research\avalonia-reactor
dotnet build
dotnet test
```

---

## 5. 进度记录

| 日期 | 完成项 | 备注 |
|---|---|---|
| 2026-12-04 | 计划建立 | 从 Node 开始，先立项目和依赖 |
| 2026-12-05 | Compose 对齐审计 | 新增 `ComposeAlignment.md`；确认 P1 命中/输入偏差最大；DrawList/布局/Modifier 需决策 |
| 2026-12-05 | P0 / P1 / P3 落地 | 布局改为 `MeasurePolicy`；命中改为路径 + 三趟派发；`Clickable` 改为手势；73 个测试通过 |
| 2026-12-05 | Node → CompositionVisual 渲染架构落地 | 每个 Node 一个主 `CompositionCustomVisual`（后绘制内容用覆盖视觉）；`DrawSelfSections`；`CompositionNodeTree`/`CompositionRoot`；99 个测试通过 |
| 2026-12-05 | P2 坐标与命中逆变换落地 | 新增 `LayoutCoordinates`；`Node.HitTest` 先逆变换到本地再遍历；指针事件按各节点本地坐标派发；114 个测试通过 |
| 2026-12-05 | Composition 输入接线 | `CompositionRoot` 接 `InputTranslator` + `PointerInputEventProcessor`；按下捕获、离开清 hover、捕获丢失补 Cancel；115 个测试通过 |
| 2026-12-06 | P2 内缩/圆角裁剪 | `CompositionClipMapper` 用 `UnsafeAccessor` 写 `CompositionVisual.Clip`，按尺寸/内缩/圆角缓存 `StreamGeometry`；满矩形仍走 `ClipToBounds`；121 个测试通过（含四角不同半径） |
| 2026-12-06 | P2 层模型判定 | 不引入 `LayerNode`/`OwnedLayer`/`LayerPlanner`/`LayerPlan`；`CompositionNodeVisual` 即层，`CompositionNodeTree` 即规划器；`ReactorRoot`/`LayerHost` 保留旧路径 |
| 2026-12-06 | P2 变换原点 | `GraphicsLayer.TransformOrigin` 默认中心，`GetTransformMatrix` 用 `T(-pivot)*M*T(pivot)` 烘进矩阵；命中与渲染共用；旧 `CompositionPresenter` 映射相对原点；125 个测试通过 |
| 2026-12-06 | P4 Modifier 两层模型 | 不可变 `Modifier`/`ModifierNodeElement<T>` 描述符 + 可变 `ModifierNode`（`Host`/`OnAttach`/`OnDetach`/`Reset`）；`ModifierChain.Set` 按描述符相等复用节点；`Element.Modifier` 接入 `NodeFactory`；新增 `DrawModifierNode` 等分派基类；137 个测试通过 |
| 2026-12-06 | P4 Layout modifier 分派 | `Node` 用 `ContentMeasurable` / `LayoutModifierMeasurable` / `MeasureResultPlaceable` 把内容包进 `LayoutModifierNode` 链，intrinsics 走 `ContentIntrinsicMeasurable` / `LayoutModifierIntrinsicMeasurable`；新增 `PaddingModifierNode` / `PaddingElement`；新增 6 个布局 modifier 测试；143 个测试通过 |
| 2026-12-06 | P4 Size/FillMax/Offset | 新增 `SizeModifierNode` / `SizeElement`、`FillMaxModifierNode` / `FillMaxElement`、`OffsetModifierNode` / `OffsetElement`；4 个新测试覆盖固定尺寸、固定 intrinsic、填满父约束、纯摆放偏移；147 个测试通过 |
| 2026-12-06 | P4 intrinsic 折叠 | `TextNode` 不再覆写公开 intrinsic，改为 `Content*Intrinsic*` 钩子，文本 intrinsic 也经过 layout modifier；文本 padding intrinsic 测试补齐；147 个测试通过 |
| 2026-12-06 | P4 NodeCoordinator 链 | 每个 layout modifier 生成一层 `NodeCoordinator`（`Size`/`ContentSize`/`ContentOffset`/`Outer`/`Inner`）；`RecordingMeasurable` 记录内层摆放偏移；命中按 pointer input 所在空间取矩形与原点，输入派发按 `LocalOffset`/`LocalSize` 本地化；新增 7 个 coordinator 测试；154 个测试通过 |
| 2026-12-06 | P4 绘制/裁剪空间 | `DrawScope.SpaceBounds` 随 layout modifier 切换；`Background`/`Border`/`Clip`/`TextNode`/`ImageNode` 使用当前空间；`CompositionClipMapper` 按 clip 空间矩形映射，零内缩的内层 clip 不再退化成整节点裁剪；新增 6 个绘制测试和 3 个渲染裁剪测试；163 个测试通过 |
| 2026-12-06 | P5 动画底座 | 新增 `MonotonicFrameClock`/`WithFrameNanos`、`AnimationVector` 1D~4D、`TwoWayConverter`、`EasingFunctions`、`TweenSpec`/`VectorizedTweenSpec`、`Animatable`（逐帧推进、`SnapTo`/`Stop`/取消、速度按值/秒）；新增手动帧时钟和 11 个动画测试；174 个测试通过 |
| 2026-12-06 | P5 Transition | 新增 `Transition<S>` / `TransitionAnimationState<T,V>`：状态切换从当前值重定向、目标值不变时跳过、全部动画完成后结算 `State`；用代号丢弃旧动画完成回调；新增 6 个测试；180 个测试通过 |
| 2026-12-06 | P5 焦点/键盘 | 新增 `FocusOwner`/`FocusState`/`FocusDirection`/`FocusRequester`/`KeyEvent`/`KeyInputModifierNode`；`Focusable` 扩为 `CanFocus`/`FocusState`/回调/`Requester`，焦点目标移除或隐藏后自动清理；键盘 Initial/Main 两趟 + Tab 默认遍历；`CompositionRoot` 接 `FocusOwner`、`DispatchKey`、指针按下抢 Avalonia 焦点；新增 12 个焦点测试、2 个按键映射测试和 1 个宿主 Tab 测试；203 个测试通过 |
| 2026-12-06 | P5 语义树 | 新增 `SemanticsPropertyKey<T>`/`SemanticsConfiguration`/`SemanticsNode`/`SemanticsOwner`；实现未合并树、合并树、`mergeDescendants`、`clearAndSetSemantics`、每键合并策略和稳定节点 ID；`Semantics` 改为配置式并提供 Name/Value/Role/合并标记；`Focusable`/`Clickable`/`TextNode` 自动贡献语义；`CompositionRoot` 在排列后刷新语义快照；新增 10 个 Core 语义测试和 1 个宿主测试；214 个测试通过 |
| 2026-12-07 | P5 UIA bridge | 新增 Core `ISemanticsBridge` 与 `SemanticsOwner.AddBridge`/`RemoveBridge`（挂接即推送、重复挂接去重）；`FocusOwner.FocusChanged` 让焦点变化直接刷新语义；新增 `AvaloniaSemanticsBridge`/`SemanticsAutomationPeer`/`SemanticsNodePeer`/`SemanticsFormatting`，子 peer 以宿主 `CompositionRoot` 为 Owner 复用屏幕坐标换算，按稳定语义 ID 缓存；角色、名称、AutomationId（TestTag）、启用/焦点状态、`IInvokeProvider`、`SetFocus` 已映射；新增 3 个 Core 桥接测试、1 个焦点事件测试和 5 个渲染 peer 测试；223 个测试通过 |
| 2026-12-07 | P5 生产帧时钟 | 新增 `IFrameScheduler`、`TopLevelFrameScheduler`、`AvaloniaFrameClock`：同一帧唤醒全部等待者、只在有等待者时请求 `TopLevel.RequestAnimationFrame`、时间戳单调钳制、支持取消与 `Dispose`；`CompositionRoot.FrameClock` 延迟创建，首次请求帧时要求已挂到窗口；新增 7 个调度测试；230 个测试通过 |
| 2026-12-07 | P5 文本测量 | 新增 `AnnotatedString`/`AnnotatedRange<T>`/`SpanStyle`/`ParagraphStyle`/`TextDecoration`/`TextMeasurer`/`TextLayoutResult`；span 按字符层叠、`SubSequence` 裁剪平移、Builder 嵌套样式；`TextNode` 改用 `TextMeasurer` 并支持 `AnnotatedText`；新增 `IAnnotatedTextShaper`，Avalonia 后端用 `TextLayout + GenericTextRunProperties` 映射 span，纯文本仍走 `FormattedText`；新增 13 个 Core 文本测试；243 个测试通过 |
| 2026-12-07 | P5 UIA 补齐（一） | 新增 `ToggleableState` 枚举和 `ToggleableState`/`Expanded`/`OnExpand`/`OnCollapse` 语义键（前两者与 Compose 一样无合并策略）；`SemanticsNodePeer` 实现 `IToggleProvider`/`ISelectionItemProvider`/`IExpandCollapseProvider`，开关动作复用 `OnClick`；新增 `SemanticsPeerSnapshot` 比较前后快照并只对变化的名称/状态/标题/ID/边界/开关/选中/展开发 `RaisePropertyChangedEvent`；子节点集合不变时不再重发结构事件；语义节点删除时释放 peer 并断开父链；新增 2 个 Core 语义测试和 5 个渲染 peer 测试；250 个测试通过 |
| 2026-12-07 | P5 文本补齐（一） | 新增 Core `ITextLayoutQuery` 可选能力与 `TextLayoutResult` 查询门面：行数/行首尾/行度量/`GetLineForOffset`/`GetLineForVerticalPosition`/`GetHorizontalPosition`/`GetOffsetForPosition`/`GetBoundingBox`/`GetCursorRect`；后端不支持查询时抛 `NotSupportedException`；`TextNode.LastTextResult` 暴露完整结果；Avalonia 后端带 span 文本复用整形 `TextLayout`，纯文本首次查询时按 `WrapWithOverflow` + 零 `letterSpacing` 惰性建查询布局；`TextMeasurer` 显式拒绝 RTL/BiDi；新增 10 个 Core 查询测试；260 个测试通过 |
| 2026-12-07 | P5 文本补齐（二） | 新增 `AnnotatedString.NormalizedParagraphStyles`（缺口填默认、嵌套逐字段合并、完全重合合并）和构造时的部分重叠校验；`SubSequenceWithoutParagraphStyles` 按段裁剪 span；`TextMeasurer` 把每段 `ParagraphStyle` 合并进 `TextStyle` 后单独整形；新增 Core `MultiParagraphLayout` 纵向堆叠各段并把全局行号/offset 映射到段内，绘制时按段顶边平移原点；`DrawReplay` 通过 `ITextDrawingContext` 适配器绘制多段布局；Avalonia 后端拒绝直接整形多段范围；新增 7 个 Core 逐段测试；267 个测试通过 |
| 2026-12-08 | P5 文本补齐（二）收尾 | `SpanStyle`/`TextStyle` 增加逐 run `letterSpacing`/`baselineShift`；`InlineTextContent`/`Placeholder`/`PlaceholderVerticalAlign` 进入 Core，Builder/裁剪/等值/校验齐全；`ITextShaper`/`IAnnotatedTextShaper` 增加方向重载，`TextMeasurer`/`TextNode` 透传 `LayoutDirection`；新增 `TextRange`/`TextGranularity`/`TextInclusionStrategy`/`TextRangeGeometry`/`ITextLayoutRangeQuery`，提供 word boundary、范围包围盒、范围路径和矩形覆盖范围；Avalonia 后端用自定义 `ITextSource` 预整形逐 run 字距/基线、`DrawableTextRun` 占位框、`TextLine.GetTextBounds` 处理 BiDi 查询；`RectPath` 由 `DrawReplay` 翻译成 Avalonia 几何；新增 11 个 Core 文本/范围测试和 1 个 `RectPath` 重放测试；279 个测试通过 |
| 2026-12-08 | P5 UIA 补齐（二） | 新增 Core `ScrollAxisRange`/`ScrollByAction`/`ScrollToIndexAction`/`CollectionInfo`/`CollectionItemInfo`/`SelectionMode` 及对应语义键；`SelectableGroup` 父子 OR 合并，`ScrollBy`/`ScrollToIndex`/多选动作容器优先，滚动/集合信息重复报错；`Semantics` modifier 增加全部便利属性；`SemanticsNodePeer` 实现 `IScrollProvider`（百分比、视口占比、Small/Large 增量、`SetScrollPercent`，反向滚动取反并夹在 `[0,max]`）与 `ISelectionProvider`（`CanSelectMultiple`、`GetSelection`、最近容器 `SelectionContainer`）；`OnAddToSelection`/`OnRemoveFromSelection` 补齐 UIA 多选动作，未设置时显式报错；`CollectionInfo`/`CollectionItemInfo` 映射到 List/DataGrid/ListItem 控件类型；`SemanticsPeerSnapshot` 增加滚动与选择属性增量事件；新增 4 个 Core 语义测试和 8 个渲染 peer 测试；291 个测试通过 |
| 2026-12-08 | P5 焦点补齐 | 新增 `FocusProperties`（`CanFocus`/`Next`/`Previous`/`Up`/`Down`/`Left`/`Right`/`Enter`/`Exit`）、`FocusPropertiesModifierNode`、`FocusGroupNode`、`FocusRequesterModifierNode`、`FocusEventModifierNode`/`FocusEventNode` 及对应 `ModifierNodeElement` 和 `FocusModifiers` 链式入口；`FocusRequester` 增加 `Default`/`Cancel` 占位值与子树绑定；`FocusOwner` 读取有效属性（外层覆盖内层、只作用于第一个焦点目标子节点），支持 `canFocus=false`、方向自定义/取消、`Enter`/`Exit` 重定向、焦点组优先的二维搜索；新增 `FocusTransaction`，`FocusChanged` 与焦点事件在提交时统一派发，`FocusEventModifierNode` 收到子树聚合状态；`In`/`Out` 保持进入子焦点树/退回最近可聚焦祖先；新增 9 个 Core 焦点测试和 1 个声明层 modifier 测试；301 个测试通过 |
| 2026-12-08 | P2 Composition 像素端到端 | 新增独立测试项目 `Reactor.Rendering.Avalonia.PixelTests`：Avalonia headless 平台 + Skia 放进真实窗口，`CompositionRoot` / `CompositionNodeTree` 走完整合成，从帧缓冲读像素验证子视觉顺序与相对偏移、`ZIndex` 重排、圆角 `Clip`、覆盖视觉（`Border` 盖住子视觉）、`GraphicsLayer` scale/opacity；`PixelReader` 按 `Bitmap.Format` 处理 headless 的 RGBA 与离屏的 BGRA；6 个像素测试；307 个测试通过 |
| 2026-12-09 | P4 单视觉 clip 作用域 | `CompositionNodeVisual` 的主视觉不再承载 `Clip`：有 clip 时自内容拆到独立内容视觉，子节点进入按 modifier 顺序嵌套的 `CompositionContainerVisual` 容器，覆盖内容留在容器外；多个 clip 求交，clip 前的 draw 不再误裁；无 clip 节点仍只有主视觉。单元测试改用 `ClipVisuals`；新增 4 个像素测试（背景在 clip 前不裁、子视觉被裁、覆盖边框不裁、嵌套 clip 交集），并把圆角 clip 像素测试的 modifier 顺序改为 `Clip` 在 `Background` 之前以符合 Compose 语义；312 个测试通过 |
| 2026-12-09 | M4 迁移 Proto 示例 | 新增 `demo/Reactor.Demo` 项目并加入解决方案：`DemoComponent` 用 `ReactorHost` + 声明层 `ContainerElement` / `TextElement` 重建点击计数、重置、进度条和卡片；`DemoWindow` 只负责把根节点交给 `CompositionRoot`、提交后同步和计时器驱动；补齐 `ClickableElement` 描述符和复用测试；313 个测试通过 |
| 2026-12-09 | M4 `--selftest` | 新增确定性 `FixedTextShaper` 与 18 项无 UI 检查：Column 尺寸/摆放、Padding 尺寸/偏移、PointerInputEventProcessor 点击、`Padding(8).Clickable` 与 `Clickable.Padding(8)` 命中区差异、Clip 命中、DrawList 文本/填充/平衡、示例树布局与点击计数；`dotnet run -- --selftest` 可直接作为 CI 步骤 |
| 2026-12-09 | M4 `--screenshot` | `Screenshot` 用 `HeadlessUnitTestSession` + Skia 打开真实 headless 窗口，`CompositionRoot` 完整合成后从 `CaptureRenderedFrame` 导出 PNG；支持 `--screenshot <path>`，默认写当前目录 `demo.png`；已验证输出 900×640 图片 |
| 2026-12-09 | M4 `--layerlab` | 在 headless 窗口里给示例按钮挂 `DrawCounter` + `GraphicsLayer`，连续 24 次同步验证：稳态不重录、只改图层 `Transform` 不重录、显式 `InvalidateDraw` 只重录一次、之后回到稳态；输出 PASS/FAIL 和退出码 |
| 2026-12-09 | M4 `--textbench` | 新增 `TextBench`：headless + Skia 下量整形与绘制终段成本。整形对比 `AvaloniaTextShaper.Create` / 裸 `FormattedText` / 裸 `TextLayout`；绘制在 `RenderTargetBitmap` 的立即 Skia 上下文里量 `DrawText(FormattedText)` / `TextLayout.Draw` / `DrawGlyphRun` / 缩放字形 / 位图 blit / 矩形；附带 5 项正确性检查。实测发现 `FormattedText.Draw` 每次枚举都会重新 `FormatLine`，重复绘制会反复整形，复用 `TextLayout` 明显更便宜 |
| 2026-12-09 | M4 性能数据 | `ComposeAlignment.md` 第 14 节记录 Release 口径：54 字符整形约 159–162us，`TextLayout.Draw` 约 14–15us，`DrawText(FormattedText)` 约 151–156us，`DrawGlyphRun` 约 12.5–13.4us，位图 blit 约 8–11us，矩形约 1.4–2.2us；`--layerlab` 验证层变换 0 次重录、显式失效 1 次；全量 313 个测试（Core 205 / Rendering 83 / Declarative 15 / Pixel 10）+ 18 项 selftest |
| 2026-12-09 | M4 整屏文本实验 | `--textbench` 增加 14px 铺满 1000×1000（9059 字符 / 60 行）：`FormattedText` 每次重画约 5.75–6.01ms，复用整形 `TextLayout` 约 1.80–2.14ms，位图 blit 约 0.52–0.56ms；60 个独立单行节点趋势一致。结论：整屏文本下栅格化成为大头，整形缓存约 3×、位图再 3.5×；2ms/整屏仍在 60fps 预算内，位图缓存继续不做 |
| 2026-12-09 | M6 状态与失效调度 | 新增 `Recomposer` + `IRecomposerScheduler`（同步/手动/Avalonia 帧调度三档）；`SetState` 只标记待办、同批合并成一次组合、组合期写入同批再跑一轮（上限 100）；`ReactorHost` 新增 `CompositionCount`/`HasPendingRecomposition` 并删除旧 `RenderScheduler`；Demo 计时器改走帧调度；新增 9 个 Declarative 测试 + 1 项 selftest（共 19 项），全量 322 个测试（Core 205 / Rendering 83 / Declarative 24 / Pixel 10） |
| 2026-12-09 | M6 快照状态收尾 | Core 新增 `SnapshotState<T>` + `StateObservationTracker`（线程静态帧栈、弱引用按阶段订阅、停止读取自动撤销、`Peek` 无跟踪）；Node 的 measure/arrange/draw/intrinsic 入口接跟踪，缓存命中的测量不更新观察；声明层 `UseSnapshotState` 写入不触发重组合；新增 9 个 Core + 1 个 Declarative 测试，全量 332 个测试（Core 214 / Rendering 83 / Declarative 25 / Pixel 10） |
| 2026-12-09 | 桌面端可见性与输入修复 | 纯文本改走缓存 `TextLayout` 绘制（已测量 `FormattedText` 在桌面 Skia 静默丢字）；`PlacementScope` 按层空间尺寸对齐（内边距内居中不再叠加）；`CompositionRoot.Render` 画透明全幅矩形使组合命中测试能命中宿主、真实鼠标点击恢复（像素/UIA/真实点击三方验证）；`PointerInputChange` 新增 `PointerKind`（鼠标/触摸/笔）经 `InputTranslator` 映射 Avalonia 统一指针类型；全量 333 个测试 |
| 2026-12-09 | Demo 纯净化 | 删除 demo 验收工具文件（`SelfTest.cs`/`Screenshot.cs`/`LayerLab.cs`/`TextBench.cs`/`FixedTextShaper.cs`）及 `Program.cs` 的四个命令行分支，demo 只保留纯 GUI 窗口（`Program`/`App`/`DemoWindow`/`DemoComponent`/csproj 共 5 文件）；性能数据保留在 `ComposeAlignment.md` 第 14 节 |
| 2026-12-09 | M7 命名与组装层 | 声明层 `ReactorHost` 改名 `ComponentEngine`（含可选帧时钟注入参数）；渲染层新增组装类 `ReactorHost`（内部接线调度器/帧时钟/文本整形，只暴露 `View`）；`CompositionRoot` 不变；Demo 改用组装类；全量 333 测试绿，真实鼠标点击验证 |
| 2026-12-09 | M8 动画地基 | 快照系统泛化：观察者抽象（节点/组合订阅共用）、组合阶段位、提交差分共用助手；`Animatable` 背靠 `SnapshotState<T>`（读值即订阅，与 Compose 同构）；引擎组合时开启组合跟踪（值变请求重组）、帧时钟挂到渲染上下文；新增 2 个 Core + 2 个 Declarative 测试，全量 337 个测试 |
| 2026-12-09 | M8 动画钩子与 Demo 改造 | 声明层新增 `UseAnimatable`/`AnimateValueAsState`/`UseTransition` 三钩子（帧时钟由引擎上下文提供，未注入明确报错）；帧调度器跨线程请求收敛回 UI 线程（修复动画续体在线程池上请求帧被吞掉、动画停在第一帧的故障）；Demo 删除定时器脉冲，进度改声明式动画（点击驱动、停稳零渲染，日志实测 13 帧到达目标后停止）；全量 338 个测试 |
| 2026-12-09 | M8 组合显式动画绑定层 | `GraphicsLayer.Animation` 规格字段 + `GraphicsLayerElement` 描述符；`VisualAnimationBinder`（终值先行、显式 `StartAnimation`、重定向起点取当前显示值、未知缓动立即生效兑底）；变换分解抽为 `Decompose`；新增 2 个渲染测试（终值先行 + 缓动映射）；Demo 标题透明度组合层演示（600ms 淡变与恢复桌面实测）；全量 340 个测试 |
| 2026-12-09 | M8 弹簧与重复规格 + 帧调度修复 | `SpringSpec`（临界/欠/过阻尼闭式解、速度连续）与 `RepeatableSpec`/`InfiniteRepeatableSpec`（Restart/Reverse 切片）；绑定器支持重复规格解包（终值按模式计算）；帧调度修复：`Animatable` 续体回 UI 同步上下文、重组调度改渲染优先级同帧结算、帧请求跨线程收敛——实测步进从抖动 17–43ms 收敛为稳定约 31ms（布局动画受 RAF 相位限制两帧一步，纯视觉动画由组合层全速）；新增 6 个 Core 测试，全量 346 个测试 |
| 2026-12-09 | M8 滚动容器 | `ScrollNode` + `ScrollState`（快照背靠动画值）：单子节点无限轴测量、视口钳制、偏移仅失效摆放；拖动跟随（事件时间戳估速）+ 松手惯性飞行（Tween 投影）；声明层 `ScrollElement` 与工厂/协调器接线；修饰符链新增钉住内部节点机制（解决工厂 `Set` 清空节点自带拖动/裁剪节点的故障）；`Node.Invalidated` 事件 + 宿主订阅（纯快照失效也触发重排的关键信号，已由桌面拖动实测：列表从第 1 行滚到第 10 行含惯性）；新增 4 个 Core + 1 个修饰符测试，全量 351 个测试 |
| 2026-12-09 | M8 执行器接缝与组合抛掷 | `Animatable` 加内部执行器属性（时钟执行器抽出为默认实现）；渲染层组合执行器绑滚动动画值→内容视觉 Offset：服务端关键帧插值、隔帧回写快照供命中读取、终值先行停播无缝；同步时在节点树中按当前内容视觉重新绑定；新增执行器委派测试；桌面快拖实测惯性到底（行 6–10 可见） |
| 2026-12-09 | M8 改名与环境事务 | `Transition<S>` 改名 `StateTransition<S>`（钩子名不变，避开将来进/出过渡的微软形状同名）；新增 `AnimationAmbient.WithAnimation/WithAnimationAsync`（AsyncLocal 事务 + setter 捕获，声明式动画首个消费并覆盖声明规格），含作用域与覆盖行为测试 |
| 2026-12-09 | 协调器身份化（删 ChildReconciler） | 删除独立子协调器类，协调收敛为单遍身份走查：`NodeIdentity`（父身份+Key/位置段）一等公民存于节点，`CanReuse` 只判类型；Key 字典匹配 + 位置兜底、离场节点仅 Key 可复活、排序游标跳过离场；行为契约由既有测试锁定（全量 355），桌面点击/滚动/淡变冒烟通过 |
| 2026-12-09 | 进/出过渡播放层 | `VisualAnimationBinder.PlayEnter/PlayExit`（显式关键帧、终值先行，与 `GraphicsLayer` 动画共槽）；`CompositionNodeVisual` 状态机（首次同步播入场、离场标记播离场、复活停播恢复，过渡期普通同步跳过受影响属性）；`ComponentEngine` 接协调器离场回调，帧时钟逐帧看表到点摘除并经 `Committed` 同步宿主，复活/销毁取消等待；Demo 条件面板桌面验证全周期；全量 370 个测试（Core 239 / Declarative 33 / Rendering 88 / Pixel 10） |
| 2026-12-09 | 滚轮滚动 | `ScrollPointerInputNode` 增加滚轮处理（鼠标整数格 64px/格 × 180ms 动画补间并累计目标、触控板分数增量直通——Avalonia 无 Touchpad 指针类型故以粒度区分）；到顶不消费让位外层、内层消费外层不重复、横向只吃 X；6 个新测试，全量 376 个测试（Core 245 / Declarative 33 / Rendering 88 / Pixel 10）；桌面真实滚轮注入在本机自动化通道下不可用（滚动工具的窗口坐标校验拒绝此窗口、Shell 级输入不达桌面会话），逻辑由处理器级测试覆盖（事件形态与 `TranslateWheel` 产物一致） |
| 2026-12-10 | 虚拟列表（M9） | `LazyListNode` 窗口物化（估算总量/缓冲窗口/三轮收敛/尺寸缓存）+ `ILazyListMaterializer` 接缝 + `LazyListElement`；滚动行为抽为组合的 `ScrollBehavior`（普通与虚拟列表共用，`IScrollViewport` 接缝），嵌套拖动修双滚并支持到顶交接；共享滚动器（扁平化）与独立嵌套滚动器两种范式均测试覆盖；全量 389 个测试（Core 257 / Declarative 34 / Rendering 88 / Pixel 10）；桌面验证虚拟拖动换窗与扁平化 TreeView 收起 |
| 2026-12-10 | 越界回弹与快速飞行修复（M10） | 全面回归 UI 线程滚动（删除组合执行器绑定，偏移即画面）；`IOverscrollEffect`/`SpringOverscrollEffect`（Compose 式装饰+剩余量+结束信号，双层偏移+Final 趟最外层回弹，松手弹簧/停滚 120ms 收回，`None` 硬钳制）；Demo 加最外层页面滚动器；窗口摆放按 `-(偏移−窗口起点)` 修复快速甩动空白（根因：按 `-偏移` 摆放使整窗随窗口起点上移）+ 无头真实管线飞行回归；全量 395 个测试（Core 261 / Declarative 34 / Rendering 89 / Pixel 11）；桌面快速甩动验证偏移 2980、行落框内 |
| 2026-12-10 | 嵌套惯性链（M11） | 衰减飞行（速度连续、落点不变）+ 边界截断剩余速度上传父级接续（父解析器沿父链）；按下/滚轮消费取消祖先在途飞行；原始量越界与视觉越界分开判定（前者贴边界飞行+上传）；全量 397 个测试（Core 263 / Declarative 34 / Rendering 89 / Pixel 11），以单元/无头测试为准（桌面坐标工具当时不可用） |
| 2026-12-10 | 滚动条（M12） | `ScrollbarNode`/`ScrollbarElement`：WinUI 尺寸配色（宽 12/最小长 30/圆角 3）、共享 ScrollState 适配器（Compose VerticalScrollbar 形）、滑块拖动比例换算 + 轨道翻页动画 + 悬停高亮；7 个新测试，全量 404 个测试（Core 269 / Declarative 35 / Rendering 89 / Pixel 11） |
| 2026-12-10 | 滚轮手感（M13） | 鼠标整数格改速度脉冲衰减模型（WinUI AddScrollVelocity 同款：即时一截+速度续行、连滚叠加、解析积分防漂移）治迟钝与一顿一顿；整数格不回弹（触控板分数/拖动保留回弹）；帧时钟回调内预武装下一帧（一顿根因：续体登记晚于帧收集点被推到隔帧、步进 31ms；测量实测仅 0.7ms 均值非瓶颈）+ 环境变量诊断日志（REACTOR_SCROLL_DIAG）；回弹归属改最内层优先（Final 让位判定，此前内层拖到边会拉伸整页）且存续期增量统一经效果结算（修原始量幻影脱节）；全量 408 个测试（Core 273 / Declarative 35 / Rendering 89 / Pixel 11） |
| 2026-12-10 | 滑杆 Slider（M35） | `SliderNode` 受控值 + OnValueChange/OnValueChangeFinished：轨道点跳+拖动、Steps 等分吸附、方向键小步/Page 大步/Home/End、禁用摘除 SetProgress；语义 `ProgressBarRangeInfo`（含 Steps）+ `SetProgress`、`SemanticsRole.Slider`、Peer `IRangeValueProvider`（Small/LargeChange 与键盘同源）+ RangeValue 属性变更事件；全量 534 个测试（Core 385 / Declarative 40 / Rendering 98 / Pixel 11） |
| 2026-12-10 | 进度指示器（M36） | 新增 Core `StrokeArcOp` 弧线原语（0°=3 点钟、顺时针为正）供圆形进度；`LinearProgressNode`/`CircularProgressNode` 受控分数 0..1（钳制、NaN 视为不确定），确定型写 `ProgressBarRangeInfo` 只读语义、不确定型由帧时钟相位循环（量测时启动、转确定即停）；后端整圆走 EllipseGeometry、圆弧走 ArcTo 端点参数化（2026-12-10 复核：隔离实验确认 Avalonia/Skia 转换正确，"选圆心歧义"系早期未提交实验的调用方误用，已改回正确映射并补大弧像素测试）；全量 542 个测试（Core 390 / Declarative 40 / Rendering 100 / Pixel 12） |
| 2026-12-10 | 标签页 Tab（M37） | `TabNode` 受控 Selected + OnClick（Clickable 按下/抬起 + 焦点 Space/Enter），内容居中量测、选中底部 accent 指示条（高 3）、聚焦描边，语义 Role=Tab + Selected；`TabRowNode` 复用 RowLayout 策略并标记 SelectableGroup（单选组、行级滑动指示与 roving tabindex 未做）；声明层 Tab/TabRow 元素 + ChildrenOf 枚举；UIA TabItem + SelectionItem/Selection 已通（Select 复用 Clickable 的 OnClick）；全量 548 个测试（Core 395 / Declarative 40 / Rendering 101 / Pixel 12） |
| 2026-12-10 | 按钮 Button（M38） | `ButtonNode` 三变体（Filled 实心/Outlined 描边/Text 纯文本）：内容居中量测（24×8 内边距、最小 64×40），Clickable 激活 + Space/Enter；悬停/按下底色由专用观察节点在指针状态变化时触发重绘（填充变亮、按下变暗；描边/文本为白色低透明底），聚焦描边、禁用灰显；语义 Role=Button（OnClick 由 Clickable 抄入，UIA Button+Invoke 通）；全量 555 个测试（Core 401 / Declarative 40 / Rendering 102 / Pixel 12） |
| 2026-12-10 | 下拉菜单 DropdownMenu（M39） | `DropdownMenuNode` 只占锚点尺寸、菜单浮层从锚点下方溢出展开（命中测试递归越界子节点使其可点），打开沿自动聚焦首项；`MenuItemNode` 横排内容量测、悬停/按下底色、Space/Enter 激活；声明层经 ChildrenOf 合成 PopupElement（模态/外点关闭/Escape 全复用 PopupNode），菜单面板为竖排容器（Clip+底+边）；已知限制：位于无限高滚动内容内时外点监听范围受 PopupNode 宿主尺寸限制（有界宿主正常）；全量 560 个测试（Core 404 / Declarative 41 / Rendering 103 / Pixel 12） |
| 2026-12-10 | 对话框焦点陷阱（M40） | `PopupNode.FocusTrapping`（默认关，菜单不受影响）：打开沿记住此前焦点并聚焦首个可聚焦后代（经已知 Owner 发起请求以触发目标表重建、量测重试兜底），Tab/Shift+Tab 在浮层内按 TabIndex+文档序循环消费，关闭沿恢复原焦点；`PopupElement.FocusTrapping` 透传，Demo 对话框开启；全量 564 个测试（Core 407 / Declarative 42 / Rendering 103 / Pixel 12） |
| 2026-12-10 | 只读下拉选择器 ExposedDropdown（M41） | `ExposedDropdownAnchorNode` 输入框样选择头（当前值 + ▴/▾ 箭头字形绘制、按下态底色），点击/Space/↓ 触发展开意图（↓ 展开时放行焦点搜索），语义 Role=DropDownList + Expanded + 方向化 OnExpand/OnCollapse；声明层 `ExposedDropdownElement` 经 ChildrenOf 与 DropdownMenu 共用合成（锚点 + Popup 菜单，选项由字符串列表合成 MenuItem 并回写 OnSelect）；UIA ComboBox + ExpandCollapse 已通；全量 571 个测试（Core 412 / Declarative 43 / Rendering 104 / Pixel 12） |
| 2026-12-10 | 复选框三态（M42） | `ToggleNode` 抽出 `CurrentToggleState`/`ToggleAnimationTarget` 虚方法 + `RefreshToggleState`；`CheckboxNode.Indeterminate` 中间态语义 Indeterminate、动画停 0.5、accent 半透填充 + 白色横杠绘制，激活报告 true（同 Compose）、中间态期间 Checked 赋值不覆盖语义；`CheckboxElement.Indeterminate` 透传；Demo 父子全选三态行（父项状态由子项推导）；全量 573 个测试（Core 413 / Declarative 43 / Rendering 105 / Pixel 12） |
| 2026-12-10 | 双端滑杆 RangeSlider（M43） | `SliderNode.ResolveValue` 抽为共用吸附（Slider 与 RangeSlider 同源）；`RangeSliderNode` 区间 (Start,End) 受控、不交叉钳制、Steps 吸附：按下按像素距离就近选拇指并跳到落点、拖动停在另一拇指处；每拇指独立可聚焦（各为内部子节点 + 独立键节点，焦点路径天然分流；同节点双语义配置曾致 Demo 启动崩溃，已拆分并加语义树构建回归测试），方向键/Page/Home/End 步进当前拇指且端点钳到对侧拇指；双拇指语义各自 RangeInfo/SetProgress（(Min..End)、(Start..Max)）；全量 581 个测试（Core 421 / Declarative 43 / Rendering 105 / Pixel 12） |
| 2026-12-10 | 可编辑下拉选择器（M44） | `EditableDropdownAnchorNode` 选择头内嵌 `TextFieldNode`（受控回写、不自改值）：Initial 趟箭头区拦点击触发展开（释放须在左界..右界内）、↓ 收起时展开、Enter 经 OnDone 提交；语义 Role=DropDownList + EditableText/SetText + 方向化 OnExpand/OnCollapse（UIA ComboBox + ExpandCollapse/Value）；`EditableExposedDropdownElement` 经 ChildrenOf 合成为锚点 + Popup 菜单，选项按当前输入子串过滤（忽略大小写）、Enter 提交首项或原文；协调器跳过锚点自持子层防删（同虚拟列表）；全量 588 个测试（Core 426 / Declarative 44 / Rendering 106 / Pixel 12） |
| 2026-12-10 | 数值步进框 NumericUpDown（M45） | `NumericUpDownNode` 选择头内嵌 `TextFieldNode`（受控文本、编辑中不钳值）+ 右侧上下双箭头（▴/▾ 字形、悬停/按下底色、到界箭头变淡）：↑/↓ 小步、PageUp/PageDown 大步（10×Step）、Home/End 到端、Enter 解析提交（非法文本回退当前值显示）；`ProgressBarRangeInfo` 增 `SmallStep` 字段，UIA RangeValue 的 SmallChange 与数值框 Step 同源；声明层 `NumericUpDownElement` 与工厂更新接线，协调器跳过自持子层；Demo 数值框区；全量 594 个测试（Core 431 / Declarative 44 / Rendering 107 / Pixel 12） |
| 2026-12-10 | 日期选择器 DatePicker（M46） | `CalendarGridNode` 月历网格（7 列周一起、6 行 42 格、上下月补位灰显、今天圆点、‹ › 翻月钮）：每格为独立子节点持有焦点/语义（CollectionInfo(6,7) + SelectableGroup、每格 CollectionItemInfo + Selected + 日期文本）；方向键格间导航（←→±1、↑↓±7、Home/End 到月首尾），跨月时保存旧格 Owner 并延迟到摆放后借旧 Owner 请求新格、触发目标表重建；`DatePickerNode` 只占选择头尺寸、月历经 Popup 溢出展开并打开沿聚焦选中/今天格；声明层 `DatePickerElement` 合成选择头 + Popup 月历，协调器跳过月历自持格层；Demo 日期区；全量 602 个测试（Core 438 / Declarative 45 / Rendering 107 / Pixel 12） |
| 2026-12-10 | 时间选择器 TimePicker（M47） | `TimePickerPanelNode` 时分两列步进面板：每列独立子节点持有焦点/语义（Role=Slider + 每列 ProgressBarRangeInfo/SetProgress，分钟列带 SmallStep 与步长同源），上下箭头与 ↑/↓ 按当前列步进（小时 0–23、分钟按 MinuteStep 对齐并向小时进位回绕）、←/→ 交焦点搜索在列间移动、Space/Enter 确认当前值；`TimePickerNode` 只占选择头尺寸、面板经 Popup 溢出展开并打开沿聚焦小时列；声明层 `TimePickerElement` 合成选择头（HH:mm 显示）+ Popup 面板，协调器跳过面板自持列层；Demo 时间区（步进即回写并关闭）；全量 608 个测试（Core 443 / Declarative 46 / Rendering 107 / Pixel 12） |
| 2026-12-10 | 进程健康度检查（M48） | 新增共享 `ReactorHealth`（`demo/ReactorHealth.cs`，两 Demo 项目以链接复用）：`--health` 分支枚举同名进程、逐个报告 Responding/主窗口标题/启动时间，全部响应回 0、无响应回 2、未运行回 1；实测 Demo PID 10496 健康、AppDemo 检查进程健康，Release 构建被运行中进程锁定改走 Debug 验证；全量 608 个测试无回归 |
| 2026-12-10 | 对话框真模态收尾（M49） | `ButtonNode.IsDefault` 默认按钮（双描边绘制、禁用灰显不激活）；`PopupNode.DefaultButton` 在陷阱开启时于 Initial 趟先行拦截 Enter 触发默认按钮（未设/禁用回退焦点按钮既有激活），Escape 仍优先关闭，打开沿优先聚焦默认按钮；声明层 `ButtonElement.IsDefault`/`PopupElement.DefaultButton` 透传，协调器在子树协调完成后按已同步 `IsDefault` 标记统一解析回填；Demo 对话框补默认按钮；全量 613 个测试（Core 447 / Declarative 47 / Rendering 107 / Pixel 12） |
| 2026-12-10 | SVG 式路径数据能力（M50） | 对标 Compose 三层补全：`PathNode` 19 命令数据记录 + `PathParser`（SVG 文法：隐含重复、紧凑分隔、指数记数、弧标志单字符粘连、负半径取绝对、畸形抛 `FormatException`）；`VectorImage/VectorGroup/VectorPath` 容器（viewport、组变换/透明连乘/裁剪路径、填充/描边属性、`PathFillType`）+ `VectorImageBuilder` 单次构建；`FillPathOp/StrokePathOp/PushPathClipOp` 与 `DrawScope.FillPath/StrokePath/PushPathClip/DrawVector`；后端 `PathGeometryBuilder` 回放相对命令与反射控制点、弧走端点参数化 `ArcTo`（半径退化降线）、几何裁剪走 `PushGeometryClip`；`VectorImageNode`（固有尺寸/Stretch/Tint 整体染色）与 `VectorImageElement` 声明层；Demo 图标区（爱心/星/主页多尺寸、染色、EvenOdd 镂空、组裁剪环带）；动画路径裁剪（trimPath）与渐变刷填充未纳入；全量 647 个测试（Core 472 / Declarative 49 / Rendering 107 / Pixel 19） |
| 2026-12-10 | Brush 画刷抽象（M51） | 对标 Compose 的 `Brush`：密封层次 `SolidColor`/线性/径向/扫掠渐变（颜色列 + 可选色标 + `TileMode`），工厂 `Brush.Solid/LinearGradient/HorizontalGradient/VerticalGradient/RadialGradient/SweepGradient` 与 `Color` 隐式转纯色；坐标为形状本地像素（`+∞`→bounds 尺寸、中心 NaN→中心、半径 `+∞`→短边半，同 Compose）。绘制指令 `FillRoundedRectOp` 等改携 `Brush`（`DrawScope` 保留 Color 重载转纯色），删 `FillLinearGradientOp` 特例（越界发光改走通用线性渐变）；`VectorPath.Fill/Stroke` 升 `Brush?`，组/路径透明度经 `WithAlpha` 连乘到各色标；后端按形状 bounds 解析为相对分数构造 `Linear/Radial/ConicGradientBrush` 并缓存，扫掠以 `Angle=90` 对齐 Compose 3 点钟起扫（像素验证），`TileMode.Decal` 近似 Pad（Avalonia 无此值）。Demo 图标区加渐变爱心与径向圆；文本仍携 Color；全量 658 个测试（Core 480 / Declarative 49 / Rendering 107 / Pixel 22） |
| 2026-12-10 | 文本 Brush（M52） | 对标 Compose `TextStyle.brush`：`TextStyle` 新增可空 `Brush`（非空压过 Color，`EffectiveBrush` 解析，位于参数尾部保兼容），`DrawTextOp` 改携 `Brush`、`DrawScope.Text` 加 Brush 重载（Color 重载转纯色保留）；`ITextLayout.Draw` / `ITextDrawingContext.DrawTextLayout` 加 Brush 默认接口方法（纯色回退颜色路径，渐变须后端覆盖否则明确抛错）；TextNode/TextField 改用有效画刷（占位符/禁用态仍固定色）。后端：纯文本在绘制阶段以新鲜 `FormattedText` 挂解析后的渐变刷（bounds 取布局已测尺寸、单条缓存，绝不先测宽再画——避开已实测的已测量 FormattedText 桌面丢字坑；foreground 走 `SetForegroundBrush`），带 span/字距文本绘制阶段覆盖渐变明确抛 `NotSupportedException`。Demo 加渐变文本行（水平红→蓝粗体）；全量 661 个测试（Core 482 / Declarative 49 / Rendering 107 / Pixel 23） |
| 2026-12-10 | 帧时间浮层与宿主撑满 | 渲染层帧统计浮层（`REACTOR_FRAME_STATS=1` 默认、`CompositionRoot/ReactorHost.FrameStatsOverlayEnabled` 动态开关，首次开启才建记录器与视觉）：不走 Reactor，浮层视觉直挂根视觉末子级（中间容器包覆方案实测整棵子树被渲染遍历跳过——纯容器边界不finalize，已验证废弃；直挂+每次同步后补挂为现行形态），合成线程每动画帧自注册重绘。安卓式形态：底部全宽条形热力图（帧间隔着色，16.7ms 阈值线，单条槽宽固定 3px、窗口越宽条数越多，环形记录器 1024 帧）+ 左上角 3×5 像素字体 FPS 数字（白字黑边、字形数据烤进代码）。宿主 `MeasureOverride` 改返回可用尺寸（无界退回内容尺寸）：窗口内默认撑满外部，不再只占内容宽。诊断计数（失效阶段/通知/写值）留在 `REACTOR_SCROLL_DIAG` 开关后；全量 673 个测试（Core 487 / Declarative 49 / Rendering 113 / Pixel 24） |
| 2026-12-10 | 失效分流与卡顿修复 | 诊断（`REACTOR_SCROLL_DIAG` 新增分段计时：重组/根量测/排列三段/节点树重绘类型/帧率）定位：不定态进度相位每帧写快照触发绘制失效，宿主却一律走全量布局（含语义重建 1-4ms/帧），空闲 CPU 约 157%。对标 Compose 三阶段观察（量测→requestRemeasure、布局→requestRelayout、绘制→只失效图层）：`Node.Invalidated` 事件携带 `InvalidationPhase`，宿主分流——Measure→InvalidateMeasure、Arrange→InvalidateArrange、Draw→合并同步节点树（同轮只刷一次、防重入），排列回归事件触发。修复后空闲 6 秒 CPU 增量约 0，帧率仍由进度动画驱动（33/s）。Demo 窗口高 900→720→500；全量 664 个测试无回归 |
| 2026-12-10 | WinUI3 Fluent 主题对齐与切换（M53） | 新建 `UiTheme`/`ThemeAmbient`（Light/Dark 语义色逐项转录 `Common_themeresources_any.xaml`，强调色由基色明度派生并按变体+基色值相等判定、切换经快照观察自动失效重绘）与 `ReactorHost.Theme` 出入口。控件样式对齐 WinUI 资源：Button 三变体状态色/1px 边/圆角 4/内边距 11,5,11,6/最小高 32 与双层焦点框；ToggleSwitch 40×20、CheckBox/Radio 20×20；Slider/RangeSlider 轨道高 4/拇指 20（ControlSolidFill）与焦点双描边；ProgressBar 轨道线 1px/指示条高 3/圆角 1.5、ProgressRing 最小 16；TextBox 内边距 10,5,6,6/最小高 32/底色与边框/聚焦底部 2px Accent（内嵌字段经 ShowChrome 关自带边框防双层）；ComboBox 系选择头（只读/可编辑/数值框）同 TextControl 口径；MenuFlyoutItem 与 SelectorBar 项 Subtle 悬停/按下底色、Tab 最小高 32；月历选中/今天/补位与时分面板、Scrollbar 默认色、越界发光、合成菜单面板均走语义色，默认样式文本色经 TextColorFor/TextBrushFor 跟主题。Demo 页首加深色开关（Render 读 ThemeAmbient.Current 订阅重组合、整页色经主题属性现算、窗口底色同步），第二窗口同主题；Core 程序集改串行防全局主题污染颜色断言测试；全量 679 个测试（Core 493 / Declarative 49 / Rendering 113 / Pixel 24） |
| 2026-12-10 | M53 实测修复批（Switch/进度条/滚动条/对勾/数值框/按钮文本） | Switch 关闭轨道改 `ControlAltFillColorSecondary` 三级 + 关闭态强描边、滑块色改 `TextFillColorSecondary`→`TextOnAccentFillColorPrimary` 插值，悬停滑块 12→14、按下 17×14（167ms）；ProgressBar 与 Demo 自定义条高改 3px（`ProgressBarMinHeight`）；Scrollbar 加上下箭头按钮（按住 400ms 后 50ms 连发、到界禁用色）与收缩模式（Auto 空闲 2 秒收为贴边 3px 细线、展开/收缩 167ms），Demo 普通列表/网格/瀑布流/TreeView/嵌套内外层/分页横向/页面覆盖层均补滚动条；CheckBox 对勾由字体 ✓ 改 WinUI 多边形路径填充；NumericUpDown 与可编辑下拉的 `Style` 写入同步到内嵌字段（浅色文本不可见根因）；实心按钮与强调面文本改 `TextOnAccentFillColorPrimary`（Dark 黑/Light 白）。弹出层问题见 M54 延期；全量 683 个测试（Core 497 / Declarative 49 / Rendering 113 / Pixel 24） |
| 2026-12-10 | Toggle 家族去 Node 化试点（M55） | 删除 `ToggleNode`/`SwitchNode`/`CheckboxNode`/`RadioButtonNode` 四个专属 Node 类，改为通用容器节点（新 `NodeKind.Toggle`）+ 钉住修饰符组合：`ToggleDrawModifierNode` 持有选中弹簧与悬停动画值并按种类绘制（Switch 轨道/滑块、Checkbox 对勾多边形/横杠、Radio 圆环圆点）、`ToggleObserveModifierNode` 自跟踪悬停/按下、`ToggleKeyModifierNode` 键盘激活，外加 Clickable/Focusable/Semantics/Size 钉住节点；组装与更新收敛到 `ToggleControl.Create/Update`（工厂创建/更新分支与 `ExpectedKind` 同步切换），焦点/语义/三态激活口径不变；Core 测试改经组装工厂驱动，Rendering 语义桥测试同步迁移（Core 程序集补 `InternalsVisibleTo` 至各测试程序集）；全量 683 个测试（Core 497 / Declarative 49 / Rendering 113 / Pixel 24） |
| 2026-12-10 | 第二轮实测修复（真按钮/按压时长/滚动条样式/空白滚动/分页/对勾/滑杆/NumberBox/ComboBox 箭头） | Demo 顶部与各处手拼按钮改用真 `ButtonElement` 标准变体；Toggle 悬停/按压动画 167ms→83ms（`ControlFasterAnimationDuration`）；Scrollbar 轨道改不透明柱面近似 Acrylic、展开滑块 6px 内缩 3、收缩 2px 贴边细线、箭头改填充折线；LazyList/LazyGrid/LazyStaggeredGrid/Pager/ScrollNode 横轴填满有界约束（空白区进命中路径、拖动/滚轮可滚内层）；分页撤掉误加的横向滚动条；CheckBox 中间态改全填充强调底 + 对勾/横杠改 AnimatedAccept 中心线描边；Slider/RangeSlider 拇指改双层（外圈实心 + 8px Accent 内点）+ 轨道下方刻度竖条 + 按下内点变色；NumberBox 步进箭头改填充折线、按钮宽 28 并留 2px 间隙；ComboBox 只读/可编辑选择头箭头改填充折线（收起朝下/展开朝上）。弹出层样式仍见 M54；全量 683 个测试（Core 497 / Declarative 49 / Rendering 113 / Pixel 24） |
| 2026-12-10 | 第三轮实测修复（对勾笔画/Radio 动画/Slider 拇指/NumberBox 并排按钮/全箭头描边/Scrollbar 滑块几何） | 均按 WinUI XAML 模板逐项改：CheckBox 对勾笔画按 AnimatedAccept 源（48 单位 StrokeThickness 4×图层 0.7 映射，约 1.2px）与几何跨度收细，中间态横杠同口径；RadioButton 补悬停/按下动画（中心点 12→14→10、250ms，外圈 AltFill 三级与 Accent 三级状态色）；Slider/RangeSlider 拇指按模板双层结构（外圈 22 ControlSolid + 边框、内点基准 12 按常态×0.86/悬停×1.167/按下×0.71/禁用×1.167 缩放，Fast 167ms/Normal 250ms），焦点视觉改整控件 FocusBorder 外框（撤拇指圈），刻度为轨道下方竖条；NumberBox 改 Compact/Inline 模板并排双按钮（32px 两钮 + 4px 边距、字形 E70E/E70D 12px、TextControlButton 三态色）；ComboBox 箭头按模板 12×12 字形盒距右 14、色 TextFillColorSecondary；Scrollbar 滑块按模板字面几何（收缩宽 8 偏移 2、展开满宽 12），箭头统一为描边折线（WinUI 字形等价画法，填充多边形小字号发虚已弃）；全量 683 个测试（Core 497 / Declarative 49 / Rendering 113 / Pixel 24） |
| 2026-12-10 | Scrollbar 按 XAML 通读后修正（收缩细线/悬停展开/三角箭头） | 通读 `ScrollBar_themeresources.xaml` 与 `perf2026` 两版模板及 `ScrollView.cpp` 指示器逻辑（倒计时 2000ms，`ScrollView.h:382`）：空闲收缩态为 TouchIndicator 的 PanningThumb（宽 2、距外侧边 2、不贴边）；展开仅由鼠标悬停滚动条触发（ConsciousStates Expanded：宽 ScrollBarSize 满幅、偏移 0、轨道与箭头淡入，167/83ms），滚动本身不展开（删 `IsScrollInProgress` 触发）；两端箭头为 8px 字形 E7xx 的填充三角折线（描边版本小字号发虚弃用）；全量 683 个测试（Core 497 / Declarative 49 / Rendering 113 / Pixel 24） |
| 2026-12-10 | Scrollbar 箭头改用 SegoeIcons.ttf 字形轮廓 + 按钮按模板修正 | 从 `SegoeIcons.ttf` glyf 表（upem 2048）提取 EDDB/EDDC/EDD9/EDDA 四个箭头字形轮廓（按 FontSize 8 换算、墨迹居中）写入 `Scrollbar.cs` 字形数组，竖/横向箭头统一填充绘制；按钮去掉自创背景填充（模板 PointerOver/Pressed 只变箭头前景色，Pressed 缩放 0.875），箭头中心按模板 Padding 内缩 4；轨道圆角 3→6（`CornerRadiusFilterConverter` Scale=2 乘法，`CornerRadiusFilterConverter.cpp:58`）；像素放大渲染核对展开/收缩两态；全量 683 测试通过 |
| 2026-12-10 | Scrollbar 滑块几何再修正（端部留白/圆头/收窄） | 行程两端恒让出按钮行各 12（模板网格按钮行恒占位、滑块长度按 trackLength-repeatButtonsLength 计算，`ScrollBar_Partial.cpp:1473`）使收缩细线不顶头尾；展开再让端部间隙各 2（滑块与箭头留空）；展开滑块横向内缩 2（宽 8，回退满幅 12 的过宽呈现）、圆角改宽/2 圆头胶囊（回退字面 CornerRadius 3 的圆角矩形，按实际呈现）；放大像素渲染核对两态；全量 683 测试通过 |
| 2026-12-10 | 全量字形替换 + 动画时长复核 | `FillChevron` 自创箭头与 `‹›`/`▴▾` 文本字形全部替换为 SegoeIcons.ttf 提取轮廓：新增共享 `IconGlyphs`（EDDB/EDDC/EDD9/EDDA@8、E70E/E70D@12）与 `DrawScope.FillGlyph`，Scrollbar/ExposedDropdown/EditableDropdown/NumericUpDown/DatePicker/TimePicker 改用字形，删除 `FillChevron`；六组字形坐标脚本逐值核对提取器输出（392 数值 0 偏差，修正 EDDA 尾部抄写错误）。时长复核：Progress 不确定型 1200→2000ms（ProgressBar.xaml:100 两指示器 2s 循环、ProgressRingIndeterminate.cpp:51 两万千 ticks=2s）；Scrollbar 不透明度独立 83ms（OpacitySpec，模板 ScrollBarOpacityChangeDuration）与展开几何 167ms 分离；其余核对无误：Toggle 悬停 83/Radio 圈点 250-167、Slider/RangeSlider 250-167（Slider_themeresources.xaml:210-250）、光标闪烁 530ms（系统 GetCaretBlinkTime 默认，TextBoxHelpers.cpp:22）；弹簧类（Toggle/Pager/Overscroll/Lazy 位移动画）与 Lazy 项淡入 150ms、翻页 200ms 无直接模板时长，保持现值已记录；全量 683 测试通过 |
| 2026-12-10 | Slider 拇指限定悬停放大 + RadioButton 按模板修正 | Slider 模板双状态组分离：根状态只变颜色（内点 AccentDefault→Secondary→Tertiary、已填充段同色），拇指缩放只由拇指自身 PointerOver/Pressed 驱动（`Slider_themeresources.xaml:205-254` 对 :262-366）——新增 `_thumbHovered/_thumbPressed` 与 `IsOverThumb`（直径 22 外圈判定），轨道悬停不放大、拇指悬停才放大到 14，拖动收小到 8.52；RangeSlider 同步（`ThumbAt` 拇指限定、双内点颜色走根状态）。框架修复：无按压 Move 以前不投递（仅合成 Enter/Exit），现沿命中路径投递（`Input.cs` Process Move 分支），否则逐位置悬停无从更新。RadioButton 按 `RadioButton_themeresources_perf2026.xaml` 补未选按下小圆点 PressedCheckGlyph（4→10 Fast 167ms、松开即消失、色 TextOnAccentFillColorPrimary）与中心点 elevation 描边（选中 AccentControlElevationBorder 渐变近似、禁用 ControlElevationBorder）；全量 686 测试通过（新增 3 回归测试） |
| 2026-12-10 | RadioButton 已选按压缩小回归确认 | 复核两版模板：已选按压时中心点由悬停 14/常态 12 缩到 10（`RadioButton_themeresources.xaml:292-297`，Normal 250ms），实现早已在 `_glyphAnim` 按压目标 10 上；新增回归测试锁住悬停放大→按压缩小→松开恢复，像素两帧渲染确认悬停点大、按住点小；未选按下圆点保持`PressedCheckGlyph` 4→10 不变；全量 Core 501 测试通过 |
| 2026-12-10 | Toggle 动画被每帧重组重启的修复（Radio 已选按压缩小不生效根因） | Demo 每帧重组走 `ToggleControl.Update→RefreshState→OnPointerStateChanged` 时旧逻辑每次都重启动画（`_glyphAnim.Value != target` 守卫在动画中永假），帧帧重启使 250ms 补间永远走不完——已选按压中心点 14→10 在单元/像素路径可见、生产路径不可见。改为按目标值守卫（`_animTarget/_hoverTarget/_glyphTarget/_pressedGlyphTarget`，目标未变不重启），Switch 悬停、Radio 中心点/按下小圆点、选中切换弹簧同理；新增回归测试（动画中反复 RefreshState 仍按时完成）；临时诊断日志已删除；全量 687 测试通过 |
| 2026-12-10 | Popup 改走 Avalonia.Popup 呈现（独立弹窗窗/叠层回退） | Core 新增呈现接缝 `IPopupPresenter`：`PopupNode` 双模式——接入后宿主树零尺寸占位、内容由独立弹窗树（嵌套 `CompositionRoot`）承载，锚点取父节点矩形、摆放角映射 Anchor/Gravity、偏移透传；未接入时旧宿主内形态不变（现有测试全过）。渲染层 `AvaloniaPopupPresenter` 用公开 `Popup` API（PlacementRect/AnchorAndGravity/IsLightDismissEnabled），桌面为非激活弹窗窗、单窗口平台自动回退叠层，建窗失败时回退叠层重试；开窗延后到布局帧后避免排列重入。合成树拦截浮层子树并在离树时释放；新增 `Node.IsTreeRoot` 标记让 Position/坐标链在弹窗树根处截断（同实例双树共用）。模态（焦点陷阱）打开期间宿主根拦截输入。下拉菜单打开沿聚焦延后到弹窗树首次量测。全量 692 测试通过；浮层样式未改（留待后续大改） |
| 2026-12-10 | Popup 呈现修正：默认走叠层（窗口模式实测不稳定） | 独立弹窗窗在当前会话下建窗失败/白窗（开窗延后到布局后仍现：内容不绘制入新窗面），改默认 `ShouldUseOverlayLayer=true` 走窗口内叠层（与单窗口平台同一路径、同一复合器，弹窗位置仍由 ManagedPopupPositioner 按锚点计算钳位）；新增 `Node.IsTreeRoot` 让 Position/坐标链在弹窗树根截断（同实例双树共用、否则位置被宿主父链偏移污染）；锚点改取父节点矩形（独立浮层以父容器为准）。菜单/对话框开关、条目点击、焦点陷阱路径实测正常；全量 692 测试通过 |
| 2026-12-10 | Popup 窗口模式修复：Popup 挂逻辑树恢复主题与非激活弹窗窗 | 白窗根因是脱离视觉树创建的 `Popup` 无样式父链，PopupRoot 拿不到 Fluent 主题、背景为默认白色（`PopupRoot.cs:43`）致深色内容白字白底不可见；改为经 `ISetLogicalParent` 挂到宿主根逻辑树（关闭时摘除），主题（透明背景）随之生效。同步：开窗仍延后到布局后、建窗失败回退叠层 `catch` 保留；`CompositionRoot` 抽 `EnsureTree` 并在量测/排列入口重试（弹窗窗附加时机下 ElementVisual 未就绪时补建合成树）。恢复窗口模式为默认（ShouldUseOverlayLayer=false，单窗口平台仍自动回退叠层）；菜单/对话框开关、条目点击、关闭路径实测正常；全量 692 测试通过 |
| 2026-12-10 | Popup 第二次打开无窗修复：关窗清弹窗树标记、宿主树每次排列都同步呈现器 | 根因：`IsPopupRoot`/`IsTreeRoot` 只在创建时置位、`Hide` 关窗不清，`CompositionNodeTree` 拦截又以 `!IsPopupRoot` 跳过已打开节点，第二次打开时宿主树既不进 `SyncPopup` 也不建窗（语义显示展开但无弹窗窗格），宿主量测也一直走弹窗树分支。修复：拦截条件改为`本树根不是浮层节点`（打开期间宿主同步照常跑，锚点滚动跟随）；`Hide` 同步关窗后清两标记、`SyncPopup` 每次打开重assert；每次打开先重置 `ShouldUseOverlayLayer=false` 防回退标志粘连。实测：可编辑下拉贴窗下缘连续开关三次（箭头开关、点项关闭）弹窗窗每次都出现且溢出窗界；全量 692 测试通过 |
| 2026-12-10 | Button 去 Node 化（M55） | 删除 `ButtonNode`，改为通用容器（新 `NodeKind.Button`，Box 居中）+ 钉住修饰符：`ButtonDrawModifierNode` 持有变体/启用/默认态与悬停按下自跟踪（观察节点写入）、焦点环读同节点 Focusable（订阅失效）；新增通用 `MinSizeModifierNode`（对应 Compose `defaultMinSize`）承担最小高 32、`PaddingModifierNode` 承担 11,5,11,6，绘制/Clickable/Focusable/Semantics 钉在布局节点之前取整块边界；`PopupNode.DefaultButton` 改为绘制节点类型（内部），`NodeFactory.ResolveDefaultButton` 按子树绘制节点 IsDefault 解析；组装收敛 `ButtonControl.Create/Update`；测试迁移，全量 692 通过，Demo 目视按钮尺寸/点击/焦点环正常 |
| 2026-12-10 | Tab/TabRow、MenuItem 去 Node 化（M55） | 删除 `TabNode`/`TabRowNode`/`MenuItemNode`：Tab 改容器（Box 居中）+ `TabDrawModifierNode`（选中/启用/悬停按下自跟踪，底部 3px 指示条，语义 Selected 由 `TabControl.Update` 同步）；TabRow 改 RowLayout 容器 + SelectableGroup 语义钉住节点（间距更新换策略）；MenuItem 改容器（RowLayout 间距 8、垂直居中）+ `MenuItemDrawModifierNode`（悬停/聚焦/按下 Subtle 底），`DropdownMenuNode` 首项聚焦改按子树绘制节点找 Focusable；工厂组装 `TabControl`/`TabRowControl`/`MenuItemControl`；测试迁移，全量 692 通过，Demo 目视标签切换与菜单点选正常 |
| 2026-12-10 | Progress 去 Node 化（M55） | 删除 `ProgressIndicatorNode`/`LinearProgressNode`/`CircularProgressNode`，改为通用容器（新 `NodeKind.Progress`）+ `ProgressDrawModifierNode`（同时是布局与绘制节点：量测时按种类给期望尺寸 200×3/40×40 并幂等启动相位循环，转确定型即停；绘制分支画轨道线/弧，2s 相位周期不变）+ 语义节点（确定型 RangeInfo、工厂同步）；组装收敛 `ProgressControl.Create/Update`；测试迁移，全量 692 通过，Demo 目视不确定弧转动正常 |
| 2026-12-10 | Slider/RangeSlider 去 Node 化（M55） | 删除 `SliderNode`/`RangeSliderNode`/`RangeThumbNode`：状态（值/范围/档位/启用/悬停按下与拇指自身状态、内点动画）收进 `SliderDrawModifierNode`/`RangeSliderDrawModifierNode`（持有同链 Focusable/Semantics 并同步 RangeInfo 与 SetProgress），指针/键盘节点按事件类型自跟踪改指向绘制节点；RangeSlider 两拇指改为通用子容器（新 `NodeKind.RangeThumb`）+ Focusable/单拇指键盘/Semantics 钉住，定位由 `RangeThumbLayoutModifierNode` 量测摆放，容器本体尺寸由 Size/定位布局修饰符给 200×24；组装收敛 `SliderControl`/`RangeSliderControl`；测试迁移，全量 692 通过，Demo 实拖单滑杆 40→86、区间 20–80→20–63 正常 |
| 2026-12-10 | Scrollbar 去 Node 化（M55） | 删除 `ScrollbarNode`，全部状态（展开/不透明动画、收缩倒计时、箭头按住连发、滑块拖动状态）与量测（Hidden/Auto 折叠、Thickness×轴长）收进 `ScrollbarDrawModifierNode`（布局+绘制双修，绘制在外层空间）；指针节点改指向它；容器改为通用节点（新 `NodeKind.Scrollbar`），组装收敛 `ScrollbarControl.Create/ApplyConfig`；测试迁移，全量 692 通过，Demo 目视收缩细线与跳转后偏移联动正常 |
| 2026-12-10 | Node 内部化（M55） | `Node`/`NodeKind` 及全部子类（容器/文本/图片/文本框/懒列表三件套/分页/滚动/弹出层/日期/时间/步进框/下拉锚点/菜单壳/矢量图等）、`INodeMutator`/`NodeCoordinator`/`Commit`、引擎侧 `NodeFactory`/`Reconciler`/`ComponentEngine` 连同其 Root 返回、渲染侧 `ReactorHost.Root`/`CompositionRoot.Root·SetRoot·FocusOwner·SemanticsOwner·InputProcessor`/`CompositionNodeTree`/`ReactorRoot` 的 Node 成员、以及 `FocusOwner`/`SemanticsOwner`/`HitTester` 系/`PointerInputEventProcessor`/`LayoutCoordinates`/物化接口/`IPopupPresenter` 等引擎内部类型一并改 internal（程序集间经 `InternalsVisibleTo`，Declarative 新增 AssemblyInfo）；公开面收敛为 `ReactorHost` + Declarative 元素/组件 + Core 数据类型与修饰符描述符（`ModifierNode` 家族与布局公共类型保持公开作为修饰符扩展面，宿主/节点成员降为 internal）；全量 692 通过，Demo 冒烟正常。M55 仅剩与 M54 同期的弹出层选择头收尾 |
| 2026-12-10 | 元素 fluent 修饰扩展 + Modifier 工厂扩展 | 新增 `ElementFluentExtensions`/`ModifierFluentExtensions`（Reactor.Declarative）：15 种用户描述符（布局 Padding/Size/FillMax/Offset、绘制 Background/Border/Clip/GraphicsLayer、输入 Clickable、焦点 FocusRequester/FocusProperties/FocusGroup/OnFocusEvent、滚动 BringIntoViewRequester、过渡 Transition）双侧工厂——元素侧泛型扩展返回同具体元素副本并把描述符追加到 Modifier 链尾（SwiftUI 式 `element.Padding(8).Clickable(...)`），链侧从 `Modifier.Empty` 起链（Compose 式）；讨论定论：描述符易失（每帧新建、值相等比对、链只留最新一份、无运行时状态），状态归 hooks、位置行为归 modifier、结构属性归元素三平面不变；测试 3 例含 P4 命中顺序经 fluent 验证，全量通过 |
| 2026-12-10 | Demo 修整：手写 Modifier 链改 fluent、非标按钮换标准元素 | DemoComponent/DemoWindow/AppComponent 全部 `Modifier = new XxxElement().Then(...)` 与本地辅助函数（Pad/Background/Border/Clip/FillMax/FieldBox）替换为元素 fluent 链（`.Size().Clip().Background().Padding()` 等，顺序不变），辅助函数删除；手拼的登录/登出/关闭按钮（Container+Clickable+背景）换标准 `ButtonElement`（Filled/Outlined，禁用与按下态走模板来源色）；TreeRow 的命令式 modifier 变量改为 fluent 并保持根行 Clickable 在 Padding 外（整行可点）；标记行改 `rows[7].BringIntoViewRequester(...)`；全量测试通过，Demo 帧坐标核验（标题 inset 28、文本框 320×72/32、列表 320×110）与 AppDemo 登录→主页流程实测正常；修整中发现并纠正列 Padding fluent 挂错层级一处（编译器拦截） |
| 2026-12-10 | M56 基建：InteractionSource 与通用功能/视觉件（方案拍板后第一步） | 新增 `InteractionSource`（快照三态悬停/按下/聚焦，读即订阅自动重绘）+ `VisualState` 载体；`Clickable.InteractionSource` 可选写入、`Focusable.InteractionSource` 聚焦转写、描述符同步；通用件：`StatefulBackgroundModifierNode`（颜色解析委托 + 可选边界选择器）、`StatefulBorderModifierNode`（解析委托 + 宽/内缩/圆角）、`FocusRingModifierNode`（WinUI 焦点双环，探针/source/同链 Focusable 三级来源）、`KeyActivateModifierNode`、`PointerHandlerModifierNode`（事件委托转发）、内部 `CustomDrawModifierNode`（绘制/量测委托 + Holder）；全部配描述符与 fluent 工厂（链侧 + 元素侧）；单测 4 例（写入、绘制期订阅失效、解析色、焦点环、键盘激活）通过，全量绿 |
| 2026-12-10 | M56 Tier1：Button/Tab/MenuItem 去专用绘制节点 | 删除 `ButtonDraw/TabDraw/MenuItemDraw` 与各自的 Observe/Key 兄弟类：三控件改为纯状态持有者（ButtonHandle/TabState/MenuItemState）+ 通用件拼装（StatefulBackground 解析委托（含 Tab 指示条边界选择器）/StatefulBorder 双层（含默认按钮内缩边）/FocusRing/Clickable 写 InteractionSource/通用 KeyActivate）；颜色规则留在工厂解析委托、读交互快照于绘制期（hover/press 自动重绘，删除观察节点）；`PopupNode.DefaultButton` 改为 `ButtonHandle` 类型，解析经 KeyActivate 的 Holder 回找；全量绿 |
| 2026-12-10 | M56 Tier2-Toggle：专用绘制节点收敛为通用 CustomDraw + 纯状态对象 | 删除 `ToggleDraw/Observe/Key` 三类：绘制与动画状态进纯状态对象 `ToggleState`（含源变化即时同步的动画驱动，InteractionSource 新增内部 Changed 通知），工厂以通用 `CustomDrawModifierNode` 委托承载绘制、`Clickable` 写交互快照、通用 `KeyActivate` 键盘激活；工厂守卫改走 Holder 类型判断；全量绿 |
| 2026-12-10 | M56 Tier2-Slider：状态对象 + 通用处理器 | 删除 `SliderDrawModifierNode`/`SliderPointerNode`/`SliderKeyNode`：值/档位/吸附/上报/双动画/绘制进纯状态对象 `SliderState`；指针走通用 `PointerHandlerModifierNode` 委托、键盘走通用 `KeyHandlerModifierNode`（新增，方向键类非激活键）、绘制走通用 `CustomDrawModifierNode`；全量绿 |
| 2026-12-10 | M56 Tier2-RangeSlider：状态对象 + 通用件 | 删除 `RangeSliderDraw/Pointer/ThumbKey/ThumbLayout` 四类：状态/绘制/指针/单拇指键盘进纯状态对象 `RangeSliderState`，绘制与拇指定位量测走通用 `CustomDraw` 委托、指针走通用处理器、拇指键盘走通用键盘处理器、整控件焦点环走通用 `FocusRing`（探针=任一拇指聚焦）；全量绿 |
| 2026-12-10 | M56 Tier2-Scrollbar：状态对象 + 通用件 | 删除 `ScrollbarDrawModifierNode`/`ScrollbarPointerNode`：展开/不透明动画、收缩倒计时、箭头连发、拖动翻页进纯状态对象 `ScrollbarState`，量测（含松约束紧测修复）与绘制走通用 `CustomDraw` 委托、指针走通用处理器；全量绿 |
| 2026-12-10 | M56 Tier2-Progress：状态对象 + 通用件 | 删除 `ProgressDrawModifierNode`：进度/相位循环/绘制进纯状态对象 `ProgressState`，量测与绘制走通用 `CustomDraw` 委托，语义同步仍在工厂；全量绿 |
| 2026-12-10 | M56 Scroll 内件：统一针脚 | `ScrollPointerInputNode`/`ScrollKeyInputNode`/`OverscrollGlowDrawNode` 删除：拖动逻辑进纯对象 `ScrollDragTracker`（宿主由针脚闭包捕获、父行为解析不变）、键盘逻辑进 `ScrollBehavior.OnKey`、发光进 `CustomDraw` 内容后委托；五容器（Scroll/Lazy 三件套/Pager）统一经 `ScrollPins.Attach` 接线；全量绿 |
| 2026-12-10 | M56 Tier3：保留型节点内部件通用化 | TextField 指针/键盘、日历格键/翻月指针（格观察节点本就无视觉效果、直接删除）、时间列指针/键、Numeric 步进指针/键、只读选择头观察节点（改走 InteractionSource 订阅、绘制读快照自动重绘）与键、编辑选择头箭头指针/键、Popup 外点/键——内部专用类全部删除，逻辑搬回宿主方法经通用 PointerHandler/KeyHandler 转发；全库 `*DrawModifierNode` 专用类清零（仅剩基类与通用 CustomDraw）；全量绿 |
| 2026-12-10 | M57 第一步：Animatable 绑定时钟 | `Animatable` 构造可选绑钟（执行环境）、`AnimateTo` 时钟参数改可选（缺省用绑定钟、仍无则直接落位，空钟回退收敛一处；组合执行器在场照常走过）；`UseAnimatable` 创建时绑 RenderContext 时钟，`AnimateValueAsState` 经绑定钟驱动仍要求上下文有时钟（原报错契约保留）；新增绑定钟推进/无钟落位两例测试，全量绿 |
| 2026-12-10 | M57 第二步：五状态对象删钟 | Toggle/Slider/RangeSlider/Scrollbar/Progress 的状态对象不再存时钟：动画在构造时绑进各自 Animatable（空钟行为收敛为 AnimateTo 内落位），延时循环（Scrollbar 连发/收缩倒计时）从动画对象取绑定钟，Scrollbar 构造时把钟绑进共享 ScrollState 的 Animatable 供翻页动画；全量绿 |
| 2026-12-10 | M57 第三步：滚动链时钟改绑定式 | `ScrollBehavior` 删除钟字段（构造时绑进 `ScrollState.Animatable` 与回弹效果，Clock/FrameClock 改为计算属性取绑定钟，换状态时经旧状态动画对象传播）；`ScrollState.FrameClock` 删除；LazyList/Pager 的定位动画与项动画改走绑定钟（项动画创建时绑定）；全量绿 |
| 2026-12-10 | M57 第四步：TextField 闪烁与 StateTransition 改绑定钟 | TextField 删除钟字段（闪烁循环经绑定动画对象取钟）；StateTransitionAnimationState 删钟（动画绑定于构造），StateTransition 工厂对象保留一份钟仅用于给后续子动画绑定（其唯一合法存钟点）；过渡播放本就是调用点传钟、无字段；全量绿 |
| 2026-12-10 | M57 第五步：剪贴板去穿线 + 收尾 | `TextFieldNode` 剪贴板提供者改为内部可写属性（工厂组装尾部按节点类型接线，引擎层仍是唯一替换点），选择头/NumericUpDown 构造器参数删除（同类审计结论：`ITextShaper` 属工厂边界装配服务、调度器与呈现器覆盖属宿主级替换点，均保留不动）；全量绿 |
| 2026-12-10 | M57 收尾：动画冒烟 | Demo 实测滑杆拖动 40→86、开关弹簧开→关（绑定钟驱动）、按钮点击/焦点环、滚动条拖动均正常；全库残余钟字段仅剩 `StateTransition` 工厂对象一处（为后续子动画绑定，属合法存钟点）与 `Animatable` 绑定钟本身 |
| 2026-12-10 | CompositionRef 合成动画洞口 | 新增 `CompositionRef`/`ICompositionTarget`/`CompositionRefModifierNode` 与 `UseCompositionRef()` 钩子 + `.CompositionRef()` fluent（元素与 Modifier 双侧）；渲染层 `AvaloniaCompositionTarget` 经显式关键帧动画启停单个节点视觉（Opacity/RotationAngle/Translation/Scale），Spring/未知属性快速失败；`CompositionNodeTree` 同步绑定/解绑并在旋转存活时恢复中心点。圆形不确定进度环绑定后改走服务端无限旋转（2000ms/圈、UI 零通知），未绑定回退相位循环；全量 712 测试通过 |
| 2026-12-10 | 进度环对齐 ModernWpf 托管实现 | 不确定型扫掠固定 160°、旋转周期改 1600ms（ModernWpf `ProgressRing.xaml` 故事板起始角 305→665 用 1.6s；`ProgressRingIndicator.cs` 默认扫掠 160），相位兜底同步同运动；圆环几何改比例公式（设计尺寸 32、半径 8、描边 1.5、缩放 1.77，40px 时半径 17.7/描边 3.32）。绘制指令仍 UI 线程录制、快照由合成线程回放，持续旋转由服务端关键帧动画求值（不通知 UI）；全量通过 |
| 2026-12-10 | M60 第一步：绘制同步脏集剪枝 | `Node` 新增子树视觉脏标记（失效冒泡/量测重跑/摆放移位三路置位、`Opacity`/`IsVisible`/`Clip.Insets`/`Radius` 设值补失效），`CompositionNodeTree.Update` 干净子树整棵剪掉（Popup 例外保证 SyncPopup 每趟、新视觉必全量）；新增剪枝/移位同步两例测试，全量 714 通过 |
| 2026-12-10 | M60 第二步：摆放剪枝 | `PlaceAt` 位置未变且子树摆放合法时跳过摆放闭包（判定置于观察作用域建立前，避免空读集误删摆放观察）；子树直量时顺链清祖先摆放合法位；新增闭包计数回归测试，全量通过 |
| 2026-12-10 | M60 第三步：组件作用域重组 | 引入 `ComponentElement`（含泛型参数版）+ 每组件独立 `RenderContext`/组合作用域（`ComponentRegistry` 登记）；子状态写只标脏本组件记录，引擎浅先深后只重渲染脏子树（祖先flush顺带清后代脏），根写仍整树；新增作用域三例测试，全量 718 通过 |
| 2026-12-10 | M60 收尾：诊断对比 | 同场景空闲 Demo：每 flush 视觉同步执行从全树 357 节点降至 5 个处理节点（`processed=5 pruned=66`，重录仍 5）；帧率 31.9→32.0 不变——此环境帧率上限为 RAF（约 32fps）而非 CPU，收益体现在单帧工作量与 CPU-bound 场景（滚动/拖动）余量；全量 718 通过 |
| 2026-12-10 | 线性进度条 composition 化 | 不确定型改 WinUI 模板双指示器：两指示器子节点（宽 40%/60%、全幅裁剪）经 `CompositionRef` 服务端平移关键帧（2s 周期、KeySpline (0.4,0,0.6,1)、端点照 `ProgressBar.cpp` 公式），未绑定走同公式相位兜底；不确定态轨道按模板隐藏；确定型快照绘制与值变动动画保持原样；全量 722 通过，Demo 目视指示段持续运动 |
| 2026-12-10 | 线性不确定型两处修复 | 指示器宽高改以最终条宽量测（原按可用宽放大数倍）；全幅 `Clip` 改钉在 `CustomDraw` 之前——原在之后时裁剪空间被布局修饰符收窄到内容测量宽（120）、指示器被裁到半条外（像素探针实证：跨度上限 119→修复后 199）；新增条宽基准与钉序回归测试，全量通过 |
| 2026-12-10 | 圆形进度环改 ModernWpf 结构 | 前景弧拆为自持子节点经 `CompositionRef` 服务端旋转（160° 固定扫掠、1600ms 一圈），包装快照只画静态轨道；未绑定走相位弧兜底、确定型快照不变；协调器跳过圆形自持子层；全量通过，Demo 目视前景弧原地旋转 |
| 2026-12-10 | 三库合并 + CompositionRef 直连 | Core/Declarative/Rendering 三工程合为单 `Reactor` 库（命名空间/文件夹不变，测试工程保持拆分）；新约定：允许引用 Avalonia 包但只用 Base 原语、禁控件（边界测试改为控件类型扫描）；`CompositionRef` 回到 Core 直持 `CompositionVisual`（mount/unmount 回调直拿原始对象），删接口与适配器两层，进度环方向修正为顺时针；全量 720 通过 |
| 2026-12-10 | TextShaper 反转纠正 | `AvaloniaTextShaper`/`AvaloniaTextLayout` 搬入 Core（仅用 Avalonia.Base），删 `ITextShaper`/`IAnnotatedTextShaper` 接口，节点与工厂直持具体类（方法虚化供测试替身子类以固定宽度替代），引擎/工厂/宿主构造不再强制传整形器；全量 720 通过 |

| 2026-12-10 | M61 决策：简单控件改 Component（去 NodeFactory 特殊分支） | 审计结论：Compose 第一方控件是 @Composable 函数（Component 层）而非 Element 种类；我们的去节点化停在组装层（专用 Node 子类→工厂组装 ContainerNode），声明层 Element 种类与 NodeFactory 的 12 条 Create/12 条 Update（带 Holder 类型匹配）/12 条 ExpectedKind 特殊分支原样保留。改法：12 个去节点化控件（Toggle 三件/Slider/RangeSlider/Progress 两件/Tab/TabRow/Button/MenuItem/Scrollbar）改为 Component 子类，Render 返回通用自组装标记元素，NodeFactory 只留一条通用分支（组装逻辑归控件自己的工厂方法，现有组装代码不动）；控件状态仍住组装节点侧（与现行一致），组件实例按既有约定由父稳定持有。分阶段迁移（Toggle/Progress/Slider/Button 系/Scrollbar），每阶段全量绿 |

| 2026-12-10 | M61 落地：12 控件全改 Component | 开关三件/Slider/RangeSlider/Progress 两件/Button/Tab/TabRow/MenuItem/Scrollbar 改为组件类（ToggleProps/SliderProps/RangeSliderProps/ProgressProps/ButtonProps/TabProps/TabRowProps/MenuItemProps/ScrollbarProps），Render 返回通用自组装标记元素（AssembledControlElement + IAssembledControl 组装面，CreateNode/UpdateNode 委托既有组装工厂，组装代码不动、状态仍住组装节点）；NodeFactory 删除全部 12 条 Create/Update 特殊分支与 ExpectedKind 映射（只剩一条通用组装分支 + CanReuse 通用判定），ElementKind 删除 12 个成员，协调器 Matches 改走工厂 CanReuse，自组装标记带「自持子层」声明（Progress 前景层/RangeSlider 拇指）跳过子层协调；Popup 默认按钮类型改 Element；下拉合成菜单项改组件元素（实例按索引缓存）；新增 AssembledControlTests（组装根复用 + 自持子层存活）两例；Demo/AppDemo 全量迁移（字段持有实例）；全量 723 通过（Core 518 + Declarative 59 + Rendering 121 + Pixel 25），双 Demo 构建零警告 |


| 2026-12-10 | M62 第二步：控件入口与注册表 | 在 RenderContext/Component 上加 Compose 式入口（Switch/Checkbox/RadioButton/Slider/RangeSlider/LinearProgress/CircularProgress/Button/Tab/TabRow/MenuItem/Scrollbar）：按钩子槽位记住组件实例（等效 remember），调用点只写函数调用、不再持有实例字段、不再手写 ComponentElement 包装；新增公开 ControlRegistry（按 ControlSlot 槽位→组件工厂，默认内置实现，可整套/部分覆盖换肤，宿主创建时注入），只覆盖视觉控件槽位——布局/滚动/虚拟化等能力控件保持内建、不进注册表；Demo/AppDemo/测试调用点全量迁入口写法，字段持有全删；新增注册表替换验证一例；全量绿 |

| 2026-12-10 | M63 收尾：组装声明式化、删标记通道 | 12 控件组装改声明式：新增 CustomDraw/Focusable/Semantics/MinSize 描述符（语义配置整体拷贝快照判等、焦点/语义支持预置节点模式、CustomDraw 携带 Holder 与稳定委托），各控件 Render 直接产出容器元素树（尺寸/绘制/点击/焦点/语义/键盘全走描述符；Slider/RangeSlider/Button 的焦点与语义节点由组件预创建交给状态对象）；Core 侧 12 套命令式组装工厂全删（仅留状态回找）；标记通道（IAssembledControl/AssembledControlElement）与 NodeKind 控件种类成员删除，NodeFactory 回归纯通用翻译；约 98 处工厂直测改引擎夹具（宿主组件+入口调用+按 Holder 找组装根）；全量 724 通过（518+60+121+25），双 Demo 构建零警告 |

| 2026-12-10 | M64 收尾审计 | 全控件按修正后 M56 口径整理完毕：专属绘制 Node 类清零（仅剩通用 Background/Border/Clip/Stateful*/FocusRing/CustomDraw）；Stateful 背景/边框解析委托只剩公开 fluent API（ElementFluentExtensions），第一方控件内部零使用；五个 *Control 静态类删除（Toggle 仅留 Width/Role/State/Activate 小助手），测试改直取 Holder；公开 Modifier.CustomDraw fluent 入口落地，第一方组件与第三方共用同一绘制机制（节点保持内部）。全量 724 通过，双 Demo 构建零警告 |
| 2026-12-10 | M65 第一步：放置模式基础（FlyoutPlacementMode） | 五角 PopupPlacement 枚举 replaced by FlyoutPlacementMode（WinUI FlyoutPlacementMode 九值：主轴侧+次轴对齐变体+Center）；PopupNode.ComputePlacement 统一计算（主侧放不下且对侧放得下才翻面、居中项对齐优先于模式纵向、末尾钳进宿主），宿主内嵌与 AvaloniaPopupPresenter 共用同一计算（呈现器以左上角点锚定、不再让 Avalonia 重算模式）；新增 AnchorNodeOverride 显式锚点（Dropdown/DatePicker/TimePicker 量测时接好锚头、协调器合成下拉同步接线）；MaxPopupHeight/CenterItemIndex 进入 PopupElement；新增翻面/双侧不放/居中对齐三例计算测试，全量通过 |
| 2026-12-10 | M65 第二步：ComboBox 组件 | 新增 ComboBoxComponent + ComboBox() 入口 + ControlSlot.ComboBox 注册槽：非编辑形态展开时选中项居中压住选择头中心原地展开（无选中回落首项居中、无高亮）、选中项高亮（MenuItemProps.Selected，底色+语义 Selected）；可编辑形态贴边下落、放不下翻上（Top 模式翻面）；开闭组件内自管、选择/文本受控回写；ExposedDropdownElement/EditableExposedDropdownElement/DropdownMenuElement 增 SelectedIndex/CenterItemIndex/MaxPopupHeight/PlacementMode 并透传 PopupElement；ComputePlacement 改宿主矩形入参（内嵌路径本地系钳位下界为宿主根原点，居中对齐不再被本地原点误钳）；新增 ComboBox 四例测试（居中对齐几何/点选回写/再点关闭/可编辑点选），全量 731 通过，双 Demo 零警告 |
| 2026-12-10 | M65 第三步：ContextMenu 右键菜单 | 新增 ContextMenuComponent + ContextMenu() 入口（浮层能力件、不进注册表）：右键（Secondary 按下）以点击点为锚开菜单（PlacementMode 默认 Top、边缘翻面钳位），点菜单项自动关闭（项外包观察者、Final 趟收主按钮释放——内层 Clickable 已消费变更、外层 Clickable 不触发）；PopupNode 增 AnchorPointLocal 点锚（父本地坐标，内嵌直用、呈现器按父根坐标换算），PopupElement.AnchorPoint 透传；开闭组件内自管；新增两例测试（点位落位+点项激活关闭/左键不开+外点关闭），全量 733 通过 |
| 2026-12-10 | M65 第四步：Flyout + Tooltip | 新增 FlyoutComponent/TooltipComponent + 同名入口（均浮层能力件、不进注册表）：Flyout 锚点点击（Final 趟观察锚点子树主按钮释放）开关、内容任意、外点关闭；Tooltip 悬停 Enter 经绑定帧钟 Animatable（TweenSpec 延迟段）满延迟显示、Exit/Press 立即取消隐藏（代次守卫、无常驻定时器），DismissOnOutsideClick=false 只拦截不关；两例测试（开关/外点、延迟显示/离开隐藏，手动帧钟推进），全量 735 通过，双 Demo 零警告；余项：SplitOpen 打开动画、触摸 pannable 布局、长列表滚动面板视后续 |
| 2026-12-10 | M65 第五步：下拉长列表滚动面板 | 合成下拉面板外包滚动视口（ScrollElement 横轴不填充，ScrollNode 增 FillCrossAxis 开关、默认填满）：PopupNode 量测端按 MaxPopupHeight 封顶内容高（两路）；打开居中滚由 PopupNode 量测尾完成（居中项滚到视口中央、仅组合变化时重滚，摆放公式感知偏移——面板顶 = 锚中心 − 视口半高，与列表长度无关；呈现器同步读同偏移）；滚动状态按宿主身份路径缓存在协调器（合成元素每帧新建、状态须同实例）；ComboBox 增 MaxVisibleItems（按项高 36 折算封顶）；新增长列表一例（封顶 144/偏移 162/选中项压锚中心），全量 736 通过，双 Demo 零警告（Demo ComboBox 改 8 项见 4 项演示）|
| 2026-12-10 | M65 第六步：SplitOpen 打开动画 | 新增 SplitTransition 过渡预设（枢轴行竖向缩放）：绑定器 Accumulate 增竖向乘子+枢轴占比、入场/离场以 CenterPoint=枢轴行×视觉高为不动点竖直缩放（视觉尺寸在状态机前同步保证首合同样正确）；协调器合成面板在居中项模式挂 Split（167ms，枢轴按项数/上限/当前偏移估算，与选中行中心对齐）；ContextMenu 面板加淡入+自锚点轻缩放（PopupThemeAnimation 近似）；注意呈现器模式关窗即收、离场动画可能被截（v1 近似）；新增绑定器枢轴一例 + 面板枢轴占比断言，相关用例改帧钟推进越过离场保留，全量 737 通过 |
| 2026-12-10 | M65 第七步：面板宽度对齐选择头 + 浮层阴影 | 用户目视发现面板按内容缩窄：选择器类面板宽对齐选择头（定宽钉列容器使列 Stretch 两趟拿到定宽；Column/RowLayout Stretch 改两趟语义——定约束填满、否则最宽/最高项，工厂补传对齐到 Column/Row；组件包装层新增自声明 PropagateMinConstraints（仅 MenuItem 声明，整行命中，默认关不破坏 Progress 等自然尺寸组件）；新增 FillMaxWidth 修饰符（备用，当前无挂载）。浮层阴影：PopupShadow 分层扩边假阴影（无模糊原语的近似，静态委托保描述符相等）挂下拉/右键面板最外层（先于裁剪），PopupNode 弹窗树模式按 ShadowMargin 预留边距防窗界裁剪、呈现器同步扣除边距对齐，PopupElement 透传；新增长边距一例 + 透传断言，全量 739 通过 |
| 2026-12-10 | M65 第八步：Split 改真裁剪动画 + 滚动冻结 + 面板实色 | 按 WinUI 源码（ThemeAnimations.cpp SplitOpen：ClipScaleY 0.50→满值、原点恒 0.5、250ms、CubicBezier(0,0,0,1)、内容不缩放）重做：SplitClipState 以快照内缩动画复现（进度逐帧改 Clip 上下内缩、几何同步重建，250ms、闭合比 0.5、枢轴=选中行中心占比；离场反向收拢，面板挂 Exit(Fade) 保活叠播；原缩放版 Transition.Split 保留为一般竖向缩放预设并注明区别）；摆放滚动偏移改打开沿冻结（PlacementScrollOffset，用户滚动不再漂移面板；长列表用例补滚动后位置断言）；阴影入场等待同步 250ms，ContextMenu 动画时长同步 250ms；面板背景改实色（下拉/右键 SolidBackgroundFillColorQuarternary、Tooltip ...Tertiary——独立弹窗窗背后是桌面，半透明卡片色会透底发灰；亚克力核查：Avalonia 12 无公开窗口级透明材质入口，AcrylicBrush 仅窗口内绘制，独立窗模式不可行，实色为当前正解）；全量 741 通过 |
| 2026-12-10 | M65 第九步：裁剪窗播完残裁修复 | 用户静止截图实证：窗高=面板高但枢轴偏离 0.5 时另一侧内缩残留（底行被切、选中行只剩底色字被切在窗外）。双修：窗高长到“以枢轴覆盖全高”（2×max(到顶,到底)，同 WinUI finalClipScaleY 按偏移放大）保证播完归零；枢轴改首帧按实际几何算（居中项、冻结偏移、视口高均已量测就位，合成期估算用的是上次滚动的过期偏移——这是残裁主因）。全量通过 |
| 2026-12-10 | M65 第十步：_presenter 首帧预落位防跳变 | 用户实证：开窗瞬间选中项先跳到中间再播动画。根因是呈现器首帧（弹窗树未量测）按锚点尺寸 + 零偏移估算摆放，量测居中滚落位后窗口再跳一次。修复：PopupNode.TryEstimateUnmeasuredContent 按已建节点结构（项数）与项高 36 预估内容尺寸/逐项高/居中滚落位偏移（含边距），呈现器未量测时走此估算，首帧即最终落位。全量通过 |
| 2026-12-10 | M65 第十一步：离场禁止居中重滚 | 用户澄清真实场景：展开后手动滚动、再点选一项——点选使选中索引变化，触发居中滚在离场收拢期间重落位（内容先瞬移到与框体重叠、再播收缩）。修复：SnapScrollToCenterItem 在 Exiting 时直接返回（收拢全程保持用户点击时的滚动位置）；重开沿（非离场）仍按新选中居中。新增“手动滚动后点选”用例断言收拢期偏移不变（50），全量通过。第十步首帧预估保留（无害的首帧近似） |
| 2026-12-10 | M65 第十二步：摆放冻结整对（项中心位置） | 第十一步后用户截图复验仍跳：真因是只冻结了偏移、选中变化后用新累计高与旧偏移配对算摆放，面板位置随之跳（内容本身不滚由第十一步保证）。修复：冻结量改为「居中项中心在视口中的位置」整对（PlacementItemCenterY，落位时捕获、新旧选中/滚动都不变），ComputePlacement 与呈现器已量测路径优先用冻结对，未量测估算仍走累计高−预估偏移；手动滚动用例补面板顶 Y 不变断言。全量通过 |
| 2026-12-10 | M65 第十三步：选中后短淡出（不收拢）+ 诊断日志实测 | 用户定调：选中之后不需要收缩动画（WinUI 现状为跳变切除），给面板加个短淡出即可。修复：SplitClipState 离场不再反向收拢（进度恒全开）、面板 Exit(Fade) 保活改 120ms 短淡出（内容在淡出期间静止）；此前两轮“跳变”定位靠环境开关诊断日志（ScrollDiagnostics 通道：居中滚判定 + 呈现器摆放变化）+ UIAutomation 驱动 Demo 实测复现确认（滚动后点选时 snap 被 BLOCKED、摆放 rect 不变的完整日志链）。全量通过 |
| 2026-12-10 | M65 第十四步：ComboBox 样式对齐 WinUI + hover 重合成 | 对照 generic.xaml ComboBox 模板/主题资源：折叠态选择头改按钮样实底三态（ComboBoxBackground AltMediumLow≈SolidBackgroundBase、PointerOver=Tertiary、Pressed=Secondary，聚焦accent底条保留 Win11 语义；箭头列 32 居中）；选中项改强调色淡底（Accent 20%/悬停30%/按下38%）+左缘 3px 强调竖条（对齐截图）；下拉/右键面板圆角 4→8（Win11 浮层）。hover 时灵时不灵修复：处理器记最后指针位置，滚轮派发后即时重合成 + CompositionRoot 每次 Arrange 后 RefreshHover（静止光标下内容滚动/布局变化时 Enter/Exit 差分纠正），新增静止光标滚动刷新用例。全量 743 通过 |
| 2026-12-10 | M65 第十五步：面板内边距 + 重开回中 + hover 刷新挂载点 | 用户复验三问题：①选中项样式/面板缺 padding——面板列加 4px 四边内边距（下拉内容边距 0,4,0,4 + 项高亮内缩观感），居中滚与裁剪枢轴的累计高同步计入上内边距（读 Padding 策略的 Insets）；圆角按 Win11 覆盖层 8（模板 PopupBorder 本身未设、控件级令牌为 4，用户指认以覆盖层为准）。②hover 两端项：实测（UIA+真实鼠标移动+hover 日志）移动时两端 Enter 正常，缺口在开场裁剪动画期（项被窗揭示后光标静止、无 Move 且无布局帧，永不合成）——RefreshHover 挂载点从 Arrange 移到每次树同步（UpdateTree，覆盖纯绘制帧）；Core 两端残片用例锁定。③重开不回中：居中滚改为打开沿武装（关闭量测重新武装、打开必滚），不再只认索引/项数变化；新增“手动滚走→外点关闭→重开回中”用例。全量通过 |
| 2026-12-11 | M65 第十六步：方向键菜单导航 + 默认高度上限 | PopupNode 键盘处理加上下键循环移动焦点（文档顺序、到头回绕，排除滚动视口自身 Focusable——回绕落点曾误入 ScrollNode 焦点，已修），获焦项自动滚入可见（BringIntoViewOnFocusChange 语义）；ComboBox 未给上限时默认 504（WinUI MaxDropDownHeight 默认；项高 36 折算的 MaxVisibleItems 仍优先）。新增方向键回绕+滚动用例（含 ScrollNode 焦点干扰回归）。全量通过 |
| 2026-12-11 | M65 第十七步：打字跳转（关闭选项 / 打开跳焦） | 关闭态：选择头节点接选项表+回写回调（协调器合成锚点透传、工厂接线），可打印字符循环选下一同首字项（不展开，WinUI 语义）；打开态：PopupNode 按字符跳焦到下一同首字菜单项并滚入可见（同字连按循环）。多字符增量缓冲未做（单字循环等价覆盖同首字场景）。新增两组用例（打开态循环+无匹配放行、关闭态选乙不展开）。全量通过 |
| 2026-12-11 | M65 第十八步：滚轮脉冲经嵌套连接（拦截生效） | 用户实测拦截拖动开关无效：根因是鼠标整数格滚轮速度脉冲路径（即时一截+衰减续行）直调 PerformLogical、完全绕过 INestedScrollConnection（旧文档曾写为有意适配）。修复：两处统一改走 DispatchRawDelta（前置/后置消费同样生效；无连接时等价旧行为），拦截连接可挡住滚轮（含续行步逐帧）；Demo 拦截连接补 OnPreFling 全吃（松手飞行同步拦截）。新增整数格滚轮拦截用例（即时+续行双阶段断言）。全量通过 |
| 2026-12-11 | M65 第十九步：弹窗滚动屏障（级联不穿透宿主） | 用户澄清语义边界：外部普通嵌套保持既有行为（滚轮到界让位外层、触摸不传，这正是第十八步保留的无连接等价路径）；弹窗内滚动到界不得穿透宿主页面（拖拽时页面跟着滚为 bug）。修复：PopupNode 成为滚动链屏障——其子树内拖动到界转回弹在本窗结算并消费、滚轮到界消费不再落穿、飞行余量链与祖先取消均不跨界（ResolveParentBehavior/CancelAncestorScrolling 见 PopupNode 即停）；外部嵌套（无 PopupNode 祖先）行为完全不变。新增两例（拖动到界回弹不穿透、滚轮到界不落穿，对照夹具预置外层偏移作判别）。全量通过 |
| 2026-12-11 | M65 第二十步：阴影独立 element（状态动画驱动） | 按用户定调：阴影不走组合 Delay（已核查 Avalonia 组合几何无可动画尺寸属性，裁剪动画只能UI线程快照内缩），做成面板外层独立 element（单独视觉），延时淡入/离场淡出由 PopupShadowState 的 Animatable 驱动（250ms 后淡入 200ms、离场反向 120ms）；面板本体去掉阴影绘制层，包裹层仅裁剪模式挂 Exit(Fade) 保活（其余面板保持即时移除）。ItemsPanelOf 改按滚动视口定位（穿透包裹层）。新增阴影离场淡出用例。全量通过 |
| 2026-12-11 | M65 第二十一步：通用 DropShadow modifier + fluent（替代阴影状态类） | 用户复验指正：状态对象式阴影绕远了，modifier 与 fluent API 中的 DropShadow 必须保留并对齐 Compose。落地：Core 新增 DropShadow DrawModifierNode + DropShadowElement 描述符（BlurRadius/Color/Radius/Offset 分层绘制）；ElementFluentExtensions 新增 Modifier.Shadow 与 Element.Shadow（默认 elevation 4 的默认阴影行为，elevation×2 折算模糊半径）；弹窗侧改用「包裹层普通容器 + DropShadow modifier + Transition(Fade, 延时250ms+200ms)」——延时淡入由规格 Delay 承接（绑定器补 DelayBehavior=首帧行为，无延迟规格不受影响）；离场保留时长扣除入场延迟（ExitDuration excludes delay）。删除 PopupShadowState 与其用例，换通用绘制/保活/绑定三例。全量通过 |
| 2026-12-11 | M66 动画体系定版（一、二步先行，规格合并待议） | 经多轮讨论定版：动画分三类——①挂载/离场（独立 Modifier，组合执行）②命令式 UI 线程（Animatable 原语，带反馈）③值变化自动补间（纯视觉走组合通道、快照值走 UI 线程，按是否需要中间值分流）。二步落地：GraphicsLayer 改名 VisualProperties 并全拆标量通道（opacity/translationX/Y/scaleX/Y/rotation 六值 + 六个可选插值器 + scalePivot/rotationPivot 双枢轴）；插值器与值同节点参数拆开；多次声明按字段合并（未写不碰）；双枢轴异播拆嵌套元素；fluent 提供逐属性合并糖（.Opacity/.Translation/.Scale/.Rotation）补元素 scale API 缺口。规格体系（Repeat 并入 TweenSpec 工厂、物理弹簧出规格）与 Animatable 稳定身份合并讨论后置。三步：RangeSlider 双内点迁独立元素 + VisualProperties（与既有 Slider 内点同形，通道分离完成）。复验修正：Slider 内点原偏移与缩放同节点使偏移量被卷入枢轴致内点漂移，改嵌套放置（外层只偏移、内层缩放/绘制，RangeSlider 同本就为此形），居中断言锁定。同法推广：RadioButton 中心点/按下小圆点、Checkbox 对勾/横杠拆独立元素走视觉属性缩放/不透明度（交互快照派生目标，删两只字形 Animatable），外圈/盒体颜色交叉渐变仍快照层（Switch 未动）。UseTransition 补槽位注册（返回作用域对象，调用时内部游标归零、同槽位同对象更新规格/选择器、两帧未消费摘除停播），圆形进度周期对齐 ModernWpf 1.6s；Animatable.AnimateTo 补显式初速重载（不传继承当前速度，衰减仍走指数规格、经该参数交接松手速度）。RangeSlider 焦点环曾缩成原点小点（自定义量测不量内层致内容空间记零），协调器回退输出尺寸修复；文本光标改独立子节点 + 组合硬闪烁关键帧（删逐帧时钟等待循环，聚焦空闲零帧）。全量 773 通过（Core 546 + Declarative 75 + Rendering 125 + Pixel 27），Demo 构建零警告并目视复核居中。 |
| 2026-12-11 | M67 决策：嵌套滚动按来源分流（触摸拖拽/惯性/滚轮/程序化） | 经与用户讨论定版矩阵：①触摸拖拽：祖先链派发（pre 由外向内给祖先连接机会、post 剩余由内向外链父级滚动器，全链无人消费才最内层回弹）；②触摸惯性：仅 pre/postFling 起止派发，触底剩余速度链父级、无父吸收回弹脉冲，逐帧不派发（fling 帧过连接派发议案搁置，见正文 Q4）；③鼠标滚轮：整数格即时截与触控板分数增量同样走链式派发，速度续行触底剩余速度先吃掉（后续事件自然向上路由）；④触控板：系统已拟合惯性，硬跳直落、不做帧动画与速度跟踪（现状保留）；⑤程序化（ScrollTo/ScrollToItem/AnimateScrollToItem/滚动条）不派发不链不回弹（现状保留）；⑥BringIntoView 改纯逻辑滚动（不经连接、不结算回弹存量，对标 Compose semanticsScrollBy dispatchNestedScroll=false）；⑦键盘维持 UserInput。弹窗屏障横贯全部来源不变。实施：DispatchRawDelta 之外新增链式入口供拖动与滚轮直落路径使用，单驱动（最内层追踪器）+事件级已链标记防祖先追踪器重复驱动。 |
| 2026-12-11 | M67 浮层统计改口径（刷新趟为主、RAF 为辅） | 帧浮层不再以 RAF 帧率为主指标：直写通路（拖动/滚动跟手）全程不走帧时钟，RAF 数字在拖拽中恒为 0、误导。新口径：底部条形图每条 = 一趟完整刷新（Arrange 全程或独立绘制刷新）的总耗时，堆叠下段树同步（深色）、上段摆放+语义（浅色），着色按总高绿 ≤8ms/黄 ≤16.7ms/红更久、白线 16.7ms 帧预算；左上主数字 = 近 1 秒刷新趟数（趟/秒，空闲衰减归零），小字附带 RAF FPS 作动画节拍诊断。新增 `FlushPassRecorder` 环形记录器（与 FrameTimeRecorder 同构）；喂数点在 `ArrangeOverride`（已有三段计时复用）与 `ScheduleDrawFlush`（处理节点数为零的空趟不记录，节点树新增 `CountProcessed/LastProcessedCount`）；计时只在浮层开启时启动。新增记录器三例单测，像素测试改喂趟样本；全量 780 通过（Core 550 + Declarative 75 + Rendering 128 + Pixel 27），Demo 开浮层拖虚拟列表目视条形实时生长。绘制刷新帧合并随行落地：`ScheduleDrawFlush` 改 Render 优先级投递合并（帧内多次绘制失效只刷一趟，趟速回落至呈现率量级；arrange 路径不动——Avalonia 布局失效本就按帧合并，语义依赖摆放结果须本趟完成）；全量 780 通过，虚拟列表拖拽条密度以 arrange 趟为主（符合预期）。 |
| 2026-12-11 | M67 悬停冻结修复（失效冒泡断裂） | 用户实测 ComboBox 面板滚轮滚动停稳后悬停高亮卡死、移动鼠标不再切换（拖拽路径无此问题）。根因不在合成（日志证明 Enter/Exit 正常派发）：节点靠量测执行置失效（只置旗标不发事件），而 `InvalidateDraw/InvalidateMeasure/InvalidateArrange` 对已失效节点早退不冒泡——旗标链断在列容器，根永远收不到绘制失效；且 `DrawSelfSections/DrawSelf` 只置 `_isSelfDrawValid` 不置 `IsDrawValid`，有效性旗标永久不对称。修复：三处失效方法去掉早退、无条件置旗标发事件并向父冒泡；`DrawSelf/DrawSelfSections` 补 `IsDrawValid=true`；绘制投递同时 `InvalidateVisual` 保证帧被调度。新增回归：量测置失效后绘制失效必须冒泡到根事件、DrawSelfSections 恢复绘制有效性、滚轮停稳后移动换项的 Core 级与像素级端到端用例；全量 784 通过（Core 553 + Declarative 75 + Rendering 128 + Pixel 28）。 |
| 2026-12-11 | M67 ComboBoxItem 独立组件（新版模板样式） | 按微软新版 ComboBoxItem 模板（ComboBox_themeresources 与 _perf2026 视觉一致：仅 Storyboard→Setters 性能重构）拆出独立 `ComboBoxItemComponent`/`ComboBoxItemProps`：底色内缩 (5,2,5,2)、圆角 3、状态底色模板映射（Selected=Secondary、SelectedUnfocused/SelectedPointerOver=Tertiary、SelectedPressed/SelectedDisabled=Secondary、PointerOver=Secondary、Pressed=Tertiary）、选中药丸 3×16 居中（按下缩到 0.625 倍高）填充 AccentFillColorDefault；内容内边距吸收外边距 (16,7,16,9)，面板列内边距选择器类归零（模板边框内边距 0）。`MenuItemComponent` 回归纯 MenuFlyoutItem 三态底（删除选中强调色分支，Selected 语义归 ComboBoxItem）。ListItem 独立组件留待后续。4 例居中几何测试随内边距归零同步预期（偏移 -4、面板顶 +4，选中项中心不变式保持）；全量 784 通过。 |
| 2026-12-11 | M67 DropdownMenuItem 独立组件（MenuFlyout 模板一比一） | 按用户定版（Compose 的同名件含右键菜单能力、与选择器项不是一回事，故不用其名拆分逻辑）：新建 `DropdownMenuItemComponent`/`DropdownMenuItemProps` + `DropdownMenuItem()` 入口 + 注册表槽位 `ControlSlot.DropdownMenuItem`，承接右键菜单与 MenuBar 下拉（后续）；`MenuItemComponent` 旧件删除（入口/槽位/测试调用点全量迁移）。样式对 WinUI `MenuFlyoutItem` 模板（perf2026 与现行视觉一致）：LayoutRoot 外边距 (4,2,4,2)、圆角 ControlCornerRadius(4)、内边距窄档 (11,4,11,5)（桌面鼠标调用口径，触摸宽档待调用来源接线）、三态底 PointerOver=Secondary/Pressed=Tertiary/Disabled=Transparent；能力面：前置图标位（16 盒、占位 28）、勾选（Checked 多段线字形，Toggle 模板口径）/单选（Radio 实心点）指示列（Checked 可空：空=无指示列）、右侧快捷键文本（Caption 字号、次级前景色、左间隔 24，纯展示未绑加速键）、子菜单箭头（HasSubmenu 显示 ›，子菜单面板未接线）。面板容器上下内边距同时修正：选择器类按 `ComboBoxDropdownContentMargin(0,4)` 取 (0,4,0,4)（首行底色距边 7px 与模板一致），居中几何测试预期回滚（垂直恢复原值）。Demo 下拉菜单三项接单选勾选、右键菜单两项接快捷键文本展示。全量 784 通过。 |
| 2026-12-11 | M67 悬停冻结修复（失效冒泡断裂） | 用户实测 ComboBox 面板滚轮滚动停稳后悬停高亮卡死、移动鼠标不再切换（拖拽路径无此问题）。根因不在合成（日志证明 Enter/Exit 正常派发）：节点靠量测执行置失效（只置旗标不发事件），而 `InvalidateDraw/InvalidateMeasure/InvalidateArrange` 对已失效节点早退不冒泡——旗标链断在列容器，根永远收不到绘制失效；且 `DrawSelfSections/DrawSelf` 只置 `_isSelfDrawValid` 不置 `IsDrawValid`，有效性旗标永久不对称。修复：三处失效方法去掉早退、无条件置旗标发事件并向父冒泡（深度有限，直查 Compose 语义一致）；`DrawSelf/DrawSelfSections` 补 `IsDrawValid=true`；绘制投递同时 `InvalidateVisual` 保证帧被调度。新增回归：量测置失效后绘制失效必须冒泡到根事件、DrawSelfSections 恢复绘制有效性、滚轮停稳后移动换项的 Core 级与像素级端到端用例；全量 784 通过（Core 553 + Declarative 75 + Rendering 128 + Pixel 28）。 |
| 2026-12-11 | M68 Popup 宿主/内容双树解耦（已实施） | 用户定原则（.NET 层用户永不接触 Node，Component/Element 树与 Node 树不必同构，父子关系可另行托管）、具体方式由实现方定版：①PopupNode 拆为同类双实例且角色创建期定死——宿主实例只作锚点占位（无子级、MeasureCore 恒零尺寸、不挂指针/键盘处理器），内容实例为弹窗树根（永久脱离宿主父链，量测取内容尺寸+阴影边距、居中滚/外点/Escape/焦点陷阱处理全在此实例）；两实例共持一份 PopupState（放置模式/偏移/居中项/最大高/阴影边距/关闭请求/焦点陷阱/默认按钮），工厂创建与更新时一次写入，不再靠 IsPopupRoot 翻转与 Presenter 是否已赋值决定分支，Presenter==null 的内联占位分支删除（无呈现器时内容根可独立量测、仅测试用）。②协调器双目标同步：PopupElement 在宿主树只协调占位实例，Content 元素按逻辑身份路径协调进内容根的子层（物理父节点与逻辑父路径分离，NodeIdentity 本就是逻辑路径）；默认按钮解析、离场保活都作用在内容根子树。③呈现器按宿主占位实例为键托管内容根（SetRoot 只发生在内容实例上、一次）、宿主每次树同步只负责向呈现器报告锚点矩形与开闭（重摆窗口）；呈现器在引擎/宿主构造期注入工厂、出生即接线，删除 CompositionNodeTree 的迟到 ??= 赋值与 6266762 的 firstAssign 重量测补丁；焦点跨树靠 PopupState 的捕获/恢复外部焦点回调桥接（渲染层接线）。④ContextMenu/Flyout/Tooltip/ComboBox 的 Element 用法不变（解耦只发生在协调器以下），DropdownMenuNode 的丢尺寸特判后续简化（本步保留）。⑤嵌套 Popup（子菜单）天然递归：内层占位在外层弹窗树、内层内容根再开一窗。验收：PopupElement 直挂 Column/Box 任意父容器、开/关全程宿主同级元素位置不变（新增回归）、ComboBox 与右键菜单 Demo 目视、离场淡出在呈现器模式下沿现状截断（另行议）。未提交的 [popup-measure]/[popup-sync] 诊断日志已还原删除。实施：PopupNode 拆同类双实例（PopupRole.Host 宿主占位恒零无子级 / ContentRoot 内容根独立量测，共持 PopupState，CreatePair 配对、角色终生不变，删 Presenter/IsPopupRoot 条件分支与内联占位路径）；协调器双目标同步（Content 按逻辑身份进内容根子层）；NodeFactory 创建配对、Update 写共享状态、默认按钮在内容根子树解析；呈现器以宿主实例为键、SetRoot 只作用内容根、焦点桥 CaptureExternalFocus 接线宿主 FocusOwner、删迟到赋值与 6266762 重量测补丁；Dropdown/DatePicker/TimePicker 打开沿聚焦改走内容根。测试全量迁移（内容经 ContentRoot 查找/量测/派发，几何断言走统一摆放计算）+ 新增 Column 不撑开回归（Open_Popup_Does_Not_Push_Siblings_In_Column）；全量 785 通过（Core 554 + Declarative 75 + Rendering 128 + Pixel 28）。 |
| 2026-12-11 | M69 Popup 改 modifier 锚点主路径（已实施，含先删后复活 PopupElement 糖） | 用户定版能力面（与实现方讨论后）：①PopupElement 先行删除，全部内部用法（Flyout/Tooltip/ContextMenu/合成下拉面板）迁到 anchor modifier 主路径，modifier 完全做好后再复活 PopupElement 作糖——糖形态为零尺寸占位元素、自身节点挂 popup modifier（内容与定义由此承载）、锚回落父级节点矩形（须置于 Box 类裹锚容器内，与今日 Flyout 结构一致）；②定位元素由 modifier 指定：想挂给谁就挂给谁，modifier 携带内容 Element 树与放置定义，描述符相等判定下每次渲染经 Update 刷新内容引用，协调器按「锚点身份 + \ 段」双目标同步进内容根，配对状态住 modifier 节点（Reset 不得清配对），封装语义与 Clickable 等追加型 modifier 一致；③自定义放置策略回调（入参：已量测的内容尺寸、锚矩形、界、模式偏好、偏移；出参：面板左上角坐标），系统不钳制、不二次修正，内置 FlyoutPlacementMode 与自定义回调同口径调用；④显示前同步量测内容根取得真实尺寸再摆放，删除呈现器编造估算路径；⑤装饰归内容：删 ShadowMargin/PopupElement 边距字段与全部双边距补偿，合成面板与 ContextMenu 内容自带阴影空间（外层 Padding），PopupNode 根量测即内容尺寸、定位按该尺寸（装饰空间含在内）、阴影绘制不越自身边界；⑥轻触关闭对齐 WinUI 单一开关 IsLightDismissEnabled（默认开，同时管外点与 Escape），三处（Core 指针、Core 键盘、Avalonia Popup）同读此值，删 DismissOnOutsideClick 命名；⑦跟随：内容尺寸变化（内容根失效事件）、锚移动/尺寸变化（宿主重排趟同步锚节点）、宿主窗口移动/缩放与屏幕变化（顶层事件订阅）三路合并投递重新同步并重invoke策略（自定义回调每次重同步都被调用）；⑧锚点形态统一：节点锚（自身/父级糖）与点锚（右键点，父本地坐标）共存，锚矩形解析归 Core。实施：PopupNode 收敛为内容根唯一角色（删 Role/CreatePair/AnchorNodeOverride/TryEstimate）；新增 PopupAnchorModifierNode（配对状态+内容根住 modifier 节点）与 Declarative 描述符 PopupAnchorElement（携带内容 Element 树，相等判定只比定义字段）；协调器泛化下降（锚身份+\ 段双目标同步、自持子层元素同样适用）；Flyout/Tooltip/ContextMenu/合成下拉（ComboBox/菜单/日期/时间共用）全量迁 modifier 形态，PopupElement 删除后以糖形态复活（零尺寸占位+自身挂 modifier+锚回落父级，AnchorToParent）；装饰归内容——删 ShadowMargin，合成面板与右键面板外包 Padding(12) 提供阴影空间，MaxPopupHeight 口径加回两倍边距保持面板封顶不变，ComputePlacement 回到纯内容尺寸口径（双边距补偿全删）；自定义策略 PopupPlacementStrategy 进 PopupPlacementContext(已量测尺寸/锚矩形/界/模式/偏移)→Point，系统不钳制；轻触关闭单开关 IsLightDismissEnabled 统一管外点与 Escape（三处同读，Escape 补门控回归）；显示前同步量测内容根（删编造估算）；跟随三路：内容根 Invalidated 合并投递重同步、锚节点宿主重排趟同步、宿主窗口 PositionChanged/SizeChanged 与屏幕 Changed 订阅重同步；呈现器键改 modifier 节点、PlacementRect 直用内容矩形。测试全量迁移 + 新增：轻触关 Escape 门控、自定义策略不钳制、糖形态父级锚、内容根按内容装饰量测；全量 789 通过（Core 556 + Declarative 77 + Rendering 128 + Pixel 28），Demo 目视 ComboBox 居中/阴影首帧完整/右键菜单贴合。 |
| 2026-12-11 | M68 收尾：关窗卡顿 + 翻面钳制按屏幕界修复 | ①关窗卡顿：退出摘除与内容结构同步只脏弹窗树，宿主树同步整树剪枝跳过占位节点，SyncPopup/Hide 拖到下一次无关布局（实测约 0.9s，隐形弹窗窗滞留吞输入）；ComponentEngine 退出完成与协调器内容同步时同步标脏配对宿主占位链，关窗同趟完成（回归：Exit_Completion_Dirties_Host_Placeholder）。②翻面空隙：含阴影边距的窗口框翻面时面板距点击点空出两倍边距——ComputePlacement 上方/左方分支补双边距、EdgeAlignedRight 横向同补，末尾钳位与翻面条件改按窗口实际边缘（面板原点-边距）判定（近底锚点回归断言）。③钳制界分形态：独立弹窗窗按屏幕工作区（TopLevel.Screens 换算到宿主逻辑坐标，可溢出宿主窗底）、叠层回退与 Center 按宿主窗口界，并置 Popup PlacementConstraintAdjustment=None 禁 Avalonia 二次翻转/滑动/缩放（其 ResizeY 会截短窗高裁阴影、SlideY 拉离锚点）；阴影最外层下沉量改在层内消化（层底贴预留边距，不再越窗裁切 4.5px）。全量 787 通过（Core 555 + Declarative 76 + Rendering 128 + Pixel 28）。 |
| 2026-12-11 | Popup 阴影改真 BoxShadow + WinUI Medium 配方、装饰边距定位排除、SplitOpen 外层裁剪 | 用户定版后实施：①真阴影：删五层假投影矩形，Core 新增 BoxShadowSpec/ShadowRoundedRectOp，DropShadow modifier 直接发盒阴影操作（多规格叠加），DrawReplay 翻译为 Avalonia.Media.BoxShadows（Skia 高斯模糊真模糊；12.2.1 公开面经反射探针核实、记录/回放路径 RenderDataStream 支持 BoxShadows）；配方对齐 WinUI ThemeShadow Medium 档（elevation 16 单层 directional）：Blur 17、OffsetY 8、纯黑 Light alpha36/Dark alpha66，预留边距 (10,2,10,18)（GetInsetsForWindowedPopup Medium 紧包值）；②装饰边距定位排除：PopupAnchorElement/PopupElement 加 DecorationInsets，定位与自定义策略只按排除装饰的尺寸（策略 DesiredSize 与返回坐标均为排除口径），MaxPopupHeight 口径同步为面板高（量测再加回边距），呈现器最后一步把窗口原点回退左上边距；③SplitOpen 裁剪窗移到最外装饰层（背景/边框/阴影/内容一起揭示，对齐 perf2026 模板 PopupBorder 整层），内层只留静态圆角裁剪，装饰层 Exit(Fade) 承担离场保留，枢轴按外层高度口径计算；④阴影延迟淡入先行移除（用户确认先验证真阴影绘制，当前随裁剪揭示、目视正常优美，延迟时序后续再议）。全量 790 通过；Demo 目视 ComboBox 展开/阴影正常。 |
| 2026-12-11 | 阴影淡入独立状态 + 右键菜单入场滑动改声明式 VisualProperties | ①ShadowFadeState 从 SplitClipState 拆出独立成 Core 状态（延迟 250ms + 200ms 按 BaseShadows 缩放 alpha），挂在面板本体 DropShadow 链首（不用节点不透明度级联、不用 FillMax 叶子）；②右键菜单入场滑动最终走声明式：装饰层挂 VisualProperties 平移通道 + 逐轴过渡（250ms CubicBezier(0,0,0,1)，新增 WinUiFastOutSlowIn 单例及映射登记），方向只能在摆放后知道，故呈现器在开窗前写入挂载偏移、视觉就位后归零触发插值（字段直写后须 InvalidateDraw 才同步）；删除 EnterOverride 与手工组合关键帧两版尝试；关闭无离场动画直接消失。 |
| 2026-12-11 | M70 Popup 关闭两阶段重构：所有权收回 Core + 退场感知 + 展开沿居中武装 + 退场中重开复活 | 诊断结论：外点经 Avalonia 轻Dismiss 先关窗、Core 退场保留无舞台（淡出不见）；居中武装挂关闭空量测、平台关窗时永不发生（重开不回中，选中未变时暴露）。改：①Avalonia IsLightDismissEnabled 恒 false，外点由宿主根按下转发（Source==self 判别防吞叠层面板内点击）/宿主窗与弹窗窗失活公共事件发 RequestDismiss，只翻声明状态；②PopupNode 子树任意深度 Exiting 感知（HasExitingDescendant），呈现器在无内容且无退场时才真正 Hide 并恰一次触发 OnClosed（PopupState/PopupAnchorElement/PopupElement/下拉族元素透传，ComboBox 经 closedTick+UseEffect 收尾）；③居中武装挪至 PopupState.SnapArmed，PopupAnchorModifierNode.IsOpen setter 假→真边统一武装（描述符与糖汇聚点），删除关闭量测武装，(居中项,项数) 对子守卫保留作同次打开防重；④内容根子改字符串段 "$content"，退场中重开命中复活分支（同实例取消退场、入场裁剪状态按打开沿新建、焦点/滚动载体保留），修复此前新旧并存双子节点撞量测上限的潜伏 bug。新增回归：去关闭量测的重开居中、退场中重开复活居中、通用退场复活不双子；全量 793 通过（Core 557 + Declarative 79 + Rendering 129 + Pixel 28）。 |
| 2026-12-11 | 级联子菜单（嵌套 Popup 验证）：DropdownMenuItem 子菜单接线 | DropdownMenuItemProps 加 SubmenuItems：项上挂 PopupAnchorElement 向右展开（FlyoutPlacementMode.Left、统一翻面钳制、真阴影装饰边距、入场滑动复用呈现器机制、通道只声明过渡不声明值免双写覆盖）；交互：悬停 200ms 延时展开（UseAnimatable+代次防抖）、离开 300ms 宽限收起（进子菜单面板取消待关）、点击切换（Activate 对子菜单项不触发 OnClick）；ContextMenu 的 Final 释放关闭观察者对子菜单父项条件跳过（直接 ComponentElement 形态检测，外包容器回落旧语义）；叶子在子菜单内激活后收起本级（整菜单级联关闭留待后续统一收尾）。嵌套深度不限（锚同步递归、每层独立呈现器/窗口）。Demo 右键菜单加三级级联项（级联菜单→更多→叶子）供手测；新增 Declarative 回归：悬停展开/叶子激活收起。全量 794 通过。样式对齐（2026 perf XAML + CascadingMenuHelper）：子菜单宽跟随父项锚宽（PopupState.MatchAnchorWidth，PopupNode 量测端按锚已量测宽+装饰边距设 MinWidth，覆盖 WinUI 子 Presenter 随父属性转发口径）；父项 SubMenuOpened 高亮（背景 Secondary、字形转主色，状态优先级高于 Pressed/PointerOver，对齐 MenuFlyoutSubItem_Partial）；入场滑动与一级 MenuFlyout 同逻辑且方向始终纵向（WinUI 浮层入场全是上下滑入，无左右动画——用户实测纠正此前横向/即显两版结论；呈现器 VerticalSlideDeltaFor 按面板与锚中心纵向关系定上下，发射标志改开窗沿复位防父级关闭时粘住）；位置与父项重叠 4px（m_subMenuOverlapPixels）。行顶满链路修复（根因在量测传播）：ColumnLayout/RowLayout Stretch 无条件二趟拉伸（原目标宽等于最宽子项时跳过、窄行不拉齐）；ContainerElement 加 PropagateMinConstraints 并在右键菜单包装层启用（原断链使行只到内容宽、锚宽取不到面板内宽，子菜单因此窄于父面板——宽度断言以真实组装链复测：子装饰层 = 父面板内宽+边距、叶子行顶满）。 |
| 2026-12-11 | M71 量测/排列分离（WinUI 模式）迁移计划（待批准实施） | 决策与评估见 §3 M71：融合量测是菜单宽度补丁链的总根源（定宽必须在量测前发生）；Scroll 家族评估无阻碍（ScrollNode 即 ScrollViewer 形状、Lazy 窗口同步留量测期、仅需 Arrange 不一致重测守卫）；五阶段：契约拆分 DesiredSize+Arrange(finalSize) → 容器策略分配推迟到排列 → 文本叶子按槽重排 → Scroll 家族适配 → 菜单链路收尾删除补丁。 |
| 2026-12-11 | M71 阶段 0-1+3 已实施（量测/排列分离契约 + 容器策略迁移 + Grid/Canvas/Flex 基础组件） | Placeable 增加 ArrangeAt 与最终尺寸、Node 记录 ArrangedSize（Size 排列后取最终尺寸、失效不清空保留至下次排列）；Column/Row/Box 删除二趟重测改排列分配（Row 弹性间隔按最终宽分剩余）、Padding/FixedSize/FillMax/Offset 策略与六个布局修饰器改排列转发、组件包装 Box 双轴 Stretch 透传槽尺寸；新增 GridLayout（Auto/Pixel/Star、跨越、单元格对齐）/CanvasLayout（四边定位）/FlexLayout（方向/换行/Grow/Shrink/Justify/AlignSelf）与声明式入口 LayoutKind.Grid/Canvas/FlexBox + GridCell/CanvasPlacement/FlexItem 修饰器；ScrollNode 视口量排列推导、LazyList 排列视口不一致触发重测；命中/绘制空间按排列尺寸逐层扣减（修复行拉伸后点击命中区仍按期望尺寸的回归）。阶段 2（文本按槽重排）与阶段 4 收尾待续。全量 800 通过（含新增 Grid/Canvas/Flex/排列拉伸回归）。 |
| 2026-12-11 | M71 阶段 2+4 收尾（文本排列重排 + 菜单链路确认） | TextNode.ArrangeAt 按槽宽重排版（槽宽变化时触发、Measurer 缓存兜底，期望尺寸不变、溢出语义同 WinUI）；Image 本按排列 bounds 计算绘制矩形无碍；TextField 量测多紧约束未做重排（已知限制）。阶段 4 确认：二趟重测已删（阶段 1）、MatchAnchorWidth 保留为父宽前传等价实现、固有尺寸 API 保留为期望查询面。全量 801 通过（含 TextNode 排列重排回归）。M71 五阶段完成，待用户验收后提交。 |
| 2026-12-11 | M71 后续修复：排列前绘制门控 + 菜单打开时宿主滚轮关闭 | 根因：树创建/失效刷新可在排列前按期望尺寸绘好并缓存（融合模型无此问题、分离后成陈旧快照），首次打开的下项底色按期望宽绘制。修：CompositionNodeTree 未排列节点直接返回（脏标记保留，排列后一趟批次绘制；双轴 FixedSize 叶子例外视为已排列）；排列尺寸变化使自绘制失效（Node.ArrangeAt）。另：菜单打开时宿主滚轮改走 RequestDismissFromOutside 关闭并吞掉（与外点按下同路）。全量通过，待用户验收。 |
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
| 2026-12-12 | 声明层重构选型定案：函数组件 + 运行时帧（待实施，附未决项） | 废弃公开 Component/ComponentElement 层与 ControlRegistry 换肤槽（换肤改为直接换函数/元素，第一方与第三方同级）；作者面只写 [Composable] 函数（状态只进 hooks 槽），生成器由签名生成元素类型（参数变属性、ctx 除外），其 Render(ctx) 转发调函数体，引擎按注册/类型在展开时加帧屏障。帧身份走运行时（父身份路径 + Key/下标段 + 元素类型判据，懒创建于首次 hook），不要求用户持有实例；脏帧浅先深后渲染、清理双路径（身份代际清扫 + 包装脱离清扫，离场保留豁免、弹窗硬拆除同趟）。Render 三态：内部哨兵=结构同步（基类默认，含声明 Children 上移基类与 PropagateMinConstraints 落点）、null=展开为空、子树=展开。删除公开 ElementKind（期望类型按元素 CLR 类型 switch，能力元素保持封闭工厂、未知非可展开类型抛错）。hooks 纪律（无条件、仅 [Composable]/[ReactorHook]/生成 Render 内、[Composable] 函数禁直调只经生成转发）由分析器（控制流判定）+ 运行时槽标签双路把守；元素实例禁可变状态成员（分析器拦截，只读状态对象引用豁免）。迁移走双路径过渡：简单控件先行、复杂控件（ComboBox/菜单项）后行、最后删旧层与注册表，测试与 Demo 机械改写（ComponentEngine 构造点约 105 处）；TextField 样式/渲染分离推迟下一步，Core/呈现器/FakePopupPresenter 零改动。未决项：① ctx 传递明细（ThreadStatic 环境帧 vs 显式参数，可合流）② lambda 身份三选一（运行时 MethodHandle 派生[NativeAOT 每次反查+异常降级] / CallerFilePath+LineNumber 键[需显式构造] / Attach+拦截器烘焙[仅普通方法调用可拦，ctor 与隐式转换禁拦]），且相等（身份）与新鲜度（复用必 Update）必须分离。 |
