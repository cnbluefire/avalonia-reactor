using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

/// <summary>
/// 浮层放置模式（对应 WinUI 的 <c>FlyoutPlacementMode</c>）：主轴决定浮层在目标的哪一侧，
/// 次轴对齐按变体；主侧放不下且对侧放得下时翻面，最后钳进宿主范围。
/// </summary>
public enum FlyoutPlacementMode
{
    /// <summary>目标下方，左边缘与目标左边缘对齐（WinUI Top）。</summary>
    Top,

    /// <summary>目标上方，左边缘与目标左边缘对齐（WinUI Bottom）。</summary>
    Bottom,

    /// <summary>目标右侧，上边缘与目标上边缘对齐（WinUI Left）。</summary>
    Left,

    /// <summary>目标左侧，上边缘与目标上边缘对齐（WinUI Right）。</summary>
    Right,

    /// <summary>目标下方，右边缘与目标右边缘对齐。</summary>
    TopEdgeAlignedRight,

    /// <summary>目标上方，右边缘与目标右边缘对齐。</summary>
    BottomEdgeAlignedRight,

    /// <summary>目标右侧，下边缘与目标下边缘对齐。</summary>
    LeftEdgeAlignedBottom,

    /// <summary>目标左侧，下边缘与目标下边缘对齐。</summary>
    RightEdgeAlignedBottom,

    /// <summary>宿主中心（对话框）。</summary>
    Center,
}

/// <summary>浮层公共动画规格（与具体内容无关的 PopupThemeTransition 口径）。</summary>
public static class PopupAnimations
{
    /// <summary>
    /// 入场滑动过渡规格（WinUI PopupThemeTransition：250ms + ControlFastOutSlowInKeySpline）。
    /// 共享同一实例（描述符相等按引用，保逐趟复用同一动画）。
    /// </summary>
    public static readonly TweenSpec<float> EntranceSlideSpec =
        new(250, 0, EasingFunctions.WinUiFastOutSlowIn);
}

/// <summary>
/// 浮层呈现接缝：把浮层内容根放到独立顶层呈现（桌面平台为单独弹窗窗，
/// 单窗口平台回退为窗口内叠层），由渲染层实现，Core 只通过此接口同步开闭。
/// 同步入参是锚点节点上的 <see cref="PopupAnchorModifierNode"/>：锚矩形取自其宿主节点、内容取自其内容根。
/// 时序契约（测试替身须一致复刻）：显示前同步量测内容根；开窗延后到布局帧之后（投递执行）；
/// 内容失效触发合并跟随同步并按策略重算位置；关闭两阶段——只翻声明态、退场播完才真关并触发 OnClosed 一次；
/// 摆放冻结值由呈现器按打开会话持有（关窗复位）。
/// </summary>
internal interface IPopupPresenter
{
    /// <summary>同步浮层到呈现层：有内容时确保显示并刷新锚点位置，无内容时隐藏。</summary>
    void SyncPopup(PopupAnchorModifierNode anchor);

    /// <summary>浮层节点离开树时调用：隐藏并释放对应呈现对象。</summary>
    void ClosePopup(PopupAnchorModifierNode anchor);

    /// <summary>
    /// 外点关闭（宿主根转发/窗失活时调用）：对最上层打开中且允许轻Dismiss 的浮层发请求关闭
    ///（只翻声明状态，退场与真关由后续同步收尾）。返回是否命中（命中时宿主吞掉此次输入）。
    /// <paramref name="hostPosition"/> 为宿主根坐标下的按下/滚轮点（无点=失活等无位置来源）：
    /// 点落在最上层浮层锚点本体上时不算外点（如点回 AutoSuggestBox 文本框继续输入），直接返回未命中。
    /// </summary>
    bool RequestDismissFromOutside(Point? hostPosition = null);

    /// <summary>
    /// 请求关闭链上最深的已开合格浮层（焦点不在浮层内时的 Escape 兜底）：合格 = 自身轻Dismiss 开启，
    /// 或其归属链上任一祖先浮层开启。按归属链深度取最深者，只翻其声明态。返回是否命中。
    /// </summary>
    bool RequestDismissDeepest();

    /// <summary>当前是否有焦点陷阱型浮层打开（供宿主根拦截输入）。</summary>
    bool HasModalPopup { get; }

    /// <summary>
    /// 当前是否有轻Dismiss 浮层打开（IsLightDismissEnabled 开启的浮层，如右键菜单/下拉菜单）：
    /// 供宿主根抑制底层悬停——WinUI 语义下轻Dismiss 开启时浮层阻断其他所有元素的交互
    ///（按下被吞、悬停不合成），关闭时其他元素正常处理事件（普通交互浮层多半轻Dismiss 关，不抑制）。
    /// </summary>
    bool HasHoverSuppressingPopup { get; }
}

/// <summary>
/// 自定义放置策略的输入（已量测口径）：锚矩形、内容期望尺寸（量测后）、钳制界与偏好模式，全部在宿主坐标系；
/// 策略返回内容左上角，系统不钳制、不二次修正（自定义者自负边界）。
/// </summary>
public sealed record PopupPlacementContext(
    Rect AnchorRect,
    Size DesiredSize,
    Rect Bounds,
    FlyoutPlacementMode Mode,
    double OffsetX,
    double OffsetY);

/// <summary>自定义放置策略：给定已量测尺寸与锚/界信息，返回内容左上角（同一坐标系）。</summary>
public delegate Point PopupPlacementStrategy(PopupPlacementContext context);

/// <summary>
/// 弹窗默认按钮目标（声明层从按钮组件现取样：焦点目标 + 激活入口 + 当前启用态）。
/// 取代旧的按钮句柄对象——按钮的全部状态都在组件里，这里只带陷阱逻辑需要的三件东西。
/// </summary>
internal sealed record PopupDefaultButton(Focusable Focusable, Action Activate, bool Enabled);

/// <summary>
/// 浮层配对状态（对应 Compose 的 Popup 定位参数全集）：锚点 modifier 节点与内容根各持一份
/// 引用指向同一状态对象，声明层更新时一次写满，摆放与量测读同一份值，不存在双写漂移。
/// 装饰与阴影不在状态里——内容自带（量测尺寸即含装饰空间），定位按量测尺寸。
/// </summary>
internal sealed class PopupState
{
    /// <summary>放置模式（默认 Top：目标下方、左边缘对齐；自定义策略非空时被策略接管，仅作上下文参考）。</summary>
    public FlyoutPlacementMode PlacementMode { get; set; } = FlyoutPlacementMode.Top;

    /// <summary>自定义放置策略（可空）：非空时摆放完全由它决定（返回内容左上角，系统不钳制）。</summary>
    public PopupPlacementStrategy? PlacementStrategy { get; set; }

