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
  ReactorRoot / LayerHost    Avalonia 适配层
        │
        ▼
  CompositionVisual → 屏幕
```

- **上半部分**：`Component`、`Element`、`RenderContext`、`Reconciler`、`ChildReconciler`、`NodeFactory`、`Commit`、`RenderScheduler`。
- **下半部分**：`Node`、`NodeList`、`ModifierNode`、`LayoutBehavior`、`DrawList`、`HitTester`、`PointerRouter`、`FrameClock`、`SemanticsTree`。
- **缝**：`NodeMutator`。协调器只通过它改 `Node` 树；它以下不再认识 `Element`。
- **Avalonia 只出现在 `Reactor.Rendering.Avalonia`**：`ReactorRoot`、`LayerHost`、`DrawReplay`、`AvaloniaTextShaper`。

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
- [ ] 加边界测试：`Reactor.Core` 的引用里没有 Avalonia
- [x] `dotnet build` 通过

### M1 `Reactor.Core`：Node 与运行时

#### 1.1 几何与约束

- [ ] `Point` / `Size` / `Rect` / `Thickness` / `CornerRadius` / `Color`
- [ ] `Constraints`：`Loose` / `Tight` / `Constrain` / `Deflate`
- [ ] 几何单元测试

#### 1.2 Node 树

- [ ] `Node`：父子、尺寸、位置、可见性、透明度、`ZIndex`、命中开关
- [ ] `NodeList`：`Add` / `Insert` / `Remove` / `Move` / `IndexOf`
- [ ] `Node.Measure` / `Place` / `Draw` / `HitTest` 四个入口
- [ ] 脏标记：`InvalidateMeasure` / `InvalidateArrange` / `InvalidateDraw`
- [ ] `PaintOrder`：`ZIndex` 升序，同 z 保持文档顺序

#### 1.3 布局

- [ ] `LayoutBehavior` 接口
- [ ] `ColumnLayout`
- [ ] `RowLayout`
- [ ] `BoxLayout`
- [ ] `Padding`（布局包装器）
- [ ] `MeasureScope` / `PlacementScope`
- [ ] 布局单元测试：尺寸、间距、内边距、嵌套

#### 1.4 Modifier

- [ ] `ModifierNode`
- [ ] `ModifierChain`：顺序即语义
- [ ] `Background`
- [ ] `Border`
- [ ] `Clip`
- [ ] `Clickable` + `IClickable`
- [ ] `Focusable`（先做标记，不做键盘）
- [ ] `Semantics`（先存数据，不接 UIA）
- [ ] `GraphicsLayer`（先做标记，不做合成）
- [ ] modifier 单元测试

#### 1.5 绘制

- [ ] `DrawList`
- [ ] 7 个绘制原语：`FillRoundedRect` / `StrokeRoundedRect` / `DrawText` / `DrawImage` / `DrawPath` / `PushClip` / `PushTransform`
- [ ] `Pop` 配对栈操作
- [ ] `DrawScope`
- [ ] `DrawTextOp` 持有 `ITextLayout`，不持有字形
- [ ] 绘制测试：op 数量、顺序、push/pop 平衡

#### 1.6 文本

- [ ] `TextStyle`
- [ ] `ITextLayout`
- [ ] `ITextShaper`
- [ ] `TextNode`：按文本/样式/最大宽度缓存 layout
- [ ] 测试用 `FixedTextShaper` mock

#### 1.7 命中与输入

- [ ] `HitTester` + `IHitTester` 接口
- [ ] 逆绘制序命中
- [ ] 处理 `Clip`、`HitTestVisible`、`ZIndex`
- [ ] `PointerRouter`：hover / press / capture / click
- [ ] `PointerRouter` 依赖 `IHitTester`，测试中 mock
- [ ] 命中/输入单元测试

### M2 `Reactor.Declarative`：协调层

- [ ] `Element`
- [ ] `ElementKey`
- [ ] `Component`
- [ ] `Component<TProps>`
- [ ] `RenderContext` + `HookSlot`
- [ ] `UseState`
- [ ] `UseEffect`
- [ ] `UseMemo`
- [ ] `NodeFactory`
- [ ] `NodeMutator`
- [ ] `Reconciler`
- [ ] `ChildReconciler`
- [ ] `Commit`
- [ ] `ReactorHost`
- [ ] `RenderScheduler`
- [ ] 协调层单元测试：创建、更新、删除、移动、Key 复用

### M3 `Reactor.Rendering.Avalonia`：Avalonia 后端

- [ ] 引用 `Avalonia` 12.2.1（不引用源码工程）
- [ ] `AvaloniaTextShaper` + `AvaloniaTextLayout`
- [ ] `DrawReplay`
- [ ] `LayerHost`
- [ ] `ReactorRoot`
- [ ] `InputTranslator`
- [ ] `CompositionPresenter`
- [ ] `RasterCacheBinder`（`LayerCachePolicy.Bitmap` → `Visual.CacheMode = new BitmapCache()`）
- [ ] 冒烟测试：渲染一张 DrawList 到 `RenderTargetBitmap`

### M4 演示与验收

- [ ] 把 `demo/Proto.*` 迁移到新项目
- [ ] `--selftest`
- [ ] `--screenshot`
- [ ] `--layerlab`
- [ ] `--textbench`
- [ ] 记录性能数据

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
