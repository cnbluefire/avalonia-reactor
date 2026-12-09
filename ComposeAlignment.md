# Reactor.Core 与 Compose 对齐审计

> **2026-12-05 更新：** 本文的 P0、P1、P3 已落地。布局改为
> `MeasurePolicy` / `Measurable` / `Placeable` / `MeasureResult`；命中改为
> `HitTestResult` 路径 + `PointerInputModifierNode` + `Initial/Main/Final` 三趟；
> `Clickable` 改为 pointer input 手势，hover 用 `Enter/Exit`。下文保留当时的审计原文，
> 用于说明为什么这样改；P2 已落地 Node 级合成、`LayoutCoordinates`、命中逆变换、
> `CompositionRoot` 的指针输入接线和内缩/圆角裁剪映射。P4 已启动：不可变 `Modifier` 描述符、
> 可变 `ModifierNode` 生命周期、分派基类和 `LayoutModifierNode` 测量分派已落地，
> `Padding` / `Size` / `FillMax` / `Offset` modifier 已迁移；`NodeCoordinator` 链同时驱动
> 命中、输入本地化和绘制/裁剪空间；clip 作用域已按 modifier 顺序拆到内容视觉/嵌套 clip
> 容器，多个 clip 求交。P5 已开始，动画底座
> `MonotonicFrameClock` / `AnimationVector` / `TweenSpec` / `Animatable` / `Transition` 已落地，
> `FocusOwner` + 键盘两趟与 Avalonia 键盘接线也已落地；语义树的 `SemanticsOwner` + 合并已完成，
> UIA bridge 的基础映射（角色/名称/状态/Invoke/SetFocus）、Toggle/Selection/Expand/Scroll provider、
> 选择容器和增量属性事件也已接上，生产帧时钟
> `AvaloniaFrameClock` 已基于 `TopLevel.RequestAnimationFrame` 实现；文本的
> `AnnotatedString` / `TextMeasurer` 子集已开始，Avalonia 后端支持逐 run 样式。

## 0. 渲染架构决策（2026-12-05 已落地）

结论：渲染对象下沉到 **Node 级 `CompositionCustomVisual`**，不做 `Control` 级 `ReactorVisual`。

- `CompositionNodeVisual`：一个 `Node` 对应一个主自定义视觉对象；它只承载该 Node 自身内容，
  子节点是它的 `CompositionVisual.Children`。如果 modifier 在内容之后继续画（例如 `Border`），
  会额外创建一个覆盖视觉，排在所有子视觉之后；没有这类内容时不创建。
  有 `Clip` 时主视觉变为纯容器：自身内容拆到独立内容视觉（位于 clip 容器之前），子节点放进
  按 modifier 顺序嵌套的 clip 容器，覆盖内容留在容器之外；没有 clip 的节点不付这些额外视觉成本。
- `Node.DrawSelf` / `DrawSelfSections`：前者只记录节点自身（Modifier 链 + `DrawCore`），
  不包含子节点；后者在自身内容结束处打一个内部边界，把它切成“子节点之下”和“子节点之上”两层。
  旧后端 `Node.Draw` 仍把子节点包在 Modifier 链里，保证 Background / Clip / Border 的原有顺序。
- `NodeContentHandler`：把 `DrawSelfSections` 的一层结果保存为不可变 `NodeDrawSnapshot`，
  在合成线程只读快照重放，不从合成线程读 `Node`。
- `CompositionNodeTree`：按 Node 身份复用视觉对象，按 `ZSortedChildren` 同步顺序，
  只重录 `IsSelfDrawValid == false` 的节点，并剪掉已删除节点。
- `CompositionRoot`：薄 `Control` 宿主，只负责 Core 测量/摆放和把根视觉挂到
  `ElementComposition`，不重写 `Render`，不再逐帧重放整棵树。
- 失效：UI 线程写快照后用 `CompositionCustomVisual.SendHandlerMessage` 请求失效，
  `NodeContentHandler.OnMessage` 在合成器锁内调用 `Invalidate`；UI 线程不直接调用受保护的
  `Invalidate`（它要求合成器锁）。

### 与 Compose 的对应关系

| Compose | 本项目 | 说明 |
|---|---|---|
| `LayoutNode` + `NodeCoordinator` 上的 `OwnedLayer` | 每个 `Node` 一个主 `CompositionCustomVisual`；有 clip 时再加内容视觉与嵌套 clip 容器，必要时加覆盖视觉 | 层粒度仍比 Compose 细；不把 clip 直接写进主视觉，而是拆成容器，避免误裁 clip 之前的绘制 |
| `OwnedLayer.drawLayer` 记录子树 | `Node.DrawSelfSections` 把自身内容切成子节点下/上两层，子节点各自记录 | 输出顺序对齐 Compose；重绘粒度更细，这是明确接受的差异 |
| `GraphicsLayer` 属性 | `CompositionVisual` 的 `Opacity` / `Offset` / `Translation` / `Scale` / `RotationAngle` | 没有公开任意仿射入口；切变矩阵明确抛 `NotSupportedException` |
| 层 clip / shape | `CompositionVisual.ClipToBounds` + `CompositionVisual.Clip`，作用在嵌套 clip 容器上 | 每个 `Clip` 一个容器并按顺序嵌套，多个 clip 求交；容器只裁子节点和之后的内容，clip 之前的自内容留在容器外。满矩形走 `ClipToBounds` 快路径；内缩/四角圆角走 `Clip`（`UnsafeAccessor` 访问 internal 属性，`StreamGeometry` 构造本地坐标圆角矩形） |
| `RenderNode` 缓存 | 暂无（阻塞） | Avalonia 12.2.1 的 `CompositionVisual.CacheMode` 与 `CompositionCacheMode` / `CompositionBitmapCache` / `ServerCompositionBitmapCache` 都是 internal，没有公开工厂；已决定不做私有 API 反射桥。`LayerCachePolicy.Bitmap` 仍只在旧 `RasterCacheBinder`（`Visual.CacheMode`）路径生效 |

### 已知边界

- Avalonia 12.2.1 的 `CompositionVisual.Clip` 和 `TransformMatrix` 是 internal。clip 已按批准方案用
  `UnsafeAccessor` 映射：`CompositionClipMapper` 把内缩/四角圆角构造成 `StreamGeometry`，再取 internal 的
  `Geometry.PlatformImpl` 写入 `CompositionVisual.Clip`。引用程序集把 `IGeometryImpl` 成员剥成 internal，
  生产代码只把它交给 `set_Clip`，测试用反射读取边界和 `FillContains`。该方案版本敏感，升级 Avalonia 时
  必须重新验证；`TransformMatrix` 仍未使用。
- `ImmediateDrawingContext` 的公开绘制原语不完整；`ImmediateDrawingContextAdapter`
  用内部的 `PlatformDrawingContext` 把它桥接回 `DrawingContext`，从而复用现有 `DrawReplay`。
  该桥是版本相关的受控依赖，缺失时明确抛异常。
- `CompositionCustomVisualHandler.OnRender` 可能不在 UI 线程执行，因此只允许读不可变快照。
- `Clip` 的内缩/圆角已经映射到渲染；命中测试仍用 `Clip.GetLocalClipRect` 的内缩矩形，
  圆角只切渲染、不切命中。圆角外、矩形内的点目前仍可能命中。
- `GraphicsLayer.TransformOrigin` 默认是节点中心 `(0.5, 0.5)`，与 Compose 的
  `GraphicsLayer.transformOrigin` 一致。枢轴在 `GetTransformMatrix` 里烘进有效矩阵：
  `T(-pivot) * Transform * T(pivot)`，平移不受影响。渲染（`CompositionNodeVisual`）和
  命中（`LayoutCoordinates`）共用同一个有效矩阵，不会出现“看到的”和“点到的”不一致。
- `LayoutCoordinates` 的根坐标系包含根节点自己的 `RelativePosition` 和变换，相当于宿主窗口坐标；
  `Node.Position` / `Node.Bounds` 仍是不含变换的布局坐标，两者不要混用。
