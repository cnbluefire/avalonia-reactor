# Avalonia.Reactor

> **实验性原型项目，不具备可用性。** 本项目是一个研究性质的声明式 UI 框架原型：API 不稳定、没有发布与兼容承诺、控件覆盖与无障碍/本地化等生产要素均不完整，仅用于验证一条技术路线——**以函数组件 + Hooks 描述 UI，经源生成器产出不可变 Element 描述，由协调器同步到自研的运行时节点树，最终通过 Avalonia 的 Composition 合成层渲染**，并在控件外观与行为上对齐 WinUI 2026（perf2026 模板与原生数值）。请勿用于生产项目。

## 1. 项目介绍

Avalonia.Reactor 基于 Avalonia 12 与 .NET 11，提供一套自绘的声明式 UI 栈：

- **描述层（Element）**：用 C# 函数组件（`[Composable]` 标记的静态方法）以函数式写法拼装界面，函数返回不可变 Element 记录树；
- **运行时层（Node）**：协调器按身份路径把 Element 树增量同步到自研的 Node 树，Node 负责量测、排列、绘制记录、命中测试、焦点与滚动等全部运行时行为；
- **合成层（Composition Visual）**：Node 的绘制记录（DrawList）回放到 Avalonia CompositionVisual 树，由 Avalonia/Skia 合成上屏；
- **控件层**：50 余个控件按 WinUI perf2026 的模板、主题资源与动效数值用函数组件自绘实现（按钮、输入框、下拉、选择器、导航视图、富文本/Markdown 等），全部经由 `demo/Reactor.Gallery` 展示验证。

顺带一提：本项目的框架实现、控件对齐、回归测试与本文档，大部分由 AI 编程助手 **Muse Ember 1.1 Free**（OpenCode）在与维护者的结对开发中完成——右下角那行构建号，标记的正是它改过的代码。

### 1.1 参考来源

本项目不从零发明概念，而是把四个成熟体系的对应部分拼装并互相校验：

| 来源 | 借鉴了什么 |
| --- | --- |
| **microsoft-ui-reactor**（Microsoft.UI.Reactor） | Element 不可变记录模型（`Element` 记录 + 工厂/`with` 表达式）、协调器（Reconciler）按记录相等短路与挂载/更新两段式同步的思想、Hooks 语义（`UseState`/`UseEffect`/`UseMemo`/`UseTransition`/`AnimateValueAsState` 的命名与行为口径）、Gallery 展示应用的结构。其动画/组合状态挂在原生控件视觉上的做法，在本项目中对应为独立的 Composition Visual 层。差异：microsoft-ui-reactor 渲染真实 WinUI 控件，本项目不创建任何原生控件，全部内容自绘。 |
| **Avalonia** | 布局系统的三段契约（量测 `Measure` → 排列 `Arrange` → 绘制）与约束传播模型；Grid 轨道算法按 Avalonia 实现逐格对齐移植；文本整形管线（`TextLayout`/`FormattedText`）直接复用；Composition 合成器、`PopupRoot` 原生弹窗窗、屏幕工作区、剪贴板、IME 客户端等平台能力直接使用（见 §3.5）。 |
| **Jetpack Compose** | 语法面：函数组件拼树、`Modifier` 链式修饰、Box/Row/Column/Spacer/Weight 的布局语义、`LocalTextStyle` 式环境作用域、`MonotonicFrameClock` 帧钟、`Animatable` + `AnimationSpec`（Tween/Spring/Repeat）动画模型、`animateValueAsState`/`updateTransition`、`BringItemIntoView` 对齐语义、LazyList 窗口化与缓存窗口口径；协调器的身份模型对应 Compose 的 group 身份（父身份 + 子段路径）。 |
| **React** | Element 作为不可变描述与运行时实例分离的基本形态、按 Key/位置复用实例的协调思路、Hooks 按调用次序占槽的契约与 `useEffect` 清理语义。差异：React 的 Fiber 兼任描述消化与实例树，本项目把「描述（Element）」「实例（Node）」「像素（Composition Visual）」拆成三棵独立的树，各自有明确的职责边界（见 §3）。 |

### 1.2 截图与运行

Reactor.Gallery 首页（分类导航 + 最近添加卡片）：

![Reactor.Gallery 首页](docs/gallery-home.png)

运行 Gallery：

```bash
dotnet run --project demo/Reactor.Gallery/Reactor.Gallery.csproj
```

运行测试套件（跑前先关掉正在运行的 Gallery/Demo，否则 `Reactor.dll` 被锁定、构建静默沿用旧二进制）：

```bash
dotnet test AvaloniaReactor.slnx --nologo
```

## 2. API 设计

### 2.1 Hooks

所有钩子都标记 `[ReactorHook]`，只有两类入口（分析器强制，见 `src/Reactor.Generator/HooksAnalyzer.cs`）：

- **`ctx.` 实例形式**：在 `[Composable]` 函数体、[`[ReactorHook]`] 自定义钩子函数体、或手写 `Element.Render` 重写体内部调用；
- **`Hooks.` 静态形式**：不带 `ctx` 参数的镜像入口（协调器在展开元素时压入环境帧，渲染期外调用会直接抛错）。

**限制（硬规则，违反者分别报 `REACTOR_HOOK001` / `REACTOR_HOOK002` / `REACTOR_HOOK003`）**：

1. 钩子只能在上述作用域内调用（`REACTOR_HOOK001`：作用域外调用）；
2. 钩子必须**无条件、顶层、按固定次序**调用——条件分支、循环、回调内调用都会使槽位错位（`REACTOR_HOOK002`：条件上下文调用；运行时槽位种类标签不一致时也会抛错）；
3. `[Composable]` 函数不能被直接调用（`REACTOR_HOOK003`）：只能通过它生成的 Element 类型构造出来交给协调器展开；
4. Element 派生类型不得声明可变成员（`REACTOR_ELEM001`/`REACTOR_ELEM002`）。

`RenderContext` 上的钩子全集（`src/Reactor/Declarative/Component.cs`）：