    /// <summary>摆放偏移（像素，附加在模式计算位置上；自定义策略时经上下文传入、由策略决定是否采用）。</summary>
    public double OffsetX { get; set; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY { get; set; }

    /// <summary>居中项索引（ComboBox 非编辑形态的原地展开对齐，-1 关闭）。</summary>
    public int CenterItemIndex { get; set; } = -1;

    /// <summary>内容最大高度（像素；无上限为正无穷；口径为排除装饰的面板高度）。</summary>
    public double MaxPopupHeight { get; set; } = double.PositiveInfinity;

    /// <summary>
    /// 装饰边距（默认零）：内容自带装饰（如阴影空间）时声明四边厚度——定位与策略只按排除装饰的尺寸/位置计算，
    /// 呈现器在最后一步把窗口原点回退左上边距。本状态不负责绘制（装饰层归内容）。
    /// </summary>
    public Thickness DecorationInsets { get; set; } = Thickness.Zero;

    /// <summary>点（弹窗根坐标）是否落在排除装饰边距的内容矩形内：窗界内但在此矩形外的环带为
    /// 纯阴影外距（视觉溢出、不参与命中），窗口化呈现时该环带的按下按外点处理（请求关闭）。</summary>
    internal bool ContainsContentPoint(Rect bounds, Point point)
    {
        var insets = DecorationInsets;
        return point.X >= bounds.X + insets.Left &&
               point.Y >= bounds.Y + insets.Top &&
               point.X < bounds.Right - insets.Right &&
               point.Y < bounds.Bottom - insets.Bottom;
    }

    /// <summary>
    /// 轻触关闭（对齐 WinUI <c>IsLightDismissEnabled</c>，默认开）：同时管点内容外与 Escape——关时两者都请求关闭，
    /// 开（不自动关闭）时两者都不关，只能编程式翻转打开状态。
    /// </summary>
    public bool IsLightDismissEnabled { get; set; } = true;

    /// <summary>请求关闭回调（外点/Escape 时调用，通常由声明层翻转打开状态）。</summary>
    public Action? OnDismissRequest { get; set; }

    /// <summary>
    /// 关闭完成回调（退场动画播完、呈现层真正关窗后触发一次）：与请求关闭成对——
    /// 请求关闭只翻打开状态，控件真正的收尾逻辑（展开态权威同步等）在此处理。
    /// </summary>
    public Action? OnClosed { get; set; }

    /// <summary>
    /// 会话硬终止位（双通道关闭之二）：窗口被外部关闭 / 锚点离树 / 所在树消亡 / 父窗级联终止时
    /// 由呈现器置位——此后内容同步跳过退场直接硬拆除（效应同趟清扫），呈现器拒绝再开本站会话；
    /// 声明层在真实重开同步（协调器见到打开态描述符）时清零。内部关闭（声明翻转→退场播完）
    /// 不置此位，配对直接复用下一会话。
    /// </summary>
    internal bool HardClosed { get; set; }

    /// <summary>
    /// 父级归属（呈现器同步时登记）：宿主链顶为某弹窗树根时，其配对锚点即父级。
    /// 关窗级联按此归属扫状态表找后代——不依赖关窗时的树形（声明层可能已先把内容摘空，
    /// 子树遍历届时找不着任何锚点）。只在链顶确为弹窗树根时刷新，脱离子树不清空旧归属。
    /// </summary>
    internal PopupAnchorModifierNode? OwnerAnchor { get; set; }

    /// <summary>
    /// 内容宽跟随锚宽（级联子菜单与父菜单同宽）：量测内容时按锚节点已量测宽作最小宽
    ///（含装饰边距），内容更窄时由行拉伸撑满、更宽时按内容（见 PopupNode 量测端）。
    /// </summary>
    public bool MatchAnchorWidth { get; set; }

    /// <summary>
    /// 内容宽恒等于锚宽（AutoSuggestBox 建议容器，WinUI 原生代码 put_Width(ActualWidth)）：
    /// 量测仍取固有尺寸（长项按面板宽排列裁剪、不折行），摆放尺寸宽钳到锚宽 + 装饰边距。
    /// </summary>
    public bool AnchorWidthExact { get; set; }

    /// <summary>
    /// 强制应用内叠层弹窗（不建独立平台窗、不触发窗体激活/失活夺焦）。
    /// AutoSuggestBox 用：建议下拉须保留文本框焦点与输入连续性，独立窗激活会夺焦、
    /// 点回文本框又触发失活关闭。摆放钳制界改宿主窗口界（同叠层回退口径）。
    /// </summary>
    public bool UseOverlayLayer { get; set; }

    /// <summary>焦点陷阱（对话框语义；默认关）：打开聚焦首项、Tab 内循环、关闭恢复原焦点。</summary>
    public bool FocusTrapping { get; set; }

    /// <summary>默认按钮（对话框语义；可空）：陷阱开启且焦点位于浮层内时 Enter 优先触发。</summary>
    public PopupDefaultButton? DefaultButton { get; set; }

    /// <summary>弹窗树首次量测回调（打开沿聚焦首项用，触发一次后由内容根清除）。</summary>
    public Action? OnFirstPopupMeasure { get; set; }

    /// <summary>
    /// 打开沿聚焦居中项（内部开关，不出现在公开描述符面）：由仅 ComboBox 使用的内部桥接修饰器置位；
    /// 打开沿在 <see cref="PopupAnchorModifierNode.IsOpen"/> setter 武装 <see cref="FocusCenterArmed"/>，
    /// 内容根量测后按当时 <see cref="CenterItemIndex"/>（描述符已写完）落焦并解除武装
    ///（与居中滚的武装/消费同构；不能在 setter 里直读 CenterItemIndex——描述符先写 IsOpen 后写中心项）。
    /// </summary>
    internal bool FocusCenterItemOnOpen { get; set; }

    /// <summary>打开居中焦武装位（内部）：打开沿置位、落焦成功或关闭沿清除。</summary>
    internal bool FocusCenterArmed { get; set; }

    /// <summary>
    /// 待落焦的数据索引（内部；打开居中焦、虚拟化面板方向键跨窗、组件层打字跳转共用）：
    /// 内容根每次量测后尝试落焦，物化到该项即聚焦并清除；关闭沿（IsOpen 真→假）清除。
    /// </summary>
    internal int? PendingFocusIndex { get; set; }

    /// <summary>最近一次由虚拟化面板内部导航落焦的数据索引（内部；组件层打字跳转寻址用）。</summary>
    internal int? LastFocusedItemIndex { get; set; }

    /// <summary>
    /// 点锚点（父节点本地坐标，右键菜单的点击点）：非空时优先于节点锚点，锚矩形为该点零尺寸。
    /// </summary>
    public Point? AnchorPointLocal { get; set; }

    /// <summary>锚回落父级（糖形态 <c>PopupContainer</c> 用）：锚矩形取宿主节点的父节点而非自身。</summary>
    public bool AnchorToParent { get; set; }

    /// <summary>
    /// 入场滑动（WinUI PopupThemeTransition 口径）：内容与装饰直接显示、相对最终位置偏移后滑入到位
    ///（偏移量与时长由呈现器按 WinUI 参数执行）。默认关；关闭动画与此无关（无离场动画则直接消失）。
    /// </summary>
    public bool EntranceSlide { get; set; }

    /// <summary>
    /// 跨树焦点捕获桥：内容根不在宿主父链上，打开沿的「此前焦点」不在其树内——
    /// 渲染层建弹窗根时接线到宿主的焦点所有者；未接线（独立单测）时回落本树搜索。
    /// </summary>
    public Func<Focusable?>? CaptureExternalFocus { get; set; }
}

/// <summary>
/// 浮层锚点修饰符节点：挂在任意锚点节点上，持有配对状态与独立的内容根（弹窗树根）。
/// 内容 Element 由声明层描述符携带、协调器同步进内容根；本节点只承载状态与配对，
/// 不参与量测/绘制/命中（锚点节点的自身行为不变）。
/// </summary>
public sealed class PopupAnchorModifierNode : ModifierNode
{
    /// <summary>与内容根共享的浮层状态。</summary>
    internal PopupState State { get; } = new();

    /// <summary>弹窗树根（独立于宿主树，至多一个内容子节点）。</summary>
    internal PopupNode ContentRoot { get; }

    private bool _isOpen;

