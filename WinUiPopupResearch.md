# WinUI 弹出层研究笔记（ComboBox / MenuFlyout）

> 目的：WinUI 弹出行为细节的落盘记录（免每次回读 microsoft-ui-xaml 源码）。
> 源码根：`microsoft-ui-xaml/`（WinUI3）。记录于 2026-12-10。

## ComboBox（非可编辑）：选中项原地展开

源码：`dxaml/xcp/dxaml/lib/ComboBox_Partial.cpp`
（`GetNonPannablePopupLayout` 约 :4768；`ArrangePopup` 约 :5370；打开逻辑约 :1655-1700）

- **对齐核心**：选中项（centerItem）落在关闭态面板中心：
  `layoutLocationAbove = cbY + cbHeight/2 − itemHeight/2 − popupContentMargin.Top`（:4805）。
  即展开瞬间用户看到选中行正压在原 ComboBox 框体位置，列表向上下“长”出去。
- **试放算法**（非触摸/非 pannable 路径）：
  1. 以选中项为锚，先往上逐个试放（`upperLimit` 与每侧上限 `m_MaxNumberOfItemsThatCanBeShownOnOneSide`）；
  2. 再往下放（总量上限 `m_MaxNumberOfItemsThatCanBeShown`）；
  3. 还有剩余项时继续回填另一侧，直到放不下/达上限；
  4. 全程钳进窗口高度（含底部溢出时向上补偿的分支，:4819）；
  5. 输出 `offset = 首个可见项索引`，列表据此滚动使中心项落位；
  6. 无选中/越界时中心项回落到第 0 项（:4789）。
- **触摸 pannable 路径**：触摸打开且非编辑形态时走 CarouselPanel 可拖拽画廊布局
  （`GetPannablePopupLayout` :4977、`m_bShouldCarousel` :1676），桌面可暂缺。
- **焦点**：打开后强制给选中项焦点（无选中给首项），保证键盘/读屏可用（:1719 起）。

### 打开/关闭动画

- 列表本体：`SplitOpenThemeAnimation` / `SplitCloseThemeAnimation`（模板 DropDownStates，
  `dxaml/xcp/dxaml/themes/generic.xaml:9047`），参数 `OffsetFromCenter`（TemplateSettings.DropDownOffset）
  与 `OpenedLength`（DropDownOpenedHeight）：从选中行位置向上下裂开展开，关闭反向收拢。
- 遮罩层（点击外部的 Canvas）：`OverlayOpeningAnimation` 0→1 淡入
  （`controls/dev/ComboBox/ComboBox_themeresources.xaml:395`，ControlNormalAnimationDuration +
  ControlFastOutSlowInKeySpline）；关闭淡出走 ControlFastAnimationDuration。

## 可编辑 ComboBox：贴边下落、放不下翻上

源码：`GetEditableComboBoxPopupLayout`（`ComboBox_Partial.cpp:4914`）

- 列表**贴文本框下沿往下放**（不压文本框）：`popupY = cbY + cbHeight + candidateWindowBounds.Height`，
  高度 = 顶部/底部 margin + 最多 `m_MaxNumberOfItemsThatCanBeShown` 项高之和（:4941）。
- **翻上条件**：下方整表放不下**且**上方放得下（`cbY − popupMaxHeight >= 0`）→ 整体移到文本框上方
  （`m_openedUp = true`，:4964）；放不下又翻不了则保持下方（靠后续通用钳位处理）。
- 与非编辑版的关键差异：不对齐到面板中心、不做选中行试放，选中项只是普通列表项。

## ContextMenu（MenuFlyout）

源码：`dxaml/xcp/dxaml/lib/FlyoutBase_partial.cpp`（放置模式定义与换算）、
`MenuFlyoutPresenter_Partial.cpp`、`PopupThemeTransition_Partial.h`

- 放置模式 `FlyoutPlacementMode`：Full / Top / Bottom / Left / Right 及 TopEdgeAlignedLeft/Right、
  BottomEdgeAlignedLeft/Right、LeftEdgeAlignedTop/Bottom、RightEdgeAlignedTop/Bottom。
  菜单默认 Top（右键点位锚定：目标为点击点，菜单向下方展开）。
- 空间不足按模式的回退链翻面（major placement 切换），并钳进窗口；偏移量独立于模式（HorizontalOffset/VerticalOffset）。
- 打开动画 `PopupThemeAnimation`：淡入 + 自锚边轻微缩放/位移（FlyoutPresenter 模板承载）。

## 我们现在的实现与差距

现状：下拉由协调器合成「锚点 + PopupElement 面板」（`Reconciler.cs` DropdownChildren），
呈现层用 Avalonia Popup 的 AnchorAndGravity + 锚矩形定位（`AvaloniaPopupPresenter.cs:67`），
摆放只有五角枚举（`Popup.cs` PopupPlacement），无打开动画。

差距（按补齐顺序）：

1. 非编辑 ComboBox 无选中项对齐（第一项从锚点左上往下排）、无每侧/总数上限与边缘回填；
2. 无 SplitOpen 风格打开动画（现有进出场预设可复用 Fade，但“从选中行裂开”需自定义）；
3. 可编辑版无贴边下落/翻上自有逻辑（依赖 Avalonia gravity 近似，锚点语义不同）；
4. 无右键点锚的 ContextMenu 组件；无 FlyoutPlacementMode 全套模式与翻转链；
5. 触摸 pannable carousel 路径未实现（桌面优先，暂缺）。