- 无窗口测试无法把独立 `CompositionVisual` 直接渲染到 `RenderTargetBitmap`；`NodeContentHandler`
  的立即重放由离屏测试覆盖，整条 `Node → CompositionVisual → 屏幕` 链路由独立进程的
  `Reactor.Rendering.Avalonia.PixelTests` 覆盖：启动 Avalonia headless 平台 + Skia，
  把 `CompositionRoot` 放进真实窗口，再从窗口帧缓冲读像素。

> 范围：协调器以下、光栅化器以上。也就是 `Reactor.Core` 里的
> Node、布局、绘制、命中测试、指针输入、分层/合成、语义、焦点、动画、文本。
>
> 结论先行：
>
> 1. 当前 Core 的“形状”更接近 WPF/Avalonia：父节点直接 measure/arrange 子节点，
>    命中返回单个 `Node`，输入由一个全局 `PointerRouter` 管 capture。它还不是 Compose 的形状。
> 2. **点击测试偏差最大。** Compose 返回的是“命中路径”（多个 `PointerInputModifierNode`），
>    按 `Initial / Main / Final` 三趟派发，支持消费、兄弟共享、越界拦截、最小触摸目标。
>    我们现在返回单个 `Node`，再向上找一个 `IClickable`。
> 3. **合成模型也没有对齐。** Compose 的层是 `NodeCoordinator` 上的 `OwnedLayer`，
>    由 clip、alpha、`graphicsLayer`、阴影、缓存边界按需创建；我们的 `GraphicsLayer`
>    只是一个标记，Core 里没有 `LayerPlanner`/`LayerPlan`，`LayerHost` 还没有被驱动。
> 4. 有三类东西在“复用 Avalonia + C#”的约束下只能**行为对齐、实现无法对齐**：
>    Avalonia 的 `Visual`/`CompositionVisual` 不是 Android 的 `RenderNode`/`GraphicsLayer`；
>    Avalonia 的文本栈不是 Android 的 Skia 文本栈；UIA/IME/剪贴板/窗口是平台桥。
>    另外有一处**架构冲突需要你拍板**：保留式 `DrawList` 与 Compose 的即时 `DrawScope`。
> 5. 建议顺序：P0 基线语义 → P1 命中/输入 → P2 层/合成 → P3 布局 API →
>    P4 Modifier/Coordinator → P5 语义/焦点/动画/文本。P1 是最值得先做的，
>    因为它自包含，而且直接回答你说的“点击测试”。

---

## 1. 判定口径

本文把每一行分成四种判定：

| 判定 | 含义 |
|---|---|
| **一致** | 行为已经和 Compose 对上，或者只差命名。 |
| **部分** | 大方向对，但缺关键语义，严格对齐要补。 |
| **不一致** | 当前行为会直接产生和 Compose 不同的结果。 |
| **缺失** | Compose 有、我们还没有的概念。 |

> 注意：这里只比较“协调器以下”的运行时行为。`Composition`/slot table、
> `Recomposer`、`remember` 等属于协调器及以上，不在本文范围。

---

## 2. 命中测试

| 概念 | Compose 行为 | 当前实现 | 判定 | 需要做什么 |
|---|---|---|---|---|
| 命中结果 | `HitTestResult` 是一条**命中路径**，元素是 `PointerInputModifierNode` + distance + isInLayer | `IHitTester.HitTest` 返回 `Node?`（`HitTest.cs:8,21`） | 不一致 | 引入 `HitTestResult` / `HitTestEntry`，路径而不是单节点 |
| 谁算命中 | 只有带 `PointerInputModifierNode` 的节点进入结果；普通 `LayoutNode` 不是命中目标 | `Node.HitTestCore` 返回 `this`（`Node.cs:168`），`IsHitTestVisible` 控制 | 不一致 | 删除“节点自身可命中”；命中目标由 pointer input modifier 决定 |
| 遍历顺序 | `zSortedChildren` 逆序，同 z 稳定 | `PaintOrder().Reverse()`，每次 LINQ 排序（`Node.cs:161`） | 部分 | 缓存 z 序，只有 zIndex 变脏才重排 |
| 坐标变换 | 逐 coordinator 做逆变换，支持旋转/缩放/层变换 | `LayoutCoordinates` 逐层先应用 `GraphicsLayer` 有效矩阵（含 `TransformOrigin` 枢轴）的逆矩阵，再减 `RelativePosition`；不可逆变换视为无命中 | 一致（简化） | 已引入 `LayoutCoordinates`/相对坐标和默认中心枢轴 |
| 裁剪 | 层的 `clipBounds` 矩形参与命中；圆角通常不参与矩形命中（需按版本核对） | `Clip` 用矩形 `GetClipRect` 参与命中（`Modifiers.cs:273`），圆角不参与 | 部分 | 统一到 layer `clipBounds`，不要每个 modifier 各算一套 |
| 边界 | 半开区间：`x >= 0 && y >= 0 && x < width && y < height` | 闭区间：`p.X <= X + Width`（`Geometry.cs:42`） | 不一致 | 改半开；相邻兄弟边缘不再重复命中 |
| 透明度/可见性 | `alpha = 0` 不影响命中；未 placed 才不参与 | `Opacity <= 0` 直接返回 null（`Node.cs:149`） | 不一致 | 命中看 `isPlaced`/clip，不看 alpha |
| 最小触摸目标 | 触摸事件按 `minimumTouchTargetSize` 扩大命中区 | 无 | 缺失 | `isTouchEvent` + 扩展命中区 |
| 兄弟共享 | `sharePointerInputWithSiblings` 命中后继续扫兄弟 | 第一个命中即返回 | 缺失 | 加开关，沿路径继续收集 |
| 越界子节点 | 由 `interceptOutOfBoundsChildEvents` / `clipToBounds` 决定 | 父 `Bounds` 不包含就直接 null（`Node.cs:158`） | 不一致 | 父只做 clip 检查，是否拦子节点由层/开关决定 |
| 命中容差 | 触摸用最小目标，鼠标为 0；没有“点击 slop”这种命中概念 | 无 | 部分 | 不要用 touch slop 做命中；slop 属于手势识别 |
| 圆角裁剪 | 命中按矩形层边界；圆角路径不参与（需按版本核对） | 同 | 基本一致 | 文档注明，不要误加圆角命中 |

**一句话：** 现在的 `HitTester` 是“找最深的 Node”，Compose 是“收集一条 pointer input 路径”。
这是 P1 要改的核心。

---

## 3. 指针输入与手势

| 概念 | Compose 行为 | 当前实现 | 判定 |
|---|---|---|---|
| 事件模型 | `PointerEvent { changes: List<PointerInputChange>, type, buttons, keyboardModifiers }` | 单个 `Position`/`Button`/`WheelDelta`（`Input.cs:22`） | 不一致 |
| 指针 id / 多点 | `PointerInputChange.id`，支持多点 | 无 id、无多点 | 缺失 |
| 事件类型 | `Press / Release / Move / Scroll / Enter / Exit` | `Move / Down / Up / Cancel / Wheel` | 部分 |
| 三趟派发 | `PointerEventPass.Initial / Main / Final` | 单趟（`Input.cs:75-103`） | 不一致 |
| 消费 | `PointerInputChange.consume()`，后续节点能读到 consumed | 无消费模型 | 缺失 |
| 命中路径捕获 | Down 时记录 path，Move/Up 沿 path 派发 | Up 时重新 hit test；只有一个全局 `Captured`（`Input.cs:132`） | 不一致 |
| hover | `Enter/Exit` 事件 + `hoverable`，任何 pointer input 都能收 | Move 时只比较 `IClickable`（`Input.cs:113`） | 不一致 |
| click | `clickable` = pointer input + `detectTapGestures` + `InteractionSource` + semantics + focusable | `IClickable` + 全局 Pressed/Captured（`Modifiers.cs:283`） | 不一致 |
| 手势组合 | `detectTapGestures` / `detectDragGestures` / `scrollable` 可叠加 | 只有 click | 缺失 |
| 滚轮 | `PointerEventType.Scroll` + `scrollDelta` | `Wheel` 被忽略（`Input.cs:100`） | 缺失 |
| 取消 | `onCancelPointerInput()` | `Cancel` 清状态 | 部分 |
| 键盘修饰键 | `keyboardModifiers` | 无 | 缺失 |