| 钩子 | 返回 | 作用 |
| --- | --- | --- |
| `UseState<T>(initial)` | `(T Value, Action<T> Set)` | 顺序槽位状态。写入（值不相等时）通知重组器合并调度下一帧重组合；同一帧多次写入只重组一次。 |
| `UseSnapshotState<T>(initial)` | `SnapshotState<T>` | 可观察状态：写入不要求重组，在量测/绘制期间读它的节点会自动失效重绘（如滚动偏移、悬停态、动画进度）。适合高频变化的值。 |
| `UseAnimatable<T,V>(initial, converter)` | `Animatable<T,V>` | 同位置跨渲染稳定的可动画值，绑定宿主帧钟逐帧推进；组件销毁时自动停播。读取 `Value` 建立快照观察。 |
| `AnimateValueAsState<T,V>(target, spec, converter)` | `Animatable<T,V>` | 声明式动画值（Compose `animateValueAsState`）：目标变化时自动朝新目标重定向动画；首次渲染直接落到目标值。 |
| `UseTransition<S>(state)` | `StateTransitionScope<S>` | 状态转换（Compose `updateTransition`）：按当前状态返回各命名动画值，随状态切换自动重定向。 |
| `UseInteraction()` | `(InteractionSource Source, Focusable Focusable)` | 预绑定的交互状态对：同一帧槽内跨渲染同实例，Source 与 Focusable 互绑，供控件绘制悬停/按下/聚焦视觉。 |
| `UseMemo<T>(factory, deps…)` | `T` | 依赖变化时才重算的缓存值（依赖按 `Equals` 逐项比较）。 |
| `UseEffect(Action, deps…)` | `void` | 依赖变化时先清理后执行副作用。 |
| `UseEffect(Func<Action?>, deps…)` | `void` | 同上，回调可返回清理函数，依赖变化或卸载时调用。 |
| `UseRef<T>(initial)` | `Ref<T>` | 跨渲染稳定的普通引用盒（写入不触发任何失效）。 |
| `UseCompositionRef(onChange?)` | `CompositionRef` | 合成引用逃生舱：经 `.CompositionRef(ref)` 挂到元素后，渲染层把该元素的 CompositionVisual 与变化（挂载/尺寸/解绑）交给回调，可直接用原始组合视觉起动画，全程不经过快照状态。 |

静态入口 `Hooks`（`src/Reactor/Declarative/Hooks.cs`）镜像其中七个（`UseState`、`UseSnapshotState`、`UseMemo`、`UseEffect`×2、`UseRef`、`UseInteraction`），没有 `ctx` 参数时靠协调器压入的环境帧定位当前组件。

### 2.2 [Composable] 函数与生成结果

一个带状态的页面函数（`demo/Reactor.Gallery/GalleryPagesBasicInput.cs`，节选）：

```csharp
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
            // …
        }};
}
```

注意同页里 `new ToggleButton(...)`、`new Column { ... }` 都是生成的 Element 类型（包括布局容器），函数体只是拼描述树，不直接产出任何运行时对象。

源生成器（`src/Reactor.Generator/ComposableGenerator.cs`）为每个 `[Composable]` 函数生成的 Element 类型（真实产物，节选自构建输出）：

```csharp
// <auto-generated/>
#nullable enable

namespace Reactor.Gallery;

[global::Reactor.Declarative.RenderImplementation(nameof(global::Reactor.Gallery.GalleryPages.ToggleButtonControlPage_Render))]
[global::System.CodeDom.Compiler.GeneratedCode("Reactor.Generator", "1.0.0")]
public sealed record ToggleButtonControlPage() : global::Reactor.Declarative.Element, global::Reactor.Declarative.IComposableElement
{

    public override global::Reactor.Declarative.Element? Render(global::Reactor.Declarative.RenderContext ctx)
        => global::Reactor.Gallery.GalleryPages.ToggleButtonControlPage_Render(ctx);
}
```

带参数的函数则把每个参数变成同名属性，`Render` 转发传入（同样是构建产物）——源函数签名：

```csharp
[Composable]
public static Element Divider_Render(
    RenderContext ctx, bool vertical = false, double thickness = 1, Color? color = null)
{
    var theme = ThemeAmbient.Current;
    var resolved = color ?? theme.DividerStrokeColorDefault;
    return new Box {
        Modifier = Modifier.Empty
            .Then(vertical ? (Modifier)new FillMaxHeightElement() : new FillMaxWidthElement())
            .Then(new SizeElement(vertical ? thickness : null, vertical ? null : thickness))
            .Then(new BackgroundElement(resolved))};
}
```

生成类型：

```csharp
[global::Reactor.Declarative.RenderImplementation(nameof(global::Reactor.Declarative.Controls.ControlRenders.Divider_Render))]
[global::System.CodeDom.Compiler.GeneratedCode("Reactor.Generator", "1.0.0")]
public sealed record Divider(global::System.Boolean Vertical = false, global::System.Double Thickness = 1, global::Reactor.Core.Color? Color = default) : global::Reactor.Declarative.Element, global::Reactor.Declarative.IComposableElement
{
    public override global::Reactor.Declarative.Element? Render(global::Reactor.Declarative.RenderContext ctx)
        => global::Reactor.Declarative.Controls.ControlRenders.Divider_Render(ctx, Vertical, Thickness, Color);
}
```

约定（违反者在生成期报 `REACTOR_GEN001`–`011`）：函数名以 `_Render` 结尾、必须是静态非泛型方法、返回 `Element`、参数不能是 `ref`/`out`/`in`；生成落点由 `[GeneratedElementOptions]` > `ReactorGeneratedElementLocation`/`ReactorGeneratedElementCustomNamespace` 两个 csproj 属性 > 默认值（同命名空间顶级类型）三档决定。

### 2.3 [Composable] 函数与 Element 的关系：为什么必须加一层 Element

`[Composable]` 函数是**写法**：它在渲染期被协调器调用，读钩子槽位、返回一棵新的描述子树。生成出来的 Element 类型是**工件**：函数参数被固化为记录属性，函数体被包在 `Render(ctx)` 后面。调用方永远只构造 Element 记录、从不直接调用函数。这一层不是冗余，而是协调器工作的前提，原因有四：

1. **身份与复用需要稳定的物化描述。** 协调器按「父身份 + (Key 或位置段)」的身份路径把新树映射到旧 Node 上复用或新建（`Reconciler`）。Compose 能直接函数拼树，是因为编译器改写+slot table 在每个调用点记录 group 身份；C# 侧没有等价的组合编译变换，把每次调用物化成「类型 + 参数」的记录，类型与参数构成可比较的身份材料，协调器单遍走查即可复用、更新、删除的中最小变更。
2. **脏帧子树重组需要明确的组件边界。** 状态写入只脏当前组件的「帧」，引擎按帧只重渲染该子树（`ComponentEngine.ComposeDirtyFrames`），而不触碰其余部分。若函数直接建节点树，运行时无法界定哪片节点属于哪个组件实例，也就无法做局部重组与卸载清理。
3. **描述便宜可丢弃，节点昂贵有状态。** 每帧新建记录树成本极低；Node 持有量测缓存、布局结果、滚动偏移、焦点、浮层会话等重状态，按身份原地复用、只 `Update` 增量字段。把描述与实例分开，才能做到「参数没变就整段跳过」（记录相等短路 + 同实例跳过）。
4. **生命周期与离场保留以描述身份为锚。** 挂载、更新、离场过渡保留期间的播完摘除、effect 清理、动画取消，都需要一个稳定、可比较的「这是上次的哪个位置」的标记；函数调用本身没有这种标记，Element 路径有。