    /// <summary>
    /// 声明层当前打开态（描述符更新时写入；关闭时内容根子层被协调器摘空）。
    /// 假→真边即展开沿：统一在此武装打开沿居中滚（声明描述符与糖形态两条写入路径都汇聚于此）。
    /// </summary>
    internal bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (!_isOpen && value)
            {
                // 打开居中焦武装（目标在消费时读当前 CenterItemIndex，见 FocusCenterItemOnOpen 注释）。
                if (State.FocusCenterItemOnOpen)
                    State.FocusCenterArmed = true;
            }
            else if (_isOpen && !value)
            {
                State.FocusCenterArmed = false;
                State.PendingFocusIndex = null;
            }

            _isOpen = value;
        }
    }

    public PopupAnchorModifierNode()
    {
        ContentRoot = new PopupNode(State);
        ContentRoot.AnchorModifier = this;
    }

    /// <summary>脱离宿主时的会话收尾钩子（呈现器在会话创建时登记、硬终止时摘除）：
    /// 锚点修饰器被摘下而宿主节点仍存活时（描述符条件移除），无人再 SyncPopup，窗口会成孤儿常驻——
    /// 摘除本身即收尾信号，与节点离树（Prune 关窗）互补。</summary>
    internal Action<PopupAnchorModifierNode>? DetachedFromHost { get; set; }

    protected override void OnDetach()
    {
        // 有呈现会话则经钩子硬终止（关窗+硬拆除内容+级联后代）；无会话但有内容时直接硬拆除内容收口。
        if (DetachedFromHost is { } hook)
            hook(this);
        else if (HasContent)
            ForceTeardownContent?.Invoke();
    }

    /// <summary>当前是否有内容（打开态，含离场保留期间）。</summary>
    internal bool HasContent => ContentRoot.Children.Count > 0;

    /// <summary>
    /// 锚点宿主链的顶端节点（宿主未挂载时 null）：主树的根、某弹窗树根（内容根），
    /// 或脱离子树残留的根。呈现器在同步时据此登记父级归属（见 PopupState.OwnerAnchor）。
    /// </summary>
    internal Node? HostTreeTop()
    {
        var node = Host;
        if (node is null)
            return null;

        while (node.Parent is { } parent)
            node = parent;

        return node;
    }

    /// <summary>
    /// 声明层注册的内容硬拆除回调（协调器在每趟锚点同步时登记）：外部终止（窗被外部关闭/
    /// 锚点离树/所在树消亡）时由呈现器调用，立即摘除内容子树并清扫组件效应，不走退场保留——
    /// 树已死、无后续更新，和平退场永远走不完，效应生命周期只能在此收口。
    /// </summary>
    internal Action? ForceTeardownContent { get; set; }

    /// <summary>最近一次内容同步用的弹窗身份（硬拆除独立协调时复用同一身份段定位内容根子层）。</summary>
    internal NodeIdentity? PopupIdentity { get; set; }

    /// <summary>内容子树任意深度是否还有节点在退场保留（关窗须等其播完：全部播完才真正关窗）。</summary>
    internal bool HasExitingDescendant => ContentRoot.HasExitingDescendant;

    /// <summary>
    /// 锚矩形（宿主根坐标）：优先点锚（父节点结果坐标 + 点击点，零尺寸），
    /// 其次锚回落父级（糖形态），最后锚点节点自身矩形。
    /// </summary>
    internal Rect ResolveAnchorBounds()
    {
        var host = Host;
        if (State.AnchorPointLocal is { } point)
        {
            var parentPosition = host?.Parent?.Position ?? host?.Position ?? Point.Zero;
            return new Rect(parentPosition.X + point.X, parentPosition.Y + point.Y, 0, 0);
        }

        if (State.AnchorToParent && host?.Parent is { } parent)
            return parent.Bounds;

        return (host ?? ContentRoot).Bounds;
    }

    /// <summary>锚矩形是否与摆放界有交集（零面积点锚落在界内/贴边算可见）：锚完全出界（滚出视口/
    /// 移出窗界）时浮层失去依附，应关闭本级——两呈现器 SyncPopup 共用此判据。</summary>
    internal static bool AnchorIntersects(Rect anchor, Rect bounds) =>
        !(anchor.Right < bounds.Left || anchor.Left > bounds.Right ||
          anchor.Bottom < bounds.Top || anchor.Top > bounds.Bottom);

    /// <summary>锚是否已完全离开宿主窗界（画布尺寸）：未排列锚（建树期零界）与无画布信息不判出界，
    /// 避免开窗同步在排列前误关（对话框锚即宿主根、摆放界又可为屏幕工作区，与窗界不是同一矩形）。</summary>
    internal bool IsAnchorOutsideWindow()
    {
        var host = Host;
        if (host is null || !host.IsPlaced)
            return false;

        var viewport = host.TreeViewportPeek();
        if (!double.IsFinite(viewport.Width) || viewport.Width <= 0 ||
            !double.IsFinite(viewport.Height) || viewport.Height <= 0)
            return false;

        return !AnchorIntersects(ResolveAnchorBounds(), new Rect(0, 0, viewport.Width, viewport.Height));
    }

    /// <summary>统一摆放计算（转发内容根，状态共享）。</summary>
    internal Rect ComputePlacement(Rect anchor, Rect hostRect, Size contentSize, IReadOnlyList<double>? itemHeights, double scrollOffset = 0, double? frozenItemCenterY = null) =>
        ContentRoot.ComputePlacement(anchor, hostRect, contentSize, itemHeights, scrollOffset, frozenItemCenterY);
}

/// <summary>
/// 浮层内容根节点（对应 Compose 的 <c>Popup</c> 在本框架的适配形态）：独立弹窗树的根，
/// 承载内容量测（至多一个子节点）与浮层输入处理（外点/Escape/菜单键/焦点陷阱）。
/// 与宿主树无父子关系，配对状态由锚点侧的 <see cref="PopupAnchorModifierNode"/> 持有并共享；
/// 无配对的独立实例可直接放入任意树量测/命中（回落自身状态，供 Core 单测与手动建树）。
/// 内容根须置于未被 Clip 裁剪的独立树中（弹窗窗/叠层本身不裁剪）。
/// <see cref="FocusTrapping"/> 开启时（对话框语义）：打开沿经焦点桥记住此前焦点并聚焦首个可聚焦后代，
/// Tab/Shift+Tab 只在浮层内循环，关闭沿恢复此前焦点。
/// </summary>
internal sealed class PopupNode : Node
{
    private Rect _contentBounds;
    private bool _trapCaptured;
    private Focusable? _previousFocus;

    /// <summary>与锚点 modifier 共享的状态。</summary>
    internal PopupState State { get; }

    /// <summary>配对的锚点 modifier 节点（无配对的独立实例为 null）。</summary>
    internal PopupAnchorModifierNode? AnchorModifier { get; set; }

    /// <summary>独立实例：自带一份状态（可直接放入任意树量测/命中，兼容手动建树与单测）。</summary>
    public PopupNode() : this(new PopupState())
    {
    }

    internal PopupNode(PopupState state) : base(NodeKind.Custom)
    {
        // 内容根本就是独立弹窗树的根（清扫判活与坐标链到此为止，与 SetRoot 标记一致）。
        IsTreeRoot = true;
        State = state;
        Modifiers.AddPinned(new PointerHandlerModifierNode { Handler = OnPopupPointer });
        Modifiers.AddPinned(new KeyHandlerModifierNode { Handler = OnPopupKey });
    }