**一句话：** 现在把“点击”当成路由器的职责；Compose 把点击当成 pointer input 上的手势，
路由器只负责路径和三趟派发。P1 要把这个职责搬过去。

---

## 4. 合成 / 层模型

> 2026-12-06 注：上表记录审计时的状态。Node → CompositionVisual 路径已经落地（见第 0 节）。
> 层模型的最终判定：
>
> - **不引入** `LayerNode` / `OwnedLayer` / `LayerPlanner` / `LayerPlan`。每个 `Node` 的主
>   `CompositionNodeVisual` 就是 Compose 意义上的层：它有自己的 `CompositionVisual`
>   （alpha/transform/clip）、自己的内容快照（失效粒度）和子视觉顺序（z 序）。
> - `CompositionNodeTree` 承担原计划里 `LayerPlanner` 的职责：按 Node 身份复用视觉、
>   同步 `ZSortedChildren`、只重录失效的自内容、剪掉已删除节点。
> - `ReactorRoot` / `LayerHost` 保留为旧的 `Control.Render` 全量重放路径，不再迁移到
>   `LayerPlan`；新路径是 `CompositionRoot` + `CompositionNodeTree`。
> - 位图缓存明确阻塞：`CompositionVisual.CacheMode` 及其类型链在 Avalonia 12.2.1 里全为
>   internal，没有公开工厂；已决定不为此新增私有 API 反射桥，`LayerCachePolicy.Bitmap`
>   只在旧 `RasterCacheBinder`（`Visual.CacheMode`）路径生效。

| 概念 | Compose 行为 | 当前实现 | 判定 |
|---|---|---|---|
| 节点/层关系 | `LayoutNode` + `NodeCoordinator` 链；层挂在 coordinator 上 | `Node` 单对象；`GraphicsLayer` 只是标记（`Modifiers.cs:331`） | 不一致 |
| 何时建层 | `clip`、`alpha < 1`、`graphicsLayer`、阴影、需要独立缓存时按需建 `OwnedLayer` | 只有标记，不建层 | 不一致 |
| 层属性 | `GraphicsLayer`：alpha、translate、scale、rotate、pivot、clip、shape、shadow、`compositingStrategy`、`blendMode`、`colorFilter` 等 | `GraphicsLayer`：`Opacity`、`Transform`、`TransformOrigin`、`CachePolicy`（`Modifiers.cs`） | 部分 |
| 层内容 | `OwnedLayer` 记录该子树的 draw | 全树一个 `DrawList`，`Node.Draw` 直接追加（`Node.cs:114`） | 不一致 |
| 层顺序 | 父层按 `zIndex` 排子层 | 单 `DrawList` 内按节点 z 排 | 不一致（没有层树） |
| 失效粒度 | 内容变只重录该层；变换只改层属性 | 每次 `Render` 全量重走 `Node.Draw`（`ReactorRoot.cs:67`） | 不一致 |
| 缓存策略 | `RenderNode`/`GraphicsLayer` 缓存；`CompositingStrategy` | 旧 Control 路径 `LayerCachePolicy.Bitmap` → Avalonia `BitmapCache`；Composition 路径不缓存 | 阻塞（Composition 缓存 API 非公开） |
| 平移/缩放 | 层属性在合成期应用 | `CompositionTransformMapper` 写到 `CompositionVisual`；枢轴烘进矩阵；命中用同一矩阵的逆 | 部分（切变未覆盖） |
| z 序 | `zSortedChildren` | `PaintOrder`（`Node.cs:135`） | 基本一致 |
| 坐标 | 子相对父；`LayoutCoordinates` 做转换 | `RelativePosition` + `LayoutCoordinates`；`Position`/`Bounds` 仍是布局坐标 | 基本一致 |
| 层的记录 | `drawLayer(canvas)` / `RenderNode` | `LayerHost.Render` 重放 `DrawList`（`LayerHost.cs:49`） | 部分（后端形态不同） |

**一句话：** 层不再是一个独立的 Core 对象；`Node` 的主 `CompositionNodeVisual` 就是层，
`CompositionNodeTree` 就是层的规划与复用器。剩余差异主要是位图缓存策略；变换原点已按 Compose 默认中心补齐。

---

## 5. 布局

| 概念 | Compose 行为 | 当前实现 | 判定 |
|---|---|---|---|
| 测量入口 | `MeasurePolicy.measure(measurables, constraints): MeasureResult` | `LayoutBehavior.Measure(node, constraints, scope)` 直接写 `Node.Size`（`Layout.cs:26`） | 不一致 |
| 测量结果 | `MeasureResult`：width/height/alignmentLines/placeChildren | 直接写 `Size`；`Place` 再走一遍 | 不一致 |
| 放置 | `Placeable.placeAt` / `placeRelative`；placement block | `Place` 直接写 `child.Position`（`Node.cs:99`） | 不一致 |
| 相对坐标 | 子相对父 | 绝对坐标 | 不一致 |
| Intrinsics | `min/maxIntrinsicWidth/Height` | 无 | 缺失 |
| 基线 | `AlignmentLine` / `Placeable[line]` | 无 | 缺失 |
| 父数据 | `ParentDataModifierNode`（weight、alignment 等） | 对齐写在 `LayoutBehavior` 里 | 不一致 |
| RTL | `LayoutDirection` + `placeRelative` | 无 | 缺失 |
| 密度/单位 | `Density` / `Dp` / `TextUnit` | `double` + 未使用的 `Density` 字段 | 部分 |
| 测量策略组合 | `Layout` / `MeasurePolicy` 可组合 | `LayoutBehavior` 继承 | 不一致 |
| 两阶段 | measure → placement block → 统一 place | measure → 立刻 place（`ReactorRoot.cs:47,56`） | 不一致 |

**一句话：** 我们的 `LayoutBehavior` 是 WPF 风格的“父节点直接摆放子节点”；
Compose 是“测量返回一个 placement 闭包，父节点不直接改子节点坐标”。P3 要改。

---

## 6. Modifier

| 概念 | Compose 行为 | 当前实现 | 判定 |
|---|---|---|---|
| 链 | 不可变 `Modifier`，`then`/`foldIn`/`foldOut` | 不可变 `Modifier.Then` + 可变 `ModifierChain.Set`；声明层把 `Element.Modifier` 交给它 | 基本一致（无 foldIn/foldOut 的布局折叠） |
| 节点 | `Modifier.Node` 有 attach/detach/reset 生命周期 | `ModifierNode.Host` + `OnAttach`/`OnDetach`/`Reset`；描述符相等时不重置 | 一致（生命周期已补） |
| 种类 | Layout / Draw / PointerInput / Semantics / ParentData / Focus / KeyInput / ... | `DrawModifierNode` / `LayoutModifierNode`（已接测量）/ `PointerInputModifierNode` / `SemanticsModifierNode` / `FocusModifierNode` | 部分（ParentData / KeyInput 等未做） |
| 顺序 | 第一个最外层；layout modifier 包裹内容 | 第一个最外层（`MeasureWithLayoutModifiers` 从尾到头包裹） | 一致 |
| 坐标空间 | 每个 layout modifier 一个 `NodeCoordinator`，命中/输入按链转换 | `NodeCoordinator` 链记录 `Size` / `ContentSize` / `ContentOffset`；命中区和输入本地化沿链累计 | 基本一致（仅命中/输入；渲染未走链） |
| 复用 | 描述符更新时复用同一个 `Modifier.Node` | `Set` 同位置同类型保留节点；描述符相等则完全不动，变化时先 `Reset` 再 `Update` | 基本一致 |
| Padding | `LayoutModifierNode` | `PaddingModifierNode` + `PaddingElement` | 基本一致（旧 `Padding` MeasurePolicy 仍保留） |
| Size / FillMax / Offset | `LayoutModifierNode` | `SizeModifierNode` / `FillMaxModifierNode` / `OffsetModifierNode` + 描述符 | 基本一致（旧 MeasurePolicy 包装器仍保留） |
| Clip | `graphicsLayer`/clip → 层 | Draw modifier + 命中/绘制按 coordinator 空间；有 clip 的 `Node` 拆出内容视觉与嵌套 clip 容器，`CompositionVisual.Clip` 按 clip 空间矩形映射，多个 clip 求交 | 基本一致（每个 `Clip` 多一层容器，仍复用同一 `Node` 视觉） |
| Background / Border | `DrawModifierNode` | `DrawModifierNode`，按当前 layout 空间绘制；clip 之前的 draw 留在容器外，之后的内容进入 clip 容器 | 一致 |
| graphicsLayer | Layout+Draw，创建层 | 标记 | 部分（已映射到 CompositionVisual） |
| zIndex | `Modifier.zIndex` | `Node.ZIndex` | 部分 |
| pointerInput | `PointerInputModifierNode` | `PointerInputModifierNode` 直接参与命中路径 | 基本一致 |