与 React 对照：React 的 `createElement` 同样把组件调用物化为描述对象，协调器（Fiber）再落实例——本项目与之同构，只是把「描述 / 实例 / 像素」拆成三棵树而不是两棵（见 §3），且用源生成器代替手写工厂函数。

### 2.4 Modifier API 设计：怎么写、为什么需要

每个 Element 都携带一条不可变的 Modifier 链（`Element.Modifier`，见 `Declarative/Element.cs`）。Modifier 是本框架里与 Hooks 并列的一级 API 面：几乎所有「贴在元素外面的行为」——内边距、尺寸、背景、边框、阴影、裁剪、点击、焦点、键盘、语义、视觉属性通道——都不是元素类型的属性，而是链上的一段。这与 Compose 的 `Modifier` 链同源，但落点上刻意对齐了本项目的三层结构：**描述符活在 Element 层，运行时节点活在 Node 层，像素层只消费其中两类节点的最终状态**（`Core/Modifiers.cs`）。

**为什么需要这层东西**

1. **横切关注点与元素类型正交。** 内边距、尺寸钳制、背景、裁剪、点击、焦点对几乎所有元素都成立。若不做 Modifier，只能二选一：给每个控件各塞一份属性（类型爆炸、每控件重复一遍），或用包裹容器逐层套（`Box[Box[Box[...]]]`），而包裹容器会改变参与布局/命中/身份的节点数与语义。链上追加一段描述符即可，元素类型本身保持小而专（Box 只管叠放、Text 只管文本内容）。
2. **顺序即语义，只有链能无歧义表达嵌套。** 先加的在外层：`.Padding(8).Background(brush)` 的背景铺满含内边距的整块区域，`.Background(brush).Padding(8)` 的背景只在内容区——同一对修饰器、顺序不同结果不同。这正是 Compose Modifier 链的设计理由，本项目绘制期用 `DrawScope` 的空间推进实装同一语义（见下）。
3. **描述与运行时分离的天然落点。** Element 记录保持纯数据（类型 + 参数 + 一条 Modifier 描述符链）；描述符同样不可变、用完即弃，每帧新建、按值相等比对；真正持有状态的运行时 `ModifierNode` 由链负责跨帧复用。参数走元素属性、行为横切走 Modifier，各就其位。
4. **一层定义、三层消费。** 同一条链在量测期被布局家族消费、绘制期被绘制家族消费、命中期被指针家族消费、组合期被 Clip/VisualProperties 消费——横切行为的实现集中在修饰器节点里，元素本体和各阶段管线都不必为每种行为开特例分支。

**怎么写**

链从 `Modifier.Empty` 起、或直接写在元素的 `Modifier` 属性上；元素级 fluent（`ElementFluentExtensions`）把段追加到元素自带链尾并保持具体类型不变，链级扩展（`ModifierFluentExtensions`）只拼链、由元素属性或 `Then` 携带：

```csharp
// 元素级 fluent（最常用）：顺序即嵌套次序，先写在外层
new Box { Children = … }
    .Padding(new Thickness(12, 5, 14, 7))
    .Background(brush)
    .Clip(4)

// 控件实现里的显式形态：描述符就是参数单，`Then` 串联
Modifier = Modifier.Empty
    .Then(new ClickableElement(onClick) { Enabled = enabled })
    .Then(new FocusableElement(existingNode: focusable))
    .Then(new PaddingElement(new Thickness(12, 5, 14, 7)))
```

常用段（写法 → 描述符；生效阶段见 §3.7 的时序）：

| 写法 | 描述符 | 作用 |
| --- | --- | --- |
| `.Padding(insets)` | `PaddingElement` | 量测时缩约束、结果加回四边；绘制空间推进到内容区 |
| `.Size(w,h)`、`MinSizeElement`/`MaxSizeElement` | `SizeElement` 等 | 定尺寸 / 钳制量测结果 |
| `.FillMax()`、`.FillMaxWidth()`、`.FillMaxHeight()` | `FillMaxElement` 等 | 顶满可用空间 |
| `.Offset(x,y)` | `OffsetElement` | 排列偏移 |
| `.Background(color[,radius])` | `BackgroundElement` | 绘制期填底（在 Padding 前画全幅、后画内容区） |
| `.Border(...)`、`.Shadow(elevation)` | `BorderElement`、`DropShadowElement` | 边框 / 分层模糊阴影 |
| `.Clip(radius)` | `ClipElement` | 圆角裁剪（自身绘制 + 子树经组合容器，见 §3.7） |
| `.VisualProperties(...)`、`.Opacity(v)` | `VisualPropertiesElement` | 透明度/平移/缩放/旋转通道 + 可选逐通道插值规格（组合层播，见 §2.6） |
| `ClickableElement`、`FocusableElement`、`KeyHandlerElement`、`SemanticsElement` | 同名 | 命中、焦点、键盘、语义（多由控件实现内部挂载，对外经控件参数暴露） |
| `.Align(...)` 等、`.Weight(w)`、`.GridCell(...)`、`.BringItemIntoView(...)` | `AlignElement`、`WeightElement`、`GridCellElement`、`BringItemIntoViewElement` | 自身对齐 / 主轴权重 / 格子定位 / 列表挂载定位（最后一项见 §2.5） |

用写规范（API 契约，机制见 §3.7）：描述符是易失参数单——每帧新建没关系，协调器按值相等复用运行时节点并只刷新变化的字段；**不要在描述符里塞可变状态**，需要跨帧状态就用引用型参数由调用方长期持有（如滚动/列表状态、交互源）经元素属性传入；顺序不要随意重排，同段不同序是不同语义。

### 2.5 虚拟化 API 设计：只写「第 i 项是什么」