    /// <summary>外点监听（通用指针处理器转发至此）：Initial 趟观察按下事件，落在内容外且允许关闭时请求关闭并消费事件。</summary>
    internal void OnPopupPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
    {
        if (pass != PointerEventPass.Initial || pointerEvent.Type != PointerEventType.Press)
            return;

        if (!HasContent || !IsLightDismissEnabled)
            return;

        var change = pointerEvent.Changes.Count > 0 ? pointerEvent.Changes[0] : null;
        if (change is null)
            return;

        if (!ContentBounds.Contains(change.Position))
        {
            RequestDismiss();
            change.Consume();
        }
    }

    /// <summary>
    /// Escape 关闭、焦点陷阱与默认按钮拦截（通用键盘处理器转发至此）。
    /// 默认按钮 Enter 在 Initial 趟拦截（祖先先行，须先于焦点按钮的 Main 趟激活）；
    /// Escape 与 Tab 循环仍在 Main 趟处理（焦点位于浮层内时途经本节点）。
    /// </summary>
    internal bool OnPopupKey(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (keyEvent.Type != KeyEventType.KeyDown || !HasContent)
            return false;

        if (pass == KeyEventPass.Initial)
        {
            // 默认按钮：陷阱开启时 Enter 优先触发默认按钮（须在焦点按钮 Main 趟激活前拦截）。
            if (FocusTrapping &&
                keyEvent.Key == Key.Enter &&
                DefaultButton is { Enabled: true } defaultButton)
            {
                defaultButton.Activate();
                return true;
            }

            return false;
        }

        if (pass != KeyEventPass.Main)
            return false;

        if (keyEvent.Key == Key.Escape && (IsLightDismissEnabled || HasLightDismissOwner()))
        {
            // 子菜单等后代浮层自身轻Dismiss 关闭时，借链上祖先的开关决定 Escape 归属；
            // 且逐级关：焦点可能停留在父级（悬停开窗不移焦），故先关链上最深的已开后代，
            // 再按一次才轮到本级（RequestDismiss 只翻目标级声明态）。
            (FindDeepestOpenDescendant() ?? this).RequestDismiss();
            return true;
        }

        if (FocusTrapping && keyEvent.Key == Key.Tab)
        {
            TrapTab(keyEvent.IsShiftPressed);
            return true;
        }

        // 上下方向键在浮层内循环移动焦点（菜单/下拉语义；滑杆/文本框等已在焦点处先消费，不到这里）。
        if (keyEvent.Key is Key.Up or Key.Down && MoveMenuFocus(keyEvent.Key == Key.Down))
            return true;

        // 打开态打字跳转：可打印字符跳到下一个同首字菜单项并聚焦（同字连按循环）。
        if (keyEvent.Text is { Length: 1 } typed && !char.IsControl(typed[0]) && TypeAheadFocus(typed[0]))
            return true;

        return false;
    }

    /// <summary>
    /// 本浮层内容树内最深的已开后代浮层内容根（沿配对内容根逐级下钻）：无后代已开时为 null。
    /// 供 Escape 逐级关闭（焦点在父级时也能先关最深子级）。
    /// </summary>
    private PopupNode? FindDeepestOpenDescendant()
    {
        PopupNode? deepest = null;
        CollectDeepestOpenDescendant(this, ref deepest);
        return deepest;
    }

    private static void CollectDeepestOpenDescendant(PopupNode owner, ref PopupNode? deepest)
    {
        var deepestDepth = 0;
        CollectDeepestOpenDescendant(owner, owner, 1, ref deepest, ref deepestDepth);
    }

    private static void CollectDeepestOpenDescendant(
        Node subtree, PopupNode owner, int depth, ref PopupNode? deepest, ref int deepestDepth)
    {
        foreach (var node in subtree.Children)
        {
            if (node.Modifiers.Find<PopupAnchorModifierNode>() is { HasContent: true } anchor &&
                !ReferenceEquals(anchor.ContentRoot, owner))
            {
                if (depth > deepestDepth)
                {
                    deepest = anchor.ContentRoot;
                    deepestDepth = depth;
                }

                CollectDeepestOpenDescendant(anchor.ContentRoot, anchor.ContentRoot, depth + 1, ref deepest, ref deepestDepth);
            }

            CollectDeepestOpenDescendant(node, owner, depth, ref deepest, ref deepestDepth);
        }
    }

    /// <summary>链上是否有轻Dismiss 祖先浮层（OwnerAnchor 归属链上任一开启即是）。</summary>
    private bool HasLightDismissOwner()
    {
        for (var owner = State.OwnerAnchor; owner is not null; owner = owner.State.OwnerAnchor)
        {
            if (owner.State.IsLightDismissEnabled)
                return true;
        }

        return false;
    }

    /// <summary>菜单方向键/打字跳转共用的目标表：浮层可聚焦目标（文档顺序），排除滚动视口自身的 Focusable。</summary>
    List<Focusable> MenuTargets()
    {
        var targets = CollectFocusables(this);
        targets.RemoveAll(target => target.Host is ScrollNode);
        return targets;
    }