**一句话：** modifier 已经分成“不可变 `Modifier` 描述 + 可变 `ModifierNode` 运行时”两层，
生命周期和描述符复用都补上了；Layout modifier 已能包裹内容参与测量（Padding/Size/FillMax/
Offset 已迁移），`NodeCoordinator` 链同时驱动命中和绘制空间；clip 已按 modifier 顺序拆成
内容视觉/嵌套容器，剩余差异是 ParentData / KeyInput 等 modifier 种类未做。

---

## 7. 绘制

| 概念 | Compose 行为 | 当前实现 | 判定 |
|---|---|---|---|
| 模式 | 即时 `DrawScope` + `drawContent()` 递归 | 保留式 `DrawList` + 7 原语（`Drawing.cs:55,71`） | **架构冲突，需决策** |
| drawBehind | `DrawModifierNode` | `Background`/`Border` 近似 | 部分 |
| 绘制空间 | 每条 draw modifier 在它所在 coordinator 的本地空间里画 | `DrawScope.SpaceBounds` 随 modifier 链切换；`DrawCore` 在内容空间 | 基本一致 |
| drawWithContent | `ContentDrawScope`，决定内容画在哪 | 无 | 缺失 |
| drawWithCache | 缓存 draw lambda | `DrawList` 重放近似 | 部分 |
| 原语 | line/rect/roundRect/circle/oval/arc/path/image/text/points + transform/clip/layer | 7 原语 + push/pop | 子集 |
| saveLayer | `DrawScope.saveLayer` | 无 | 缺失 |
| 文本 | `TextMeasurer` / `MultiParagraph` | `ITextLayout`（`Text.cs`） | 部分 |
| 路径 | `Path` / `PathEffect` / stroke cap/join | `IPath` 只有 `Bounds`（`Drawing.cs:14`） | 不一致 |
| 图像 | `ImageBitmap` / `ImageShader` / filter | `IImage` 只有 `Size`（`Drawing.cs:8`） | 部分 |

**一句话：** 7 原语是“细腰”的刻意设计，但它和 Compose 的 `DrawScope` 不是同一层 API。
要么把 `DrawList` 降级成 `DrawScope` 的内部记录器（行为对齐），要么接受 DrawScope 只做子集。

---

## 8. 状态、语义、焦点、动画、文本

| 概念 | Compose 行为 | 当前实现 | 判定 |
|---|---|---|---|
| Snapshot 状态 | `Snapshot`/`mutableStateOf`；measure/draw 读取时观察失效 | 无；`UseState` 只在声明层 | 缺失 |
| 语义树 | `SemanticsNode` + `SemanticsConfiguration` + merging + `SemanticsOwner` | `SemanticsOwner` + 未合并/合并两棵树；属性键、每键合并策略、稳定 ID；`Focusable`/`Clickable`/`TextNode` 自动贡献语义；`ISemanticsBridge` 把合并树推给平台；Avalonia 侧按稳定 ID 缓存 peer，删除时回收，暴露 Invoke/Toggle/SelectionItem/ExpandCollapse/Scroll/Selection provider 与增量属性事件 | 基本对齐（UIA 的 Scroll/选择容器已补；`CollectionInfo` 在 UIA 没有 grid provider，只能映射控件类型；`SelectionMode` 与多选动作是扩展） |
| 语义合并 | `mergeDescendants` / `clearAndSetSemantics` | 同语义；合并节点在合并树里成为叶子，重复且无策略的属性报错 | 基本对齐 |
| 焦点 | `FocusOwner` / `FocusTargetNode` / `FocusRequester` / `focusGroup` / `focusProperties` / `FocusEventModifierNode` | `FocusOwner` + `Focusable` + `FocusProperties`（`CanFocus`/方向覆盖/`Enter`/`Exit`）+ `FocusGroupNode` 组优先搜索 + `FocusRequesterModifierNode` 子树绑定 + `FocusTransaction` 提交时派发聚合焦点事件；声明层提供 `FocusModifiers` 链式入口 | 基本对齐（`Start`/`End` 方向、焦点恢复、`captureFocus`/`freeFocus`、`Focusability.SystemDefined` 未做） |
| 键盘 | `KeyInputModifierNode`，pre/post 两趟 | `KeyInputModifierNode` + `FocusOwner.DispatchKeyEvent` 的 Initial/Main 两趟 + Tab 默认遍历 | 基本对齐 |
| 动画 | `MonotonicFrameClock` / `withFrameNanos` / `Animatable` / `Transition` | `MonotonicFrameClock`、`AnimationVector`、`TwoWayConverter`、`Easing`、`TweenSpec`、`Animatable`、`Transition<S>`；生产时钟 `AvaloniaFrameClock` 基于 `TopLevel.RequestAnimationFrame` | 基本对齐（`Transition` 用显式 `SetTargetState` 代替 snapshot 观察） |
| 文本 | `AnnotatedString` / `SpanStyle` / `ParagraphStyle` / `TextLayoutResult` / placeholders | `AnnotatedString` + `SpanStyle`（颜色/字体/字号/字重/字形/背景/装饰/`letterSpacing`/`baselineShift`）+ 逐段 `ParagraphStyle`（部分重叠校验、归一化、逐段整形、`MultiParagraphLayout` 纵向堆叠）+ `InlineTextContent`/`Placeholder` + `TextMeasurer` 缓存；`TextNode.AnnotatedText`；Avalonia 后端按 run 映射，逐 run 字距/基线走自定义 `ITextSource`；`ITextLayoutQuery`/`ITextLayoutRangeQuery` 提供 offset ↔ 坐标、行度量、word boundary、范围包围盒/路径/矩形覆盖；`LayoutDirection` 贯通到后端 | 基本对齐（预整形 run 的混合方向 BiDi 级别、占位符 `TextCenter`、选择框逐字形轮廓仍有近似） |
| 手势 | tap/doubleTap/longPress/drag/transform/scroll | 只有 click | 缺失 |
| 嵌套滚动 | `NestedScrollConnection` | 无 | 缺失 |

---

## 9. 无法对齐 / 不应强行对齐的概念

这一节是你要的“如果无法对齐要告诉我”。结论分三类。

### 9.1 只能行为对齐，实现必然不同

这些不是设计错误，是平台差异。我们接受“行为契约对齐”，不承诺“实现和 Android 一样”。