虚拟化解决的问题：项数上万时，全量生成元素、建节点、量测排列的成本不可接受。API 侧的回答与 Compose 的 Lazy 列表一致——使用者只提供**项数**与**按绝对索引生成项的工厂**，运行时只物化（生成元素实例并建节点）视口窗口附近的项，窗口外不生成、不建节点。四个元素（`Declarative/Element.cs`，状态均为必填且须经钩子长期持有，不要每次渲染新建）：

| 元素 | 对标 | 关键参数（除 State 外） |
| --- | --- | --- |
| `LazyList` | Compose `LazyColumn`/`LazyRow` | `ItemCount: Func<int>`、`ItemFactory: Func<int, Element>`、`Orientation`、`Spacing`、`BeyondBoundsItemCount`（可见区前后额外物化数，默认 0）、`KeySelector`、`AnimateItems`（项动画开关） |
| `LazyGrid` | `LazyVerticalGrid`/`LazyHorizontalGrid` | `Cells`（Fixed/Adaptive/FixedSize 泳道定义）、`Spacing`/`CrossSpacing`、`SpanSelector`（每项跨道数选择器） |
| `LazyStaggeredGrid` | `LazyVerticalStaggeredGrid` 等 | `Cells`（等宽泳道，最短泳道装箱）、`SpanSelector`（整行跨道） |
| `Pager` | `HorizontalPager`/`VerticalPager` | `PageCount`、`PageContent`、`PageSize`（默认 Fill）、`PageSpacing`、`SnapPositionalThreshold`（低速释放吸附阈值，默认 0.5）、`SnapDistance`（默认至多一页） |

最小写法：

```csharp
[Composable]
public static Element ItemList_Render(RenderContext ctx)
{
    var items = new[] { "甲", "乙", "丙" };
    var state = ctx.UseMemo(() => new LazyListState());
    return new LazyList {
        State = state,                          // 必须经钩子长期持有；窗口与尺寸缓存都挂在它上面
        ItemCount = () => items.Length,         // 每次测量时读取；项数变化时尺寸缓存清空
        ItemFactory = i => new Text { Value = items[i] },  // 只有窗口内的索引会被调用
        BeyondBoundsItemCount = 2,
    };
}
```

**状态侧定位 API**（`LazyListState` 继承自通用 `ScrollState`，另加首可见项索引）：

| 方法 | 语义 |
| --- | --- |
| `Offset` / `MaxValue` / `ScrollTo(px)` | 继承自 `ScrollState` 的像素偏移面；与普通滚动容器、滚动条共用同一状态基类 |
| `ScrollToItem(index, offsetPx = 0)` | 立即跳到指定项（附加偏移为正时项再沿滚动方向滚出该像素）；已测过且视口已知时立即按估算落位、随后量测里按实测再精炼，未测过时只记「待决项锚」由首测落位 |
| `BringItemIntoView(index, alignment)` | 立即把指定项按对齐方式放进视口并在测量时以当次视口/实测尺寸再精炼一次 |
| `AnimateScrollToItem` / `AnimateBringItemIntoView` | 平滑滚动版（返回 `Task`）：距离超过 100 项且超过 1500px 时先瞬移到目标邻近再动画接近（Compose 的 teleport 口径）；无帧时钟时退化为直接跳 |
| `FirstVisibleIndex` | 最近一次测量看到的首个可见项索引（只读，用于业务侧联动） |

`ScrollAlignment` 四值（同一枚举双轴同义）：`Minimal`（已可见不动、越界侧贴边；项大于视口时对齐起点）、`Start`（项起点贴视口起点）、`Center`（项中心对齐视口中心）、`End`（项终点对齐视口终点），全部钳制在合法滚动范围内。还有两个入口：

- **列表级挂载定位修饰器** `.BringItemIntoView(index, alignment)`（元素 fluent）：节点首次测量登记一次对齐定位，同一配置不重复触发、配置变化才再登记——弹窗每次打开重建内容时天然形成「打开沿」重新定位（如 ComboBox 展开居中选中项即走此路），用户手动滚动后不会被吸回去；
- **节点级请求器** `BringIntoViewRequester`：挂在已物化的节点上，调 `BringIntoView(alignment)` 沿祖先滚动链最小滚动到位（未物化的虚拟项不能用它，按索引走状态侧 API）。

**视口模式契约（M77）**：主轴有界时列表自带滚动视口（独立模式，与普通滚动容器同一套拖动/滚轮/惯性行为）；主轴无界时进入内嵌模式——借最近祖先滚动器（或窗口）的可见切片只物化交集段，自身不滚动、定位委托祖先链执行。也就是说虚拟列表可以套在任意层级的滚动容器里、在任意深度保持窗口化；`Pager` 例外，它不参与内嵌切片，使用时须给有界主轴尺寸。

**与普通 `Scroll` 的分工**：内容已知有限时用 `Scroll` + `Children` 全量物化（简单、无估算）；项数大、动态增删或无限滚动时用 Lazy 家族换取窗口化（代价是尺寸估算与多趟收敛，见 §3.6）。两者状态同源（`LazyListState : ScrollState`），滚动条等外围件可复用。

### 2.6 动画系统

动画系统分四层，从底向上：

**① 帧钟与值动画核心（Core）**

- `MonotonicFrameClock`（`Core/FrameClock.cs`）：单调帧时钟抽象，对应 Compose 的同名概念。生产实现是渲染层的 `AvaloniaFrameClock`（挂 Avalonia 渲染计时器逐帧推进）；测试注入 `ManualFrameClock` 手动拨钟，时序可确定性复现。
- `Animatable<T,V>`（`Core/Animatable.cs`）：值背景是 `SnapshotState<T>`，在组合/量测/绘制期读 `Value` 建立观察；`ClockAnimationExecutor` 每帧按规格闭式求值写回，值变化自动使观察者失效，播完不再请求帧。
- 动画规格（`Core/AnimationSpec.cs`）：`TweenSpec`（固定时长+曲线）、`SpringSpec`（阻尼振子闭式解）、`RepeatableSpec`/`InfiniteRepeatableSpec`（重复/无限循环与反向）；滚动专用 `ExponentialDecayAnimationSpec`（`Core/Scroll.cs`，指数衰减）。缓动含 WinUI 的 `CubicBezier(0,0,0,1)` 快入缓停曲线。

**② Hooks 层动画入口**

- `UseAnimatable`：手动驱动动画值；
- `AnimateValueAsState`：声明式——目标值变化即自动重定向动画（首帧直接落目标）；
- `UseTransition<S>`：状态机式多动画同步（对应 Compose `updateTransition`），`StateTransitionScope.Animate(name)` 按名取动画值。