    /// <summary>
    /// 上下键焦点循环：按文档顺序在浮层可聚焦目标间移动（到头回绕），
    /// 并把目标滚进滚动视口（BringIntoViewOnFocusChange 语义）。无可聚焦目标或无人聚焦返回 false（放行给上层）。
    /// </summary>
    bool MoveMenuFocus(bool down)
    {
        // 虚拟化面板按数据索引导航：物化序的目标表只含窗口内项，窗界即假终点——
        // 跨窗时先 ScrollToItem 定位并登记待焦，下一趟量测物化后由 ConsumePendingFocus 落焦。
        if (Children.Count > 0 && FindLazyListNode(Children[0]) is { } lazy)
            return MoveLazyMenuFocus(lazy, down);

        var targets = MenuTargets();
        if (targets.Count == 0)
            return false;

        var index = -1;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i].IsFocused)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return false;

        var next = down
            ? (index + 1) % targets.Count
            : (index - 1 + targets.Count) % targets.Count;
        var target = targets[next];
        if (!target.RequestFocus())
            return false;

        if (Diag.Popup.Enabled)
        {
            Diag.Popup.LogInfo(
                "popup arrow {Dir}: focus {From}->{To} of {Count}",
                down ? "Down" : "Up", index, next, targets.Count);
        }

        ScrollItemIntoView(target.Host);
        return true;
    }

    /// <summary>虚拟化面板的方向键：当前聚焦项数据索引 ±1 回绕；已物化直接落焦（出视口则 BringIntoView），
    /// 未物化走 ScrollToItem + 待焦登记（向下贴视口底、向上贴视口顶）。无人聚焦时与全量路径同语义放行。</summary>
    bool MoveLazyMenuFocus(LazyListNode lazy, bool down)
    {
        var state = lazy.State;
        var count = state.LastItemCount;
        if (count <= 0)
            return false;

        var current = -1;
        var items = lazy.MaterializedItems;
        for (var i = 0; i < items.Count; i++)
        {
            if (SubtreeHasFocusedFocusable(items[i]))
            {
                current = lazy.MaterializedFirstIndex + i;
                break;
            }
        }

        if (current < 0)
            return false;

        var target = down ? (current + 1) % count : (current - 1 + count) % count;
        if (FocusLazyItem(lazy, target))
        {
            if (lazy.MaterializedItemAt(target) is { } node)
                ScrollBehavior.BringIntoViewNode(node);

            if (Diag.Popup.Enabled)
                Diag.Popup.LogInfo(
                    "popup arrow-lazy {Dir}: focus {From}->{To} of {Count} (materialized)",
                    down ? "Down" : "Up", current, target, count);

            return true;
        }

        var padTop = VirtualPanelTopPadding(lazy);
        var itemHeight = EstimateVirtualItemHeight(state, target);
        var viewportHeight = lazy.MeasuredSize.Height;
        state.ScrollToItem(target, (float)(down ? padTop + itemHeight - viewportHeight : padTop));
        State.PendingFocusIndex = target;
        if (Diag.Popup.Enabled)
            Diag.Popup.LogInfo(
                "popup arrow-lazy {Dir}: focus {From}->{To} of {Count} (pending)",
                down ? "Down" : "Up", current, target, count);

        return true;
    }

    static bool SubtreeHasFocusedFocusable(Node node)
    {
        if (node.Modifiers.Find<Focusable>() is { IsFocused: true })
            return true;

        foreach (var child in node.Children)
        {
            if (SubtreeHasFocusedFocusable(child))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 打开态打字跳转：从当前焦点之后循环找首字匹配的菜单项（取项内首个文本节点的文本），
    /// 聚焦并滚入可见。无匹配返回 false 放行。
    /// 虚拟化面板不在此处理（只有已物化子集、语义不全）：由宿主组件按选项表索引寻址并登记待焦。
    /// </summary>
    bool TypeAheadFocus(char typed)
    {
        if (Children.Count > 0 && FindLazyListNode(Children[0]) is not null)
            return false;

        var targets = MenuTargets();
        if (targets.Count == 0)
            return false;

        var current = -1;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i].IsFocused)
            {
                current = i;
                break;
            }
        }

        var prefix = typed.ToString();
        for (var step = 1; step <= targets.Count; step++)
        {
            var index = (current + step) % targets.Count;
            var text = FirstTextOf(targets[index].Host);
            if (text is not null && text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var target = targets[index];
                if (!target.RequestFocus())
                    return false;

                if (Diag.Popup.Enabled)
                {
                    Diag.Popup.LogInfo("popup typeahead '{Typed}': focus ->{Index} '{Text}'", typed, index, text);
                }

                ScrollItemIntoView(target.Host);
                return true;
            }
        }

        return false;
    }

    /// <summary>子树首个文本节点的文本（菜单项的显示文字；找不到返回 null）。</summary>
    static string? FirstTextOf(Node? node)
    {
        if (node is null)
            return null;

        if (node is TextNode textNode)
            return textNode.Text;

        foreach (var child in node.Children)
        {
            if (FirstTextOf(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>把刚获焦的项滚进面板滚动视口（最小滚动量；无滚动视口时无操作）。</summary>
    void ScrollItemIntoView(Node? focusedHost)
    {
        if (focusedHost is null || Children.Count == 0)
            return;

        var scroll = FindScrollNode(Children[0]);
        if (scroll is null || scroll.Children.Count == 0)
            return;

        var itemsNode = ItemsPanelOf(Children[0]);
        // 焦点宿主可能在行容器内层：沿父链爬到列的直接子行。
        Node? row = focusedHost;
        while (row is not null && row.Parent != itemsNode)
            row = row.Parent;

        if (row is null)
            return;

        var top = PaddingLookup.TopOf(itemsNode);
        foreach (var sibling in itemsNode.Children)
        {
            if (ReferenceEquals(sibling, row))
                break;

            top += sibling.MeasuredSize.Height;
        }

        var viewportHeight = scroll.MeasuredSize.Height;
        var bottom = top + row.MeasuredSize.Height;
        var offset = scroll.State.Offset;
        if (top < offset)
            scroll.State.ScrollTo((float)top);
        else if (bottom > offset + viewportHeight)
            scroll.State.ScrollTo((float)(bottom - viewportHeight));
    }

    // —— 以下定位参数全部转发共享状态（锚 modifier 与内容根读同一份值）。 ——

    /// <summary>放置模式（默认 Top：目标下方、左边缘对齐）。</summary>
    public FlyoutPlacementMode PlacementMode
    {
        get => State.PlacementMode;
        set => State.PlacementMode = value;
    }

    /// <summary>摆放偏移（像素，附加在模式计算位置上）。</summary>
    public double OffsetX
    {
        get => State.OffsetX;
        set => State.OffsetX = value;
    }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY
    {
        get => State.OffsetY;
        set => State.OffsetY = value;
    }

    /// <summary>
    /// 居中项索引（ComboBox 非编辑形态的原地展开对齐）：>=0 时内容移动到该项中心压住锚点中心，
    /// 项高由 <see cref="ComputePlacement"/> 的入参提供；-1 关闭（普通下落）。
    /// </summary>
    public int CenterItemIndex
    {
        get => State.CenterItemIndex;
        set => State.CenterItemIndex = value;
    }

    /// <summary>内容最大高度（像素；无上限为正无穷；口径为排除装饰的面板高度）。仅影响摆放计算（高度钳制与翻面判断）。</summary>
    public double MaxPopupHeight
    {
        get => State.MaxPopupHeight;
        set => State.MaxPopupHeight = value;
    }

    /// <summary>装饰边距（定位排除口径；装饰层由内容自带绘制）。</summary>
    public Thickness DecorationInsets
    {
        get => State.DecorationInsets;
        set => State.DecorationInsets = value;
    }

    /// <summary>自定义放置策略（可空）：非空时摆放由它决定，系统不钳制。</summary>
    public PopupPlacementStrategy? PlacementStrategy
    {
        get => State.PlacementStrategy;
        set => State.PlacementStrategy = value;
    }

    /// <summary>轻触关闭（默认是）：同时管点内容外与 Escape（对齐 WinUI <c>IsLightDismissEnabled</c>）。</summary>
    public bool IsLightDismissEnabled
    {
        get => State.IsLightDismissEnabled;
        set => State.IsLightDismissEnabled = value;
    }

    /// <summary>请求关闭回调（外点/Escape 时调用，通常由声明层翻转打开状态）。</summary>
    public Action? OnDismissRequest
    {
        get => State.OnDismissRequest;
        set => State.OnDismissRequest = value;
    }

    /// <summary>
    /// 焦点陷阱（对话框语义；默认关，菜单等场景保持原行为）：
    /// 打开时聚焦首个可聚焦后代并记住原焦点，Tab 只在浮层内循环，关闭时恢复原焦点。
    /// </summary>
    public bool FocusTrapping
    {
        get => State.FocusTrapping;
        set => State.FocusTrapping = value;
    }

    /// <summary>
    /// 默认按钮（对话框语义；可空）：陷阱开启且焦点位于浮层内时，Enter 优先触发本按钮
    ///（未设或已禁用时放行焦点按钮的既有激活）。打开沿优先聚焦本按钮。
    /// 声明层经 popup 定义的元素引用传入，协调更新时同步。
    /// </summary>
    internal PopupDefaultButton? DefaultButton
    {
        get => State.DefaultButton;
        set => State.DefaultButton = value;
    }

    /// <summary>
    /// 弹窗树首次量测完成后的回调（下拉菜单打开沿聚焦首项用，量测时焦点域尚未重建、须延后）；
    /// 内容根量测后触发一次并清除（登记在任一实例上都落到共享状态）。
    /// </summary>
    internal Action? OnFirstPopupMeasure
    {
        get => State.OnFirstPopupMeasure;
        set => State.OnFirstPopupMeasure = value;
    }

    /// <summary>
    /// 点锚点（父节点本地坐标，右键菜单的点击点）：非空时优先于节点锚点，锚矩形为该点零尺寸，存在共享状态里。
    /// </summary>
    internal Point? AnchorPointLocal
    {
        get => State.AnchorPointLocal;
        set => State.AnchorPointLocal = value;
    }

    /// <summary>当前是否有内容（打开态，含离场保留期间）。</summary>
    internal bool HasContent => Children.Count > 0;

    /// <summary>内容在弹窗树本地坐标的范围（量测时算出，供外点判定）。</summary>
    internal Rect ContentBounds => _contentBounds;

    internal void RequestDismiss() => State.OnDismissRequest?.Invoke();

    /// <summary>Tab 循环：把焦点移到浮层内下一个（Shift 时上一个）可聚焦目标并环绕。</summary>
    internal void TrapTab(bool backwards)
    {
        var targets = CollectFocusables(this);
        if (targets.Count == 0)
            return;

        var index = -1;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i].IsFocused)
            {
                index = i;
                break;
            }
        }

        int next;
        if (index < 0)
            next = backwards ? targets.Count - 1 : 0;
        else if (backwards)
            next = (index - 1 + targets.Count) % targets.Count;
        else
            next = (index + 1) % targets.Count;

        // 用当前焦点目标的 Owner 发起（其 RequestFocus 会先重建目标表，新目标也找得到）。
        var current = index >= 0 ? targets[index] : _previousFocus;
        if (current?.Owner is { } owner)
            owner.RequestFocus(targets[next]);
        else
            targets[next].RequestFocus();
    }

    /// <summary>量测入口的开闭沿处理：打开沿记此前焦点（所有浮层，关闭恢复用）、陷阱开启时负责焦点进出。</summary>
    void UpdateFocusTrapEdges()
    {
        if (HasContent)
        {
            if (!_trapCaptured)
            {
                _previousFocus = FindFocusedFocusable();
                _trapCaptured = true;
            }

            if (!FocusTrapping)
                return;

            // 动态加入的目标可能尚未登记到 FocusOwner（Owner 为空时请求无声失败），
            // 故在焦点进入浮层前每次量测都重试一次；有默认按钮时优先聚焦它。
            var targets = CollectFocusables(this);
            if (targets.Count > 0 && !targets.Any(t => t.IsFocused))
            {
                var preferred = DefaultButton is { Enabled: true } db && targets.Contains(db.Focusable)
                    ? db.Focusable
                    : targets[0];
                if (_previousFocus?.Owner is { } owner)
                    owner.RequestFocus(preferred);
                else
                    preferred.RequestFocus();
            }
        }
        else if (_trapCaptured)
        {
            RestoreCapturedFocus();
        }
    }

    /// <summary>
    /// 关闭沿恢复打开前的焦点（幂等）：呈现器在真关窗（Hide/硬终止）时调用——原生弹窗窗关后
    /// 本树不会再量测，只挂量测沿的恢复永远轮不到。恢复目标已离树时 RequestFocus 自行失效为空转。
    /// </summary>
    internal void RestoreCapturedFocus()
    {
        if (!_trapCaptured)
            return;

        _trapCaptured = false;
        var previous = _previousFocus;
        _previousFocus = null;
        previous?.RequestFocus();
    }

    /// <summary>打开沿的「此前焦点」：优先经跨树焦点桥取（内容根不在宿主父链上）；
    /// 未接桥时从本节点向上找根、在整棵树里找当前持有焦点的目标（独立单测形态）。</summary>
    Focusable? FindFocusedFocusable()
    {
        if (State.CaptureExternalFocus?.Invoke() is { } external)
            return external;

        Node root = this;
        while (root.Parent is { } parent)
            root = parent;

        return FindFocusedFocusable(root);
    }

    static Focusable? FindFocusedFocusable(Node node)
    {
        if (node.Modifiers.Find<Focusable>() is { IsFocused: true } focused)
            return focused;

        foreach (var child in node.Children)
        {
            if (FindFocusedFocusable(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>
    /// 收集子树可聚焦目标：文档序（深度优先）后按 TabIndex 稳定排序（同 FocusOwner.Next 顺序）；
    /// 只看 <see cref="Focusable.CanFocus"/>，FocusProperties 的 canFocus 覆盖不单独处理。
    /// </summary>
    internal static List<Focusable> CollectFocusables(Node subtree)
    {
        var result = new List<Focusable>();
        CollectFocusables(subtree, result);
        return result
            .OrderBy(target => target.TabIndex)
            .ToList();
    }

    static void CollectFocusables(Node node, List<Focusable> result)
    {
        if (node.Modifiers.Find<Focusable>() is { CanFocus: true } focusable)
            result.Add(focusable);

        foreach (var child in node.Children)
            CollectFocusables(child, result);
    }

    /// <summary>
    /// 统一放置计算（呈现器同步共用）：按 <see cref="PlacementMode"/> 算内容左上角，
    /// 主侧放不下且对侧放得下才翻面，居中项对齐优先于模式纵向位置，最后钳进界矩形（尺寸无界的轴不钳）。
    /// 锚点与界矩形须在同一坐标系（宿主根坐标系，呈现器入参即此系）。
    /// 返回矩形高已按 <see cref="MaxPopupHeight"/> 钳制（内容本身的裁剪/滚动由内容层负责）。
    /// 自定义策略非空时完全接管：入参为已量测尺寸与界，出参即内容左上角，系统不钳制、不修正。
    /// </summary>
    internal Rect ComputePlacement(Rect anchor, Rect hostRect, Size contentSize, IReadOnlyList<double>? itemHeights, double scrollOffset = 0, double? frozenItemCenterY = null)
    {
        // 定位尺寸排除装饰边距：contentSize 为含装饰的量测尺寸，面板尺寸 = 量测 − 四边边距。
        var w = Math.Max(0, contentSize.Width - State.DecorationInsets.Left - State.DecorationInsets.Right);
        var measuredH = Math.Max(0, contentSize.Height - State.DecorationInsets.Top - State.DecorationInsets.Bottom);
        var h = double.IsFinite(MaxPopupHeight)
            ? Math.Min(measuredH, MaxPopupHeight)
            : measuredH;

        if (PlacementStrategy is { } strategy)
        {
            var point = strategy(new PopupPlacementContext(
                anchor, new Size(w, h), hostRect, PlacementMode, OffsetX, OffsetY));
            return new Rect(point.X, point.Y, w, h);
        }

        double x, y;
        switch (PlacementMode)
        {
            case FlyoutPlacementMode.Bottom:
                y = anchor.Y - h;
                x = anchor.X;
                break;
            case FlyoutPlacementMode.BottomEdgeAlignedRight:
                y = anchor.Y - h;
                x = anchor.Right - w;
                break;
            case FlyoutPlacementMode.Left:
                x = anchor.Right;
                y = anchor.Y;
                break;
            case FlyoutPlacementMode.LeftEdgeAlignedBottom:
                x = anchor.Right;
                y = anchor.Bottom - h;
                break;
            case FlyoutPlacementMode.Right:
                x = anchor.Left - w;
                y = anchor.Y;
                break;
            case FlyoutPlacementMode.RightEdgeAlignedBottom:
                x = anchor.Left - w;
                y = anchor.Bottom - h;
                break;
            case FlyoutPlacementMode.Center:
                x = hostRect.X + (hostRect.Width - w) / 2;
                y = hostRect.Y + (hostRect.Height - h) / 2;
                break;
            default: // Top / TopEdgeAlignedRight：目标下方
                y = anchor.Bottom;
                x = PlacementMode == FlyoutPlacementMode.TopEdgeAlignedRight ? anchor.Right - w : anchor.X;
                break;
        }

        x += OffsetX;
        y += OffsetY;

        // 主轴翻面：偏好侧放不下且对侧放得下才翻（放不下又翻不了则保持偏好侧、靠末尾钳位）。
        var boundedW = double.IsFinite(hostRect.Width);
        var boundedH = double.IsFinite(hostRect.Height);
        if (PlacementMode is FlyoutPlacementMode.Top or FlyoutPlacementMode.TopEdgeAlignedRight
            && boundedH && y + h > hostRect.Bottom && anchor.Y - h + OffsetY >= hostRect.Y)
        {
            y = anchor.Y - h + OffsetY;
        }
        else if (PlacementMode is FlyoutPlacementMode.Bottom or FlyoutPlacementMode.BottomEdgeAlignedRight
            && boundedH && y < hostRect.Y && anchor.Bottom + h + OffsetY <= hostRect.Bottom)
        {
            y = anchor.Bottom + OffsetY;
        }
        else if (PlacementMode is FlyoutPlacementMode.Left or FlyoutPlacementMode.LeftEdgeAlignedBottom
            && boundedW && x + w > hostRect.Right && anchor.X - w + OffsetX >= hostRect.X)
        {
            x = anchor.X - w + OffsetX;
        }
        else if (PlacementMode is FlyoutPlacementMode.Right or FlyoutPlacementMode.RightEdgeAlignedBottom
            && boundedW && x < hostRect.X && anchor.Right + w + OffsetX <= hostRect.Right)
        {
            x = anchor.Right + OffsetX;
        }

        // 居中项对齐（非编辑 ComboBox 原地展开）：该项中心压住锚点中心，纵向优先于模式结果。
        // 打开沿冻结值（frozenItemCenterY：落位时项中心在视口中的位置）优先：之后滚动/选中变化不漂移；
        // 未冻结时用累计高 − 偏移现算（偏移为落位预估值，与累计高成对）。
        if (CenterItemIndex >= 0 && frozenItemCenterY is { } frozenCenter)
        {
            y = anchor.Y + anchor.Height / 2 - frozenCenter + OffsetY;
        }
        else if (CenterItemIndex >= 0 && itemHeights is not null && CenterItemIndex < itemHeights.Count)
        {
            var above = 0.0;
            for (var i = 0; i < CenterItemIndex; i++)
                above += itemHeights[i];

            y = anchor.Y + anchor.Height / 2 - (above + itemHeights[CenterItemIndex] / 2) + scrollOffset + OffsetY;
        }

        if (boundedW)
            x = Math.Clamp(x, hostRect.X, Math.Max(hostRect.X, hostRect.Right - w));

        if (boundedH)
            y = Math.Clamp(y, hostRect.Y, Math.Max(hostRect.Y, hostRect.Bottom - h));

        return new Rect(x, y, w, h);
    }

    /// <summary>
    /// 定位面板的逐项容器：子树有滚动视口时取其内容容器（面板可被阴影包裹层等单子容器层层包住）；
    /// 无滚动视口（菜单直挂项）时即内容根本身。
    /// </summary>
    internal static Node ItemsPanelOf(Node contentPanel)
    {
        var scroll = FindScrollNode(contentPanel);
        return scroll is not null && scroll.Children.Count > 0
            ? scroll.Children[0]
            : contentPanel;
    }


    /// <summary>子树任意深度是否还有退场保留中的节点（协调器只在被摘节点上置 <see cref="Node.Exiting"/>，
    /// 遍历命中的最高被摘层即代表整段退场仍在进行；深度任意）。</summary>
    internal bool HasExitingDescendant
    {
        get
        {
            foreach (var child in Children)
            {
                if (AnyExiting(child))
                    return true;
            }

            return false;
        }
    }

    static bool AnyExiting(Node node)
    {
        if (node.Exiting)
            return true;
        foreach (var child in node.Children)
        {
            if (AnyExiting(child))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 待落焦索引的消费（内容根每次量测后调用）：虚拟化面板物化到该项即落焦并清除；
    /// 未物化保留到下趟量测（跨窗滚动的落位在途）；数据缩减越界则清除。不产生待焦时无操作。
    /// </summary>
    void ConsumePendingFocus()
    {
        // 打开居中焦武装 → 以当前中心项登记待焦（setter 时机读不到新中心项，见 FocusCenterItemOnOpen）。
        if (State.FocusCenterArmed && State.PendingFocusIndex is null && State.CenterItemIndex >= 0)
            State.PendingFocusIndex = State.CenterItemIndex;

        if (State.PendingFocusIndex is not { } index || Children.Count == 0)
            return;

        if (FindLazyListNode(Children[0]) is not { } lazy)
        {
            State.PendingFocusIndex = null;
            return;
        }

        if (lazy.State.LastItemCount >= 0 && index >= lazy.State.LastItemCount)
        {
            State.PendingFocusIndex = null;
            return;
        }

        if (FocusLazyItem(lazy, index))
        {
            State.PendingFocusIndex = null;
            State.FocusCenterArmed = false;
        }
    }

    /// <summary>把虚拟列表已物化的指定数据索引项落焦（未物化或无可聚焦面返回 false）；成功回写最近落焦索引。
    /// 项节点外有组件包装层，Focusable 在内层项根上——按子树搜索。</summary>
    bool FocusLazyItem(LazyListNode lazy, int index)
    {
        var node = lazy.MaterializedItemAt(index);
        var focusable = node is null ? null : FindFocusableIn(node);
        if (focusable is null || !focusable.RequestFocus())
            return false;

        State.LastFocusedItemIndex = index;
        return true;
    }

    static Focusable? FindFocusableIn(Node node)
    {
        if (node.Modifiers.Find<Focusable>() is { } found)
            return found;

        foreach (var child in node.Children)
        {
            if (FindFocusableIn(child) is { } nested)
                return nested;
        }

        return null;
    }

    /// <summary>在内容子树中找第一个虚拟列表节点（虚拟化面板的居中/导航/枢轴用；无则 null）。</summary>
    internal static LazyListNode? FindLazyListNode(Node subtree)
    {
        if (subtree is LazyListNode lazy)
            return lazy;

        foreach (var child in subtree.Children)
        {
            if (FindLazyListNode(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>虚拟项的估算高：已实测缓存优先，否则已实测均值（与 LazyListState 的起点估算同源）。</summary>
    internal static float EstimateVirtualItemHeight(LazyListState state, int index) =>
        state.SizeCache.TryGetValue(index, out var measured) ? measured : state.AverageItemSize;

    /// <summary>虚拟居中项中心在面板（排除装饰、含列上内边距）坐标中的位置：摆放冻结值的计算口径
    ///（呈现器持有冻结值，内容根只做纯计算、不在量测尾写任何偏移）；数据未就绪时为 null。</summary>
    internal static double? FrozenCenterYFor(LazyListNode lazy, int centerIndex)
    {
        var state = lazy.State;
        if (centerIndex < 0 || state.LastItemCount <= 0 || centerIndex >= state.LastItemCount)
            return null;

        var padTop = VirtualPanelTopPadding(lazy);
        var itemHeight = EstimateVirtualItemHeight(state, centerIndex);
        return padTop + state.EstimateItemStartPx(centerIndex) + itemHeight / 2 - state.Offset;
    }

    /// <summary>
    /// 摆放计算的内容尺寸/逐项高/滚动偏移/冻结值（呈现器共用纯逻辑）：内容根已量测时读真实尺寸
    ///（虚拟面板逐项取状态估算、偏移取真实值；全量面板取逐项实测高）；仍为零（空内容等异常形态）
    /// 时回落锚尺寸兜底。冻结值由调用方持有：传入本次打开已冻结值则原样回传，为空且虚拟居中时
    /// 按当前偏移由 <see cref="FrozenCenterYFor"/> 算出回传。
    /// </summary>
    internal static (Size ContentSize, double[]? ItemHeights, double ScrollOffset, double? FrozenCenterY) EstimateContentFor(
        PopupAnchorModifierNode node, Rect anchor, double? frozenCenterY)
    {
        var root = node.ContentRoot;
        if (root.Size.Width <= 0 && root.Size.Height <= 0)
        {
            var estimated = node.State.CenterItemIndex >= 0
                ? Enumerable.Repeat(36.0, node.State.CenterItemIndex + 1).ToArray()
                : null;
            return (new Size(anchor.Width, anchor.Height), estimated, 0, frozenCenterY);
        }

        double[]? heights = null;
        var scrollOffset = 0d;
        if (node.State.CenterItemIndex >= 0 && root.Children.Count > 0)
        {
            if (FindLazyListNode(root.Children[0]) is { } lazy)
            {
                var estimated = new double[node.State.CenterItemIndex + 1];
                for (var i = 0; i < estimated.Length; i++)
                    estimated[i] = EstimateVirtualItemHeight(lazy.State, i);
                heights = estimated;
                scrollOffset = lazy.State.Offset;
                frozenCenterY ??= FrozenCenterYFor(lazy, node.State.CenterItemIndex);
            }
            else
            {
                var panel = ItemsPanelOf(root.Children[0]);
                heights = panel.Children.Select(c => c.MeasuredSize.Height).ToArray();
            }
        }

        return (root.Size, heights, scrollOffset, frozenCenterY);
    }

    /// <summary>入场滑动方向始终纵向（WinUI 所有浮层入场都是上下滑入，含子菜单）：面板中心在锚中心下方
    ///（含顶边对齐的子菜单）→ 起始向上偏移 -50 向下滑入；上方 → 起始向下偏移 +50 向上滑入。
    /// 量级 50（WinUI g_entranceThemeOffset），自定义策略摆放不滑动（调用方跳过）。</summary>
    internal static Point VerticalSlideDeltaFor(Rect finalRect, Rect anchor) =>
        finalRect.Y + finalRect.Height / 2 >= anchor.Y + anchor.Height / 2
            ? new Point(0, -50)
            : new Point(0, 50);

    /// <summary>虚拟列表视口上方的包装内边距（面板列上内边距，居中/枢轴口径与全量路径的列 Padding.Top 一致）。</summary>
    internal static double VirtualPanelTopPadding(LazyListNode lazy) =>
        PaddingLookup.TopOf(lazy.Parent);

    /// <summary>在内容子树中找第一个滚动视口（居中对齐/打开居中滚用；无则 null）。</summary>
    internal static ScrollNode? FindScrollNode(Node subtree)
    {
        if (subtree is ScrollNode scroll)
            return scroll;

        foreach (var child in subtree.Children)
        {
            if (FindScrollNode(child) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>内容面板的逐项高度（居中项对齐用；量测完成后子节点尺寸已定）。</summary>
    internal static List<double> ItemHeightsOf(Node contentPanel)
    {
        var panel = ItemsPanelOf(contentPanel);
        var heights = new List<double>(panel.Children.Count);
        foreach (var child in panel.Children)
            heights.Add(child.MeasuredSize.Height);

        return heights;
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        // 内容根：尺寸即内容量测尺寸（装饰与阴影空间由内容自身提供，定位按此尺寸）。
        UpdateFocusTrapEdges();

        if (Children.Count == 0)
        {
            // 关闭量测只归零尺寸：居中滚武装挂展开沿（见 PopupAnchorModifierNode.IsOpen），
            // 不再依赖此处——平台先关窗时空量测可能永远不发生，挂这里会丢武装。
            var closed = constraints.Constrain(Size.Zero);
            return scope.Layout(closed.Width, closed.Height, _ => { });
        }

        if (Children.Count != 1)
        {
            throw new InvalidOperationException(
                $"PopupNode 需要至多一个子节点（当前 {Children.Count} 个）。");
        }

        // MaxPopupHeight 口径为排除装饰的面板高：量测时给含装饰的总上限（装饰空间由内容自带，不吃面板预算）。
        var maxHeight = double.IsFinite(MaxPopupHeight)
            ? Math.Min(constraints.MaxHeight, MaxPopupHeight + State.DecorationInsets.Top + State.DecorationInsets.Bottom)
            : constraints.MaxHeight;
        var maxWidth = constraints.MaxWidth;
        var minWidth = 0.0;
        double? exactWidth = null;
        if ((State.MatchAnchorWidth || State.AnchorWidthExact) && AnchorModifier?.Host is { } anchorHost && anchorHost.Size.Width > 0)
        {
            // 跟随锚宽：最小宽 = 锚排列宽（WinUI 契约下行宽在排列后才等于面板内宽）+ 装饰左右边距。
            var anchorWidth = anchorHost.Size.Width + State.DecorationInsets.Left + State.DecorationInsets.Right;
            minWidth = Math.Min(anchorWidth, maxWidth);
            if (State.AnchorWidthExact)
                exactWidth = minWidth;
        }

        Placeable popupPlaceable;
        if (FocusTrapping)
        {
            // 焦点陷阱（模态对话框）：烟雾层须填满宿主客户区，沿用可用界量测（内容 FillMax 吃界）。
            var trappedConstraints = Constraints.Loose(maxWidth, maxHeight) with { MinWidth = minWidth };
            popupPlaceable = scope.Measure(Children[0], trappedConstraints);
        }
        else if (exactWidth is { } exactMeasureWidth)
        {
            // 锚宽精确：以精确宽紧约束量测（内容在面板宽内量测布局，滚动视口=面板宽、
            // 行右内边距完整保留；NoWrap 长文本按行宽裁剪，不把内容列按固有宽撑超面板）。
            var exactConstraints = new Constraints(exactMeasureWidth, exactMeasureWidth, 0, maxHeight);
            popupPlaceable = scope.Measure(Children[0], exactConstraints);
        }
        else
        {
            // 宽度固有优先（WinUI Popup 口径）：先按无界宽量测取内容期望宽，行内 Spacer 等加权子项
            // 在有界量测下会吃满可用宽，把浮层窗撑成宿主/屏幕全宽（菜单面板宽 = 可用宽 − 装饰边距）。
            // 期望宽超界才按界重测（长文本折行/截断）。高度仍按上界量测（滚动视口与 MaxPopupHeight 预算）。
            var intrinsicConstraints = new Constraints(minWidth, double.PositiveInfinity, 0, maxHeight);
            popupPlaceable = scope.Measure(Children[0], intrinsicConstraints);
            if (popupPlaceable.MeasuredSize.Width > maxWidth)
            {
                var cappedConstraints = Constraints.Loose(maxWidth, maxHeight) with { MinWidth = minWidth };
                popupPlaceable = scope.Measure(Children[0], cappedConstraints);
            }
        }
        var popupSize = constraints.Constrain(popupPlaceable.MeasuredSize);
        if (exactWidth is { } exact)
        {
            // 锚宽精确：摆放宽钳到锚宽（长项按面板宽排列、由面板裁剪切边，不折行改高）。
            popupSize = new Size(exact, popupSize.Height);
        }

        _contentBounds = new Rect(0, 0, popupPlaceable.MeasuredSize.Width, popupPlaceable.MeasuredSize.Height);
        var firstMeasure = OnFirstPopupMeasure;
        OnFirstPopupMeasure = null;
        var popupResult = scope.Layout(popupSize.Width, popupSize.Height, s => s.Arrange(popupPlaceable, 0, 0, popupSize));
        firstMeasure?.Invoke();
        ConsumePendingFocus();
        return popupResult;
    }
}