| 概念 | 为什么不能实现对齐 | 我们能对齐到什么程度 |
|---|---|---|
| 层/合成 | Android 的 `RenderNode` / `GraphicsLayer` 是平台对象；我们用 Avalonia `Visual` / `CompositionVisual` | 层树、层属性、clip/alpha/transform、缓存/失效粒度可以对齐；离屏缓冲、混合模式、色彩空间等只能近似 |
| 文本 | Android 用 Skia `MultiParagraph`；Avalonia 用 HarfBuzz + `TextLayout` | API 形状、断行/基线/对齐/省略号可以对齐；像素级结果不会完全一致 |
| 无障碍 | Android 用 `AccessibilityNodeInfo`；Avalonia 用 `AutomationPeer` | 语义树、合并、动作可以对齐；UIA 映射和平台行为只能近似 |
| IME / 剪贴板 / 窗口 | 平台桥 | 接口可以对齐；具体实现由 Avalonia/Windows 决定 |
| `pointerInput` 协程 | Compose 用 Kotlin 协程 `awaitPointerEventScope`；C# 只能用 async/迭代器近似 | 事件顺序、取消、帧时钟绑定可以尽量对齐；精确的挂起/恢复语义不同 |

### 9.2 架构冲突，需要你拍板

| 概念 | 冲突点 | 选项 |
|---|---|---|
| 保留式 `DrawList` vs 即时 `DrawScope` | Compose 的 `DrawScope` 是“立刻画到 canvas”，`drawContent()` 是递归；我们的 `DrawList` 是“先记指令，后重放”。两者可以互相模拟，但公开契约不同。 | **A（推荐）** 保留 `DrawList` 作为后端记录器，对上层暴露 Compose 形状的 `DrawScope`（`drawContent`/`drawBehind`/`drawWithCache`/`drawWithContent`），`DrawList` 变成实现细节。<br>**B** 改成即时绘制，删掉 `DrawList`，后端直接在 `DrawingContext` 上画。<br>**C** 保持现状，明确接受“DrawScope 只对齐子集”。 |
| `LayoutBehavior` vs `MeasurePolicy` | 前者父节点直接写子节点尺寸/位置；后者测量返回 placement 闭包。改后者会重写 `Layout.cs`、`Node.cs` 和所有测试。 | **A（推荐）** 改成 `MeasurePolicy`/`Measurable`/`Placeable`/`MeasureResult`，保留 `LayoutBehavior` 作为内部适配器。<br>**B** 保留 `LayoutBehavior`，只补 intrinsics/基线/父数据。<br>**C** 维持现状，明确接受“布局不是 Compose 形状”。 |
| 可变 `ModifierChain` vs `Modifier.Node` | 改后者要引入 coordinator 链、节点生命周期、种类分派，是最大的一次重写。 | **A（推荐）** 先做“不可变 `Modifier` 描述 + 可变 `ModifierNode` 运行时”的两层，再逐步引入 coordinator。<br>**B** 只把 `Padding`/`Size`/`FillMax`/`Offset` 改成 layout modifier，不引入完整 coordinator。<br>**C** 维持现状。 |

### 9.3 当前不在范围、但严格对齐必须补的

这些不是“不能对齐”，是“还没做”。如果目标是“完整 Compose 对齐”，它们迟早要进计划：

- Snapshot 状态观察（measure/draw 读取状态后自动失效）。
- `SemanticsOwner` 与语义合并。
- `FocusOwner`、键盘两趟、focus group/properties。
- `MonotonicFrameClock`、`Animatable`、`Transition`。
- `SubcomposeLayout`、`LookaheadScope`、`NestedScroll`。
- 多点触控、手势识别器族、滚动/抛掷。
- `AnnotatedString`、inline content、placeholders、文本编辑。

---

## 10. 建议的落地顺序

> 原则：先改“行为会错”的，再改“形状不对”的；每一阶段都能独立编译、独立测试、独立提交。

### P0 基线语义修正（小，低风险）

- `Rect.Contains` 改半开区间，补边缘测试。
- 命中不再看 `Opacity`，改用 `isPlaced`/`Visible`。
- `PaintOrder` 缓存 z 序，zIndex 变脏才重排。
- 文档明确“圆角不参与矩形命中”。
- 验收：边界/透明度/相邻兄弟测试。

### P1 命中测试 + 指针输入（核心，推荐先做）

- 新增 `HitTestResult` / `HitTestEntry`（node、distance、isInLayer）。
- 新增 `PointerInputModifierNode`：`OnPointerEvent(PointerEvent, PointerEventPass, IntSize)`、
  `OnCancelPointerInput`、`InterceptOutOfBoundsChildEvents`、`SharePointerInputWithSiblings`。
- 新增 `PointerEventPass`（Initial/Main/Final）。
- `PointerEvent` 改成 `changes: IReadOnlyList<PointerInputChange>` + `type` + `buttons` + `keyboardModifiers`。
- `PointerInputChange`：id、position、previousPosition、pressed、previousPressed、scrollDelta、consumed。
- 新增 `HitPathTracker` + `PointerInputEventProcessor`：Down 记录 path，Move/Up 沿 path 三趟派发。
- `Clickable` 改成指向 `detectTapGestures` 的 gesture detector；`IClickable` 退休或降级为内部状态。
- `CompositionRoot` 把 Avalonia 的 `PointerPressed/Moved/Released/Wheel/Exited/CaptureLost`
  翻译成 Core 事件，按下捕获指针，离开只清 hover，捕获意外丢失补 Cancel。
  `ReactorRoot` 仍是旧渲染路径，暂未接输入。
- hover 改成 `Enter/Exit`，不再依赖 `IClickable`。
- 验收：路径包含父子两个 pointer input、Initial/Main/Final 顺序、消费后内层不再响应、
  兄弟共享、越界拦截、hover enter/exit、down 后移出仍收 up/cancel。

### P2 层/合成

- ~~新增 `LayerNode` / `OwnedLayer` / `LayerPlanner` / `LayerPlan`。~~
  最终判定：每个 `Node` 的 `CompositionNodeVisual` 就是层，`CompositionNodeTree` 就是规划器；
  不再引入独立的层对象。
- `GraphicsLayer` 直接映射到 `CompositionVisual` 的 alpha/transform；clip 走 `ClipToBounds`
  或 internal `CompositionVisual.Clip`，每个 `Clip` 一个嵌套容器，按 modifier 顺序求交。
- `Node` 增加 `LayoutCoordinates`，坐标改相对父；命中做逆变换。（已落地：`Node.Coordinates`，
  `HitTest` 和指针事件本地化都走它。）
- `ReactorRoot` / `LayerHost` 保留旧路径，不再按 `LayerPlan` 迁移；新路径是 `CompositionRoot`。
- 验收：改层 alpha/transform 不重录内容；clip 外的点不命中；z 序跨层正确。

### P3 布局 API

- `MeasurePolicy` / `Measurable` / `Placeable` / `MeasureResult` / `PlacementScope`。
- `MeasureScope.Layout(width, height, alignmentLines, placementBlock)`。
- 相对坐标、intrinsics、基线、RTL、Density。
- 验收：Row/Column/Box 用 Compose 形状重写；intrinsics/基线/RTL 测试。

### P4 Modifier/Coordinator

- [x] 不可变 `Modifier` 描述 + 可变 `ModifierNode` 运行时（`Host`/`OnAttach`/`OnDetach`/`Reset`）。
- [x] `DrawModifierNode` / `PointerInputModifierNode` / `SemanticsModifierNode` / `FocusModifierNode` 基类。
- [x] `LayoutModifierNode` 接入测量：`ContentMeasurable` / `LayoutModifierMeasurable` 包裹内容，
  `MeasureResultPlaceable` 适配摆放，intrinsics 同步折叠；`PaddingModifierNode` / `PaddingElement` 已迁移。
- [x] Size / FillMax / Offset 迁移到 `LayoutModifierNode`（旧 `MeasurePolicy` 包装器保留兼容）。
- [x] `TextNode` intrinsic 通过 `Content*Intrinsic*` 钩子经过 modifier 折叠。
- [x] `NodeCoordinator` 链：每个 layout modifier 一层坐标空间，命中按 pointer input 所在空间取
  矩形和原点，输入派发按 `LocalOffset` / `LocalSize` 本地化。