**③ 声明式过渡（进场/离场）**

- 描述：`Transition` 预设 `Fade` / `Slide(edge, distance)` / `Scale(from)` / `Split`，可组合（`+` 并行）、单侧（`Enter`/`Exit`）、或非对称（`|` 入场/离场各一份），挂在元素上经 `TransitionElement` 携带共享规格（`Core/Transitions.cs`）。
- 落点：过渡只作用于元素根视觉的 `VisualProperties` 通道（不透明度、平移、缩放、旋转，各通道可带自己的过渡规格）；`TransitionVisualSync` 状态机负责进场首播与离场保留（协调器先标记离场、播完才真正摘除节点）。
- 执行面：`VisualAnimationBinder` 把通道值翻译为 Avalonia 组合关键帧动画；底部是 `IAnimatedVisual`/`IVisualAnimation`/`IVisualAnimationFactory` 接缝（渲染层），真实现包 Avalonia `CompositionVisual`，测试替身只记录写入请求——动画的「画什么」在 Core 决策，「怎么播」交给合成器在渲染线程插值，播中不回 Node 层。

**逃生舱**：`UseCompositionRef` 把元素的原始 CompositionVisual 交给回调，调用方可用 Avalonia 组合 API 直接起动画（如转圈），不经过快照体系。

**④ 控件级动画（各自实现、共用上面的原语）**

- **裂开/裁剪窗动画**：ComboBox 用 `SplitClipState` 驱动外层 Clip 的 Insets（WinUI SplitOpen 的裁剪窗做法）；Date/Time 选择器飞层用 `AnimatedClip`（继承 `Clip`，只更新 Insets）以高亮带中心为轴生长裁剪窗，背景/阴影/内容同窗揭示；
- **浮层入场滑动**：`PopupAnimations.EntranceSlideSpec`（250ms + WinUI 快入缓停曲线），呈现器写挂载偏移、等视觉就位后归零播出滑入；
- **滚动动画**：`ScrollBehavior` 的衰减惯性飞行 + 弹簧收敛、回弹过冲的弹簧归位（`Overscroll.cs`）、级联滚动在嵌套容器间的结算；`LazyList` 等虚拟化容器的 `ScrollToItem`/`BringItemIntoView` 支持动画版与远距离瞬移；
- **控件内动效**：LoopingSelector 的衰减飞行 + 167ms 吸附补间、Toggle 的弹簧（stiffness 400）、胶囊指示器揭示（`CapsuleRevealSpec`，167ms）、ContentDialog 的进场缩放淡入/退场淡出（`ContentDialogMotion`）、Shimmer 等，均建在 `Animatable` 与上述规格之上。

## 3. 项目内部结构：三棵树

```
[Composable] 函数 ──(生成)──▶ Element 树（描述）
                                  │ 协调器按身份路径同步
                                  ▼
                              Node 树（运行时：量测/排列/绘制记录/命中/焦点）
                                  │ DrawList 记录 + 属性同步
                                  ▼
                        Composition Visual 树（像素：Avalonia 合成层）
```

### 3.1 Element 树

**定位**：一次渲染的不可变 UI 描述（`Declarative/Element.cs` 起）：`abstract record Element` 只带 `Key` 与不可变的 `Modifier` 链；布局容器是各自独立的类型（`Box`/`Row`/`Column`/`Grid`/`Canvas`/`FlexBox`，共同基类 `Container` 只留子项集合与最小约束透传，内边距不是容器属性、是修饰器）；文本、输入、富文本、浮层锚点等都是记录类型；函数组件则是源生成器产出的记录子类（见 §2.2）。**不保存任何运行时状态**——滚动偏移、焦点、文本布局全是 Node 的事，Element 唯一允许的过程性数据是引用型参数（如 `ScrollState`、`LazyListState` 由调用方持有、经属性传入）。

**对标**：

- **React**：对应 React 的 element 描述层（`createElement` 的产物）。区别是 React 的 Fiber 同时承担描述消化与实例保存，本项目把这部分拆给了第三棵树与协调器持有的组件帧（`FrameRegistry` 中的钩子槽位表）。
- **microsoft-ui-reactor**：对应它的 Element 记录层（同样是不可变记录 + `with` 表达式变体）。区别是它记录直接对应真实 WinUI 控件类型，本项目的记录只对应自研 Node 类型。
- **Compose**：Compose 没有物化描述层，函数经编译器改写后直接向 Applier 发射节点变更；最接近的对应物是组合期写入 slot table 的 group 记录。本项目的 Element 树相当于把 Compose 的「发射结果」显式化为一等数据。

**提供能力**：稳定身份（`Key` 或位置段构成路径）、参数相等短路（记录值相等整段跳过；含委托的标记 `IHasDelegatesElement` 例外强制刷新；自定义判等走 `ITreeMatchableElement`）、修饰器链的不可变表达、环境作用域元素（`TextStyleScope` 等按子树压栈/弹出的描述节点）、离场保留的描述侧标记（过渡动画播完前节点不摘）。

### 3.2 Node 树

**定位**：运行时实例树（`Core/Node.cs` 及各专用节点）。每节点持有已量测尺寸、排列后位置、修饰器运行时链、自内容绘制是否有效等状态；量测（`Measure(Constraints)`）、排列（`Place`）、绘制（三段：自身内容 / 子内容 / 覆盖层，产出 `DrawList` 操作序列而非直接写像素）、命中（指针事件三段分发 Initial/Main）、焦点与语义配置都在这一层完成。`SnapshotState` 的观察关系也挂在这一层：量测/绘制期间读到的状态在写入时自动使读者失效。

**对标**：

- **Compose**：对应 `LayoutNode`（量测/排列/绘制）+ `ModifierNode` 链（本项目的修饰器运行时节点按链序包住节点自身行为，`DrawModifierNode`/`LayoutModifierNode` 分工对应 Compose 的 DrawModifier/LayoutModifier）。
- **Avalonia XAML 控件树**：对应 `Control` 逻辑/视觉树中 `Layoutable` 的 Measure/Arrange 契约与 `Visual` 的边界/命中语义，但本项目不创建 Avalonia 控件对象——窗口内只有一个 `CompositionRoot` 控件承载，整棵 Node 树是纯托管对象，量测缓存、失效传播、命中遍历全部自研。

**提供能力**：约束量测与缓存命中（失效三级：`InvalidateMeasure`/`InvalidateArrange`/`InvalidateDraw`，全向祖先冒泡）、绘制记录（`DrawList` 操作流）、三段指针分发（Initial 观察趟 → Main 处理趟，含捕获与消耗）、焦点所有者（跨浮层窗共享）、滚动行为（`ScrollBehavior`）、虚拟化窗口物化（LazyList/LazyGrid/StaggeredGrid/Pager 的窗口同步由声明层物化器完成）、浮层内容根（`PopupNode` 独立子树）、文本/富文本/选择器等专用节点的完整编辑与选择逻辑。

### 3.3 Composition Visual 树

**定位**：像素层（`Rendering/CompositionNodeVisual.cs`、`CompositionNodeTree.cs`、`DrawReplay.cs`）。每个 Node 映射为一个子视觉层级：主视觉（自有变换/透明度）+ 内容子视觉（自内容绘制落在独立视觉上，与子节点视觉分层）+ 每条 Clip 一个嵌套裁剪容器（`ClipToBounds`）+ 阴影槽视觉（按链上层深挂在对应裁剪容器内首位）+ 覆盖层视觉。Node 的 `DrawList` 在脏时重录，由 `DrawReplay` 回放到 Avalonia DrawingContext（CustomVisual 的绘制回调）；布局/变换/透明度等属性在时钟驱动下直接同步到视觉，过渡动画则由 `VisualAnimationBinder` 译为合成器关键帧动画在渲染线程插值。

**对标**：

- **Compose**：对应 AndroidComposeView 的 RenderNode 层树（变换层、裁剪层、自绘内容分层）。
- **microsoft-ui-reactor**：它直接驱动真实 WinUI 控件并把控件的 Composition Visual 取出来做动画/转场（组合状态挂在每控件的 `ReactorState.Composition` 上）；本项目没有真实控件，这层逻辑树就是你的全部像素来源，相当于「没有控件的 microsoft-ui-reactor 的视觉层」。
- **Avalonia 本身**：直接复用的就是 Avalonia 的 CompositionVisual 树与合成器——本项目在它之上生成任意深度的自维护层级（裁剪容器、阴影槽、掩膜合成都在这一层用其 API 搭出来）。

**提供能力**：像素合成与裁剪容器、阴影的形状合成（矩形路径与子树掩膜两种，按节点类型自动裁决）、组合级关键帧动画（不经 UI 线程逐帧回写）、尺寸/偏移/透明度/变换的声明式同步、以及供视觉快照与调试的整树映射关系。

### 3.4 三棵树如何互相影响（时序与事件）

一次完整帧的流向（输入回路与渲染回路交汇于状态写入处）：

1. **输入**：Avalonia 原始指针/键盘事件经 `InputTranslator` 翻译为 Core 指针事件（点击次数、时间戳透传），`PointerInputEventProcessor` 沿 Node 树按 Initial→Main 两趟分发并做命中剪枝；处理器改状态（文本编辑、滚动偏移、钩子 `Set`）或通过 `SnapshotState` 写值；
2. **调度**：`UseState` 写入先问值是否相等、捕获环境动画规格，再通知 `Recomposer` 合并（同一帧多次写入只排一次重组）；观察型状态写只失效其读者节点，不排重组；
3. **重组合**：到调度帧时 `ComponentEngine` 按脏帧深度序只重渲染脏组件子树，展开结果经 `Reconciler` 按身份路径同步到 Node 树——参数相等或同元素实例整段跳过，未命中的旧节点摘除（带离场过渡的先保留播完）；
4. **量测/排列**：宿主 `CompositionRoot` 在 Avalonia 布局趟里对 Node 根走 `Measure`（约束自上而下、期望尺寸自下而上、缓存命中短路）与 `Place`（自上而下定位置）；
5. **绘制记录**：失效节点子树在绘制趟生成 `DrawList`（形状/文本/图片/裁剪压栈等操作序列）；
6. **同步像素层**：`CompositionNodeTree.UpdateTree` 把 Node 的尺寸/变换/透明度/裁剪链/阴影规格同步到 Composition Visual 树，脏节点的 DrawList 经 `DrawReplay` 重录到其内容视觉，合成器提交一帧。

动画帧不走第 2–5 步：`Animatable` 由帧钟逐帧写快照值，仅使读者失效（纯绘制读者只触发第 5–6 步的部分重录；VisualProperties 通道则由绑定器直接在合成器上插值，连重录都免了）。

**已知性能瓶颈**（源自实现与长期回归记录）：

- **失效冒泡的整链量测**：任一深层节点 `InvalidateMeasure` 都要沿祖先链重算，靠量测缓存与子树脏标记缓解，但祖先的聚合量测（如 Row 剩余宽度分配、Grid 轨道求解）在子树变化时仍会整链重跑；
- **协调器更新即失效量测**：参数变化走 `Update` 会使节点量测失效（同实例跳过已缓解「量测期窗口同步」这类自激），大列表靠虚拟化窗口（只物化可见附近）限制同步规模；
- **StaggeredGrid 全量重排**：增删或尺寸变化时仍是 O(n) 全量重排（10 万项约 25ms 级残留），其余虚拟化容器已用前缀和/行边界缓存做到窗口无关；
- **绘制重录粒度**：DrawList 按节点整段重录，布局抖动大的子树（长列表滚动）每帧重录窗口内全部自内容是主要 CPU 开销，靠缓存尺寸与窗口化压制；
- **快照写放大**：动画值逐帧写会使所有观察者失效（动画期间整条链重录），过渡类通道动画已旁路到合成器插值规避此项，纯 `Animatable` 驱动的绘制期动画仍受其约束；
- **视觉快照偏斜**：不同视觉的快照提交到渲染线程的时刻可以跨帧，同一时刻呈现的画面可能混着相邻两帧的各层快照——动画设计上应避免「两层都动画」的结构（Picker 双层裁剪的历史教训，见 §2.6）。

### 3.5 使用了 Avalonia 的哪些功能 / 自研了哪些

**直接使用 Avalonia 的部分**：