- [x] 绘制/裁剪跟随 coordinator 空间：`DrawScope.SpaceBounds` 在穿过 layout modifier 时切换；
  `Background` / `Border` / `Clip` / `TextNode` / `ImageNode` 都用当前空间，
  `CompositionClipMapper` 按 clip 所在空间的矩形映射裁剪。
- 验收：`Padding(8).Clickable{}` 与 `Clickable{}.Padding(8)` 命中区差异已用测试验证；嵌套
  padding/offset 的坐标空间和指针本地位置也有测试；绘制测试覆盖 background/border/clip 的顺序、
  嵌套空间累计和叶子文本偏移。
- [x] clip 作用域：主视觉不直接带 `Clip`。有 clip 时自内容拆到独立内容视觉，
  子节点进入按顺序嵌套的 clip 容器，覆盖内容留在容器外；多个 clip 求交，
  `Padding(8).Clip()` 与 `Clip().Padding(8)` 的裁剪范围随 modifier 顺序变化。
  `CompositionVisual.Clip` 的单元测试改用 `ClipVisuals`，像素测试覆盖背景在 clip 前不裁、
  子视觉被裁、覆盖边框不裁和嵌套 clip 交集。

### P5 语义/焦点/动画/文本

- `SemanticsOwner` + 合并：已完成。维护未合并树和合并树；`mergeDescendants` 吸收全部
  后代，`clearAndSetSemantics` 忽略后代；每个键可以带合并策略，无策略的键重复时报错。
  `Focusable` / `Clickable` / `TextNode` 会自动补充焦点、点击动作和文本语义。
- UIA bridge：已完成基础映射与增量事件。Core 通过 `ISemanticsBridge` 推送合并树，Avalonia 侧
  `SemanticsAutomationPeer` / `SemanticsNodePeer` 按稳定语义 ID 缓存 peer，映射角色、
  名称、AutomationId（TestTag）、启用/焦点状态、边界矩形、`IInvokeProvider` 和
  `SetFocus`。子 peer 复用 `ControlAutomationPeer` 并以宿主 `CompositionRoot` 为 Owner，
  以便调用平台 `ToScreen`。节点从合并树消失时立即释放 peer 并断开父链；
  `ToggleableState` / `Selected` / `Expanded` 分别暴露 `IToggleProvider` /
  `ISelectionItemProvider` / `IExpandCollapseProvider`；`HorizontalScrollAxisRange` /
  `VerticalScrollAxisRange` 暴露 `IScrollProvider`，`SelectableGroup` 或
  `SelectionMode` 暴露 `ISelectionProvider`；名称、状态描述、标题级别、AutomationId、
  边界、开关/选中/展开、滚动百分比/视口占比、`CanSelectMultiple` 变化通过
  `RaisePropertyChangedEvent` 发增量事件。`CollectionInfo` / `CollectionItemInfo` 进入 Core，
  并映射到 List/DataGrid/ListItem 控件类型。
  尚未对齐：Avalonia/UIA 没有 grid provider，`CollectionInfo` 的行列信息不能像 Android
  的 `CollectionInfo` 那样直接暴露；Compose 的 `CollectionInfo` 也没有 `SelectionMode`
  和 Add/Remove 多选动作，因此 `SelectionMode`、`OnAddToSelection`、`OnRemoveFromSelection`
  是显式扩展，未设置多选动作时调用 `AddToSelection` / `RemoveFromSelection` 会报错；
  `IsSelectionRequired` 固定为 false（Compose 没有该信息）；`ScrollToIndex` 只保留语义键，
  UIA 没有对应 provider；启用、可聚焦、焦点、离屏在 Avalonia 12.2.1 中没有公开的
  `AutomationProperty` 标识，无法发属性事件。
  另外 `ToggleableState` / `Expanded` 和 Compose 一样没有合并策略，父子重复会报错。
- `FocusOwner` + 键盘两趟：已完成。焦点目标按父子路径收集，支持 `RequestFocus` /
  `ClearFocus` / Tab 与 Shift+Tab / 四方向几何移动 / `In`/`Out`；键盘 Initial 从根到焦点、
  Main 从焦点回根。
- 焦点补齐：已完成。新增 `FocusProperties`（`CanFocus`、`Next`/`Previous`/`Up`/`Down`/
  `Left`/`Right`、`Enter`/`Exit`）与 `FocusPropertiesModifierNode`，`FocusOwner` 沿目标向上
  读取有效属性，外层覆盖内层；和 Compose 一样只作用到“第一个焦点目标子节点”，避免同一组
  属性误作用到多个兄弟目标。`FocusRequester` 增加 `Default`/`Cancel` 占位值，
  `FocusRequesterModifierNode` 把句柄绑到子树并请求第一个可聚焦目标；`FocusGroupNode`
  让二维搜索优先留在当前组；`FocusTransaction` 把一次操作里的多次焦点变化合并到提交时，
  `FocusChanged` 与 `FocusEventModifierNode` 的子树聚合状态只在提交时派发。
  声明层通过 `Modifier.Empty.FocusRequester(...).FocusGroup().FocusProperties(...)` 使用。
  尚未对齐：Compose 的 `start`/`end`（需要 `LayoutDirection`）、`focusRect`、
  `captureFocus`/`freeFocus`、焦点保存/恢复、`Focusability.SystemDefined` 的输入模式判定；
  `FocusProperties.Enter`/`Exit` 接收的是当前 `In`/`Out` 方向，而不是触发进入/退出的原始方向；
  非焦点组容器上的 `onEnter`/`onExit` 边界拦截未做（当前从焦点目标自己的有效属性读取），
  焦点组只影响二维搜索的优先级和 `In`/`Out` 的默认子/父遍历；UIA 的
  `SemanticsProperties.Focusable` 仍按 `Focusable` modifier 是否存在上报，没有读取
  `focusProperties.canFocus`。
- `FrameClock` + `Animatable` + `Transition`：已完成；`Transition` 的状态切换用显式
  `SetTargetState`，因为 C# 侧还没有 Compose 的 snapshot 状态观察。
- 生产帧时钟：已完成。`AvaloniaFrameClock` 通过 `IFrameScheduler` 抽象“下一帧”，
  生产实现用 `TopLevel.RequestAnimationFrame`，同一帧唤醒全部等待者、时间戳单调钳制、
  支持取消与 `Dispose`；`CompositionRoot.FrameClock` 延迟创建，首次请求时要求已挂窗口。
  与 Compose 的差异：帧回调要求 Avalonia UI 线程，尚未接入 Compose 的 recomposer 式
  失效调度（语义/布局刷新仍由宿主显式触发）。
- 文本测量：已完成子集。`AnnotatedString` 是不可变值对象，`SpanStyle` 按字符层叠，
  Builder 支持嵌套 `WithStyle`，`SubSequence` 裁剪并平移 span；`TextMeasurer` 按
  (text, style, width, direction, density) 做 LRU 缓存。Avalonia 后端对带 span 的文本
  用 `TextLayout` + `GenericTextRunProperties`，纯文本仍走 `FormattedText`。