| 设施 | 用途 |
| --- | --- |
| 文本整形管线（`TextLayout`/`FormattedText`，Avalonia.Base） | 全部文本/富文本的断行、测量、命中偏移查询（`Core/AvaloniaTextShaper.cs`）；纯文本走轻量路径，多段样式走 TextLayout，字距/基线位移统一走 TextLayout 以保证绘制与查询同一份结果 |
| Composition 合成 API | `Compositor`、`ContainerVisual`、`CompositionCustomVisual`（绘制回调）、关键帧动画（`CompositionKeyframeAnimation`），整个像素层建在其上 |
| Skia 绘制回放 | `DrawReplay` 把 Core 的 DrawList 翻译为 Avalonia DrawingContext 调用，落到 Skia 绘制 |
| `Popup` 基础设施 | 原生弹窗窗（PopupRoot）、叠层回退、`PlacementRect` 定位面（摆放数值计算自研，见下）；桌面端浮层由此可溢出宿主窗界 |
| 窗口与屏幕 | `Screens` 工作区几何（摆放钳位界换算）、窗口失败回退、失活检测 |
| 输入原始事件 | 指针/键盘/文本输入法事件的翻译入口（`InputTranslator`、`TextBoxTextInputMethodClient`），事件语义本身自研分发 |
| 剪贴板、光标、图像 | `AvaloniaClipboard`、`AvaloniaImage` 桥接 |
| Headless 平台 | PixelTests 的真实窗口测试基座（与 Avalonia 同进程的真实合成帧像素断言） |
| FluentTheme | 仅 Gallery/Demo 的窗口 chrome（标题栏按钮等）由 Avalonia 控件构成，内容全自绘 |

**项目自研的部分**（不依赖 Avalonia 控件体系）：

| 系统 | 说明 |
| --- | --- |
| 布局引擎 | Box/Row/Column/FlexBox 按 Compose 语义（权重/Spacer/自身对齐与内容对齐分离）、Grid 按 Avalonia 轨道算法逐格移植（星形轨道、自动轨道、跨度求解与 Avalonia 一致）；量测缓存与子树脏标记 |
| 命中测试与事件分发 | 指针三段分发（Initial 观察/Main 处理）、捕获、消耗、滚轮级联、悬停合成，全部在 Node 树上自研（Avalonia 只提供原始事件） |
| 滚动系统 | 平滑滚动、惯性飞行、回弹过冲、嵌套级联结算（内层到界转外层、外层回弹单点结算）、跨轴隔离、滚动条覆盖层 |
| 虚拟化 | LazyList/LazyGrid/StaggeredGrid/Pager：锚点定位、前缀和/行边界缓存、窗口物化与声明层物化器对接 |
| 文本编辑全栈 | 纯编辑层 `EditableText`（光标/选区/ IME 组词/撤销面）、样式壳 TextBox/PasswordBox、点击链（双击选词/三击选段/按住按词按段扩展）、富文本行内模型与 Markdown 子集解析器（排版复用 Avalonia TextLayout） |
| 焦点与交互状态 | `FocusOwner`（含跨浮层窗共享、Tab 陷阱恢复）、`InteractionSource` 悬停/按下/聚焦快照 |
| 语义与自动化 | 自研语义配置模型 + `SemanticsAutomationPeer` 桥（映射到 Avalonia AutomationPeer/UIA 属性与模式） |
| 浮层系统 | 摆放计算（模式/翻面/钳位/居中对齐/自定义策略）、装饰边距口径、轻Dismiss 与焦点陷阱的会话时序、原生窗/叠层双形态呈现器 |
| 渲染记录与回放 | `DrawList` 操作流设计、节点三段绘制（自内容/子内容/覆盖层）、剪切容器与阴影槽的视觉拓扑、掩膜合成 |
| 动画核心 | `Animatable` + 规格族 + 帧钟抽象、快照观察失效、合成器关键帧绑定的接缝层（真实现/测试替身同接口） |

### 3.6 虚拟化底层原理：窗口如何算、尺寸如何估、项如何锚

虚拟化的运行时核心在 `Core/LazyList.cs` 的 `LazyListNode`（Grid/Staggered/Pager 与之同构，本节以 LazyList 为主线），窗口同步在声明层的物化器（`Declarative/Lazy*Materializer.cs`）。整条链分五步：

**1. 双模式量测（独立 / 内嵌）。** 节点量测时先判主轴是否有界（M77 双模式）：独立模式下视口轴取记忆的排列槽尺寸（`_slotViewportAxis`，排列时回填，解决「量测按估算钳视口、排列按父槽拉伸」的互斥循环），总量估算减视口得 `MaxValue`，偏移钳在合法范围内；内嵌模式下自身偏移恒 0、`MaxValue` 为 0，视口改由 `InheritedViewport` 从祖先滚动链切出的可见切片（`ProvisionalSlice` 首趟估算、排列时 `ObserveAncestors` 登记观察，切片变化即失效重测）决定，定位请求保留为待决项锚、在排列闭包里委托最近的真实滚动器执行 `BringIntoView`。

**2. 窗口计算（物化范围）。** `ComputeDesiredRange` 对标 Compose `measureLazyList` 的产出：用 Fenwick 前缀和二分找首个可见项（旧实现从 0 线性扫描、深滚动主导成本），自锚点向前逐项累计填满视口，再前后扩 `BeyondBoundsItemCount`，最后叠加运动方向的 ahead 缓存窗口——其像素量取可见项平均尺寸、钳制在视口的 10%~50%（Compose `DynamicLazyLayoutCacheWindow` 默认口径），反方向 behind 默认 0、不提供配置。窗口外的项不生成元素、不建节点。

**3. 多趟收敛模拟子组合（subcompose）。** Compose 的逐项同步量测异步预取在本项目里用「同步窗口 → 量真实尺寸 → 回写尺寸缓存 → 以真实尺寸重算窗口」的命令式整窗同步多趟收敛模拟：每趟按当前知识定窗口，物化器（`ILazyListMaterializer.SyncWindow`）把该窗口的项元素同步进内容节点（按绝对索引对位，或经 `KeySelector` 写进元素 Key 按键复用；物化器按索引缓存元素实例、协调器只在窗口同步路径对同实例跳过重复 `Update`），量得真实尺寸后修正总量与偏移，再精炼待决项锚；窗口不变即收敛，最后一次再同步并复量，保证交出内容与窗口一致。

**4. 尺寸缓存与前缀和（估算的账本）。** 每项沿滚动轴的实测尺寸进 `SizeCache`（字典 + 总量累加 `_cachedSizeSum`，保证总量/均值 O(1) 取用；此前每次量测全表 O(n) 扫描、10 万项单次约 19ms）。未实测项用已测均值估算（无一项时落到默认估算 48px）。任意项起点用 Fenwick 树（尺寸和 + 已缓存计数双树）O(log n) 前缀查询，扩容整表重建；项数变化时整表清空（索引语义失效）。LazyGrid 在此之上按泳道打包求行高：只扫已缓存项分组求行内最大值（行内有未测项时与均值取 max），行起点二分查找定位给定索引的行，趟成本 O(cached + rows) 而非 O(count)。

**5. 像素偏移模型与待决项锚。** Compose 的状态是「首可见项 + 项内偏移」的项锚，本项目状态仍是像素偏移（与普通滚动容器/滚动条共享同一行为），定位 API 在测量前调用时只记待决项锚 `(索引, 附加像素 | 对齐方式)`，由列表节点在下一次无动画测量开始时按当次视口与尺寸知识解析像素、测量循环内再以实测尺寸精炼一轮，播完清除；用户拖动/外部 `ScrollTo` 经 `OnExternalScrollJump` 取消待决锚，不会被旧请求吸回去。无界全量（内嵌误入无界量测）则直接物化全量并在排列期以切片重新收敛。

与滚动系统的关系：虚拟化节点与普通滚动容器共用同一套 `ScrollBehavior`（拖动追踪、滚轮、惯性飞行、回弹、级联结算、跨轴隔离），虚拟化只是叠加在滚动轴之上的「内容从哪来」一层——偏移怎么动和窗口里有什么是正交的，因此滚动条、嵌套滚动、键盘焦点滚动都无需为虚拟化特判。残留成本见 §3.4（StaggeredGrid 全量重排）。

### 3.7 Modifier 底层原理：同步、量测、绘制、命中、组合如何消费一条链

Modifier 的运行时机制横跨 Node 层与 Composition Visual 层（对应 §3.2/§3.3），API 面（怎么写、常用段清单、用写规范）见 §2.4。本节讲同一条链在运行时如何被同步与四个阶段消费。

**两半构成**

| 半边 | 类型 | 性质 |
| --- | --- | --- |
| 描述符 | `Modifier`（`Core/Modifiers.cs`）：`Empty` 空链经 `Then` 串成最外→最内链；每段多为 `ModifierNodeElement<TNode>` 子类（`PaddingElement`、`BackgroundElement`、`ClickableElement`…，声明侧的 fluent 工厂在 `Declarative/ElementFluentExtensions.cs`，如 `.Padding()`、`.Background()`、`.Clip()`、`.VisualProperties()`） | 不可变、纯参数、按值相等；带委托的段标 `HasDelegates` |
| 运行时节点 | `ModifierNode` 及其家族：`LayoutModifierNode`（量测/排列）、`DrawModifierNode`（绘制）、`PointerInputModifierNode`（指针，`Core/Input.cs`）、`SemanticsModifierNode`（语义配置）、`FocusModifierNode`（焦点链） | 可变、有生命周期（`OnAttach`/`OnDetach`/`Reset`）；跟随宿主 Node 挂摘 |

**时序：同步之后，同一条链在五个阶段被消费**（声明期建链见 §2.4）。

1. **同步期（协调器 → Node 层）**：每趟同步某元素时，`NodeFactory` 调 `ModifierChain.Set(element.Modifier)`（`Core/Modifiers.cs` 的 `Set`）：摊平描述符后按「位置 + 运行时类型」复用旧节点并 `Update` 新参数（描述符相等且无委托则整段不动；带委托的相等也要刷新闭包字段；预置实例型如 `Focusable` 则换实例而非复用，避免状态串扰），类型变化才新建，消失的段走 `Detach` 收尾；链有实质变化才 `InvalidateMeasure`。基础设施节点走「钉住」入口（`AddPinned`，如滚动容器的裁剪/拖动节点、`PopupNode` 的指针/键盘处理器、集合语义节点）：不参与描述符比对、相对顺序恒定、始终在链首。
2. **量测/排列期（Node 层）**：`LayoutModifierNode.Measure` 包裹内层内容——`Node.MeasureWithLayoutModifiers` 让最外层布局修饰先拿约束、把收窄后的约束传给内层，内层量完再由外层改结果尺寸并决定内层摆放偏移（各层的 `ContentOffset`/已排列内容尺寸由 coordinator 链记录）。`Padding` 缩约束并加回内边距、`Size` 定死尺寸、`FillMax` 顶满可用空间、`MinSize`/`MaxSize` 钳制，都在这一阶段生效；排列期链上的对齐段决定子项在槽内的落点。
3. **绘制期（Node 层）**：`ModifierChain.Draw` 自内向外把每段包成 `next` 闭包链（`Scope → Modifier₁ → Modifier₂ → … → 节点自内容`）；布局修饰在绘制期额外把 `DrawScope` 的空间推进到内容区，于是排在 Padding 前的背景画全幅、排在后的只画内容区——「顺序即语义」在绘制期兑现。动画裁剪类修饰（如 ComboBox 的 `SplitClip`、选择器的 `AnimatedClip`）也在这一阶段读进度并刷新自身 `Clip.Insets`。
4. **命中期（Node 层）**：指针事件不走绘制链，而是由 `PointerInputEventProcessor` 沿节点链收集 `PointerInputModifierNode` 按 Initial→Main 分发；裁剪检查同样读链上的 `Clip`（窗外内容点不到）。每事件按当前链现收集，不缓存。
5. **组合期（Composition Visual 层）**：`CompositionNodeVisual.UpdateVisual` 每趟读链——`FindAll<Clip>()` 为该节点的子视觉建嵌套裁剪容器（`SyncClips`，子视觉裁剪的唯一通道，见 §3.3）；`VisualProperties` 通道值与 `Transition` 节点被翻译为合成器动画（见 §2.6）。注意这一层只认 `Clip` 类型的节点：单独的 `PushClipOp` 只能裁自身绘制，裁不到子视觉内容。

## 4. 目录速览

```
src/
  Reactor/            框架本体（net11.0）
    Core/             Node 运行时树、布局、命中、滚动、虚拟化、文本、选择器、动画核心
    Declarative/      Element 描述层、协调器、重组器、Hooks、内置控件的 [Composable] 实现
    Rendering/        Avalonia 宿主：CompositionRoot、视觉同步、绘制回放、输入翻译、浮层呈现器
  Reactor.Generator/  源生成器（[Composable] → Element 类型）与 Hooks 分析器
  Reactor.Testing/    测试基座（假渲染器/时钟/整形替身）
demo/
  Reactor.Gallery/    控件展示应用（50+ 样例页）
tests/
  Reactor.Core.Tests / Reactor.Declarative.Tests / Reactor.Rendering.Avalonia.Tests / Reactor.Rendering.Avalonia.PixelTests
```