- 文本查询（补齐一）：已完成。Core 新增可选能力 `ITextLayoutQuery`，`TextLayoutResult`
  暴露 Compose `TextLayoutResult` 的查询子集：`LineCount`、`GetLineStart/End/Top/Bottom/
  Baseline/Left/Right`、`GetLineForOffset`、`GetLineForVerticalPosition`、
  `GetHorizontalPosition`、`GetOffsetForPosition`、`GetBoundingBox`、`GetCursorRect`。
  后端只实现 `ITextLayout` 时，查询抛 `NotSupportedException`，不返回假坐标。
  纯文本为了不增加每次测量的整形成本，第一次查询时才按与 `FormattedText` 相同的
  `WrapWithOverflow` 和零 `letterSpacing` 惰性构建查询用 `TextLayout`；带 span 的文本
  复用整形时的 `TextLayout`。空文本按 1 行、零高度处理（Avalonia 不产生行，Compose
  报告 1 行）。`GetLineEnd(visibleEnd: true)` 去掉换行符与尾随空白；
  `GetOffsetForPosition` 在纵向超出末行时返回文本长度，与 Compose 的 Android 实现一致。
  未对齐：`didOverflowWidth/Height`、`hasVisualOverflow`（当前没有 maxHeight 入口）、
  `isLineEllipsized`；末行尾随空白按文档契约裁剪（Android 实现会保留）。
  RTL/BiDi 已贯通：`ITextShaper` / `IAnnotatedTextShaper` 增加方向重载，
  `TextNode` 把 `MeasureScope.LayoutDirection` 传给 `TextMeasurer`，Avalonia 后端转成
  `FlowDirection`；矩阵和范围包围盒用 `TextLine.GetTextBounds` 取得 BiDi 重排后的视觉段。
  已知限制：`TextAlignment` 只有物理 `Left/Center/Right/Justify`，没有 Compose 的
  `Start/End`；默认 `Left` 在 RTL 下不会自动变成右边对齐。预整形 run 的 BiDi 级别只能
  按段落方向估计，混合方向的单个样式 run 可能得不到完整的视觉顺序。
- 文本逐段样式（补齐二）：已完成。`AnnotatedString` 构造时按 Compose 规则拒绝
  部分重叠的 `ParagraphStyle`（允许相邻、嵌套、完全重合）；`NormalizedParagraphStyles`
  把范围压成首尾相接、覆盖全文的段落，缺口填默认样式、嵌套逐字段合并、完全重合合并。
  `TextMeasurer` 对每段做 `SubSequenceWithoutParagraphStyles`（span 裁剪平移），把段落字段
  合并进 `TextStyle` 后单独整形，再用 `MultiParagraphLayout` 纵向堆叠；行号、offset、
  光标矩形和字符包围盒都通过“全局 → 段内”映射回答，绘制时按段顶边平移原点。
  与 Compose 一致：段边界本身会产生额外断行，所以把相邻段落切在 `\n` 上时会多出一条
  空行（Compose 文档也提示这一点）。差异：默认段落的 `TextAlign`/`LineHeight` 在归一化
  结果里保持“未指定”，由 `CreateParagraph` 回退到基础 `TextStyle`；这是因为我们的
  `TextStyle.Alignment` 是非空枚举，无法区分“显式 Left”和“未设置”。零长度段落会保留，
  但 Avalonia 空文本布局高度为 0，不像 Android 那样给一条行高。
- 逐 run 字距/基线位移：已完成模型和 Avalonia 兑现路径。`SpanStyle` 增加
  `LetterSpacing`/`BaselineShift`，`TextStyle` 增加 `BaselineShift`；两者都按“span 覆盖
  基础样式”合并。Avalonia 的公开 `TextRunProperties` 没有逐 run 字距/位移字段，所以
  后端在需要时改用自定义 `ITextSource`：普通 run 仍返回 `TextCharacters` 交给 Avalonia
  正常整形（保留字体回退与 BiDi），需要不同字距/基线位移的 run 用
  `TextShaperOptions.LetterSpacing` 预整形，基线位移通过包装
  `DrawableTextRun` 的 `Baseline` 实现。限制：预整形 run 不参与 Avalonia 字体回退；
  带基线位移的包装 run 不是 `ShapedTextRun`，因此不能被换行算法从中间拆开；
  Avalonia 的行高仍按默认字体度量计算，位移后的字形可能超出原行框，不会自动撑高行高。
- 行内占位符：已完成 Core 模型和布局占位。`InlineTextContent` 由替代文本 +
  `Placeholder`（宽、高、`PlaceholderVerticalAlign`）组成；`AnnotatedString` 保存
  `InlineContents`，Builder 提供 `AppendInlineContent`，`SubSequence` 会同步裁剪替代文本，
  构造时校验范围长度等于替代文本长度且范围不重叠。Avalonia 后端把占位段变成固定尺寸的
  `DrawableTextRun`，布局会为它预留空间，但不绘制框内容；真正的子内容由上层读取
  `InlineContents` 后自行绘制。限制：Avalonia `TextLayout` 没有原生 inline object，
  `PlaceholderVerticalAlign.TextCenter` 只能近似成整行 `Center`；占位框高度不参与
  Avalonia 的行高计算，比默认字体行高更高的占位框可能溢出所在行。
- 范围查询与选择框：已完成。新增 `ITextLayoutRangeQuery`（继承
  `ITextLayoutQuery`）和 `TextRange`/`TextGranularity`/`TextInclusionStrategy`。
  `GetWordBoundary` 在 Avalonia 后端使用 `WordBreakEnumerator` 的 UAX #29 分段；
  `FillBoundingBoxes` 用每行 `TextLine.GetTextBounds` 得到按视觉顺序排列、已处理 BiDi
  的矩形，再按“先上后下、同一行从左到右”合并；`GetPathForRange` 返回 Core 的
  `RectPath`，`DrawReplay` 把它翻译成 `RectangleGeometry`/`GeometryGroup`；
  `GetRangeForRect` 由后端无关的 `TextRangeGeometry` 按字符或单词逐个测试包围盒。
  `MultiParagraphLayout` 会把范围查询拆到各段并把 y 坐标平移。限制：选择路径是矩形
  选区轮廓，不是 Compose 某些后端可提供的逐字形轮廓；相邻选区按矩形合并，不追踪
  BiDi 行的非连续视觉段。

---

## 11. 需要你决策的问题

1. **P1 是否现在开始？** 我建议先做 P1（命中/输入），因为它是你说的“点击测试”，
   而且可以独立于层/布局重写。
2. **DrawList 选哪条路？** A 保留为内部记录器、上层给 Compose 形状的 `DrawScope`（推荐）；
   B 改成即时绘制； C 维持现状。
3. **布局和 Modifier 是否按完整 Compose 形状重写？** 还是先做 P1/P2，布局/Modifier 暂缓？
4. **Snapshot 状态、语义、焦点、动画、文本** 哪些要进这一轮？还是先只做 P1/P2？

> 我不会在没有确认的情况下把 P3/P4 这种大重写直接做掉；P0/P1 可以按上面的方案落地。

---

## 12. 当前代码的具体不一致点（便于定位）

| 文件:行 | 问题 |
|---|---|
| `src/Reactor.Core/HitTest.cs:8,21` | 命中返回 `Node?`，不是路径 |
| `src/Reactor.Core/Node.cs:156-169` | 返回节点自身；父 bounds 外直接 null；闭区间 |
| `src/Reactor.Core/Node.cs:149` | `Opacity <= 0` 阻止命中 |
| `src/Reactor.Core/Node.cs:161` | 每次命中都 LINQ 排序 |
| `src/Reactor.Core/Geometry.cs:42` | `Contains` 闭区间 |
| `src/Reactor.Core/Input.cs:75-103` | 单趟派发；Up 重新 hit test |
| `src/Reactor.Core/Input.cs:113-155` | 全局 hover/capture；只认 `IClickable` |
| `src/Reactor.Core/Modifiers.cs:283-310` | `Clickable` 是命中过滤器，不是手势 |
| `src/Reactor.Core/Modifiers.cs:331-338` | `GraphicsLayer` 只是标记 |
| `src/Reactor.Core/Modifiers.cs:341-346` | `PointerInput` 只转发，没有 pass/consume |
| `src/Reactor.Core/Layout.cs:24-29` | `LayoutBehavior` 直接测量/摆放 |
| `src/Reactor.Core/Node.cs:99-112` | `Place` 写绝对坐标 |
| `src/Reactor.Core/Drawing.cs:55-131` | 保留式 DrawList + 7 原语 |
| `src/Reactor.Core/Node.cs:70` | `Tag` 被协调器用来存 Key（声明层泄漏） |
| `src/Reactor.Core/Modifiers.cs:313-328` | `Focusable`/`Semantics` 只有标记/字符串 |
| `src/Reactor.Rendering.Avalonia/ReactorRoot.cs:60-70` | 每次 Render 全量生成 DrawList |
| `src/Reactor.Rendering.Avalonia/LayerHost.cs:49-55` | 只重放单层 DrawList，没有 LayerPlan 驱动 |

---

## 13. 一句话总结

**Compose 的下半部分是“布局节点 + coordinator 链 + pointer input 路径 + 按需层”，
我们现在是“Node + 单趟 Router + 扁平 DrawList”。P1 先把命中/输入改成路径 + 三趟，
P2 再把层/合成补上；布局和 Modifier 的形状要不要完整重写，需要你确认。**

---

## 14. 性能数据（2026-12-09）

这些数据的目的是**定位成本**，不是压测门槛；CI 里只检查输出是否正确（`PASS` 和退出码），
不比较绝对耗时。

### 14.1 环境与口径

| 项 | 值 |
|---|---|
| 机器 | 本机 Windows，桌面 x64 |
| 运行时 | .NET 11 / Avalonia 12.2.1 |
| 构建 | `Release` |
| 渲染 | Avalonia headless 平台 + Skia，`RenderTargetBitmap` 的立即绘制上下文；CPU 软件栅格化，无 GPU |
| 文本 | 54 字符，Segoe UI 16px，目标表面 512×256 @96dpi |
| 采样 | `N=2000`，每项先跑一遍预热，取第二遍；`Stopwatch` 计时 |

复现命令：

```powershell
dotnet run -c Release --project avalonia-reactor/demo/Reactor.Demo/Reactor.Demo.csproj -- --textbench
dotnet run -c Release --project avalonia-reactor/demo/Reactor.Demo/Reactor.Demo.csproj -- --layerlab
```

### 14.2 文本整形与绘制

`--textbench` 两次 Release 运行的区间，单位 µs/次：

| 操作 | 每次耗时（µs） | 说明 |
|---|---:|---|
| `AvaloniaTextShaper.Create` | 2.1 – 2.8 | 框架真实入口；纯文本路径只建 `FormattedText` 和类型信息，整形是惰性的 |
| `new FormattedText(...)` | 0.27 – 0.33 | 构造本身几乎不整形 |
| `new TextLayout(...)` | 159 – 162 | 真正完成断行 + 整形；这是“整形一次”的真实成本 |
| `DrawText(FormattedText)` | 151 – 156 | 每次枚举行都会重新 `FormatLine`，所以重复绘制时反复整形 |
| `TextLayout.Draw` | 14.1 – 15.0 | 复用已经整形的 `TextLayout`，只做字形提交 |
| `DrawGlyphRun` | 12.5 – 13.4 | 直接提交一条字形 runs，成本最低 |
| `DrawGlyphRun` + `Scale(1.25)` | 16.7 – 17.1 | 缩放会多一次变换/字形处理，约 +3–4µs |
| `DrawImage`（文字位图 blit） | 8.3 – 11.1 | 预栅格化后只做位图拷贝 |
| `DrawRectangle` | 1.4 – 2.2 | 基准操作 |

结论：

- **整形是文本的大头**：一次 54 字符的断行 + 整形约 0.16ms，而字形提交本身约 0.013ms。
- **`FormattedText` 不是“整形一次”的缓存**：`DrawingContext.DrawText(FormattedText)` 每次
  都会通过行枚举重新 `FormatLine`，所以它的绘制成本接近“整形 + 绘制”（0.15ms 级）。
- **复用 `TextLayout` 约快 10 倍**（0.015ms 级），预栅格化成位图再 blit 还能再低一个数量级。
- 当前纯文本后端在 `AvaloniaTextLayout` 里保存的是 `FormattedText`，因此**每次重录文本内容
  都会重新整形**。由于 `CompositionNodeTree` 按 Node 缓存内容快照，这个成本只发生在
  `InvalidateDraw` 或内容变化时，而不是每个合成帧；但如果后续要优化文本重录，应优先
  考虑“纯文本也缓存一份整形好的 `TextLayout`”，而不是位图缓存（位图缓存 API 仍被阻塞）。

### 14.3 整屏 14px 文本（1000×1000）

用 14px Segoe UI 铺满 1000×1000，60 行 × 150 字符，共 9059 字符；`N=64`，
Release、CPU Skia，单位 ms/次（一次 = 重画整屏文本）：

| 绘制方式 | 每次耗时（ms） | 相对 `FormattedText` |
|---|---:|---:|
| 一个多行 `FormattedText`，每次重画都重新整形 | 5.75 – 6.01 | 1.0× |
| 一个多行 `TextLayout`，复用整形结果 | 1.80 – 2.14 | **约 2.8 – 3.3× 更快** |
| 60 个独立单行 `FormattedText`（更接近 60 个 TextNode） | 5.48 – 5.79 | 1.0× |
| 60 个独立单行 `TextLayout`（复用整形结果） | 1.95 – 2.27 | **约 2.5 – 2.9× 更快** |
| 整屏预栅格化位图 blit | 0.52 – 0.56 | 约 10× 更快 |

结论：

- 整屏文本时，**栅格化字形本身成为大头**，所以缓存整形结果的收益从单行文本的约 10×
  降到约 3×；但 1000×1000 整屏重画仍只需 **约 2ms**，占 60fps 预算（16.7ms）约 12%，
  占 120fps 预算（8.3ms）约 24%，可以接受。
- 位图 blit 再快约 3.5×，但要多一次初始整形 + 栅格化（约 6ms）、约 4MB 的 1000×1000 RGBA
  纹理，以及失效管理；只有“整屏文本每帧都在变”才值得。
- 我们的模型里移动/缩放/透明度只改 `CompositionVisual`，不重录内容（14.4 验证），
  所以整屏文本不会每帧重画；**只缓存整形结果足够，位图缓存仍不需要**。
- 60 个独立单行节点与整段多行的趋势一致，说明收益来自“复用整形结果”，而不是
  因为把多行合并成一次绘制。

### 14.4 层变换不重录内容

`--layerlab` 在 headless 窗口里给示例按钮挂 `DrawCounter` + `GraphicsLayer`，连续 24 次同步：

| 阶段 | 自身内容重录次数 | 说明 |
|---|---:|---|
| 稳态（只同步） | 0 | 没有失效就不重录 |
| 只改 `GraphicsLayer.Transform` | 0 | 层属性直接改 `CompositionVisual`，不碰 Node 内容 |
| 显式 `Node.InvalidateDraw()` | 1 | 只重录一次 |
| 之后再同步 | 0 | 回到稳态 |

输出为 `RESULT baseline=1 steady=1 transform=1 invalidate=2 settled=2` 和 `PASS`。
这验证了“层变换/透明度不重录内容”的设计目标；内容重录与合成层属性是两条独立路径。

### 14.5 测试规模

| 项目 | 测试数 | 内容 |
|---|---:|---|
| `Reactor.Core.Tests` | 205 | 布局、命中、指针、modifier、coordinator、文本、语义、焦点、动画 |
| `Reactor.Rendering.Avalonia.Tests` | 83 | 合成视觉树、clip、变换、绘制重放、语义 peer、键盘宿主 |
| `Reactor.Declarative.Tests` | 15 | 协调器、提交、Key、声明层 modifier |
| `Reactor.Rendering.Avalonia.PixelTests` | 10 | headless + Skia 真实窗口像素端到端；独立进程避开全局渲染状态 |
| **合计** | **313** | `dotnet test avalonia-reactor/AvaloniaReactor.slnx` |
| `--selftest` | 18 项检查 | 不启动 Avalonia 的确定性演示自测 |

说明：像素测试单独一个项目、单独一个进程，是因为 headless 平台、窗口、渲染计时器和
`Dispatcher.UIThread` 都是进程级全局状态；和渲染单元测试同进程会互相抢渲染循环。
