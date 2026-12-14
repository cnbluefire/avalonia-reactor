using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>
/// 浮层锚 modifier 描述符：挂到任意元素上即把该元素定为浮层锚点，浮层内容与定义随之在该节点上配对。
/// 对应 WPF 的附加属性 / WinUI 的 `FlyoutBase.AttachedFlyout` 形态——挂给谁，谁就是定位元素。
///
/// 内容 Element 树由协调器按「锚点身份 + $popup 段」同步进 modifier 节点的内容根（不走节点子层），
/// 描述符相等判定<em>不含</em>内容实例（内容每帧新建、由协调器每趟重新下降同步），
/// 只比定义字段。配对状态住 modifier 节点（同位置同类型复用、Reset 不清配对）。
/// </summary>
public sealed class PopupAnchorElement : ModifierNodeElement<PopupAnchorModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    /// <summary>浮层内容（打开时进入独立弹窗树；装饰与阴影空间由内容自身提供）。</summary>
    public required Element Content { get; init; }

    /// <summary>是否打开（关闭时内容不进弹窗树）。</summary>
    public required bool IsOpen { get; init; }

    /// <summary>打开态与锚点归节点自管（右键菜单附加形态）：Update 不回写 <see cref="IsOpen"/> 与锚点落点，
    /// 由 <see cref="ContextMenuModifierNode"/> 在宿主上直接开关。声明层直管开合的形态保持默认 false。</summary>
    public bool OpenManagedByNode { get; init; }

    /// <summary>放置模式（默认 Top；自定义 <see cref="PlacementStrategy"/> 非空时由策略接管）。</summary>
    public FlyoutPlacementMode PlacementMode { get; init; } = FlyoutPlacementMode.Top;

    /// <summary>自定义放置策略（可空）：返回内容左上角，系统不钳制。</summary>
    public PopupPlacementStrategy? PlacementStrategy { get; init; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetX { get; init; }

    /// <summary>摆放偏移（像素）。</summary>
    public double OffsetY { get; init; }

    /// <summary>居中项索引（ComboBox 非编辑原地展开用；-1 关闭）。</summary>
    public int CenterItemIndex { get; init; } = -1;

    /// <summary>内容最大高度（像素；无上限为正无穷；口径为排除装饰的面板高度）。</summary>
    public double MaxPopupHeight { get; init; } = double.PositiveInfinity;

    /// <summary>
    /// 装饰边距（默认零）：内容自带装饰（如阴影空间）时声明四边厚度——定位只按排除装饰的尺寸计算，
    /// 窗口原点在最后一步回退左上边距。本字段不负责绘制（装饰层归内容）。
    /// </summary>
    public Thickness DecorationInsets { get; init; } = Thickness.Zero;

    /// <summary>点锚点（父节点本地坐标，右键菜单点击点；为空回落锚点节点矩形）。</summary>
    public Point? AnchorPoint { get; init; }

    /// <summary>锚回落父级节点矩形（糖形态 PopupContainer 用；主路径恒 false）。</summary>
    public bool AnchorToParent { get; init; }

    /// <summary>入场滑动（默认关；右键菜单开，参数对齐 WinUI PopupThemeTransition）。</summary>
    public bool EntranceSlide { get; init; }

    /// <summary>轻触关闭（默认开，同时管外点与 Escape，对齐 WinUI `IsLightDismissEnabled`）。</summary>
    public bool IsLightDismissEnabled { get; init; } = true;

    /// <summary>请求关闭回调（外点/Escape，轻触关闭开启时）。</summary>
    public Action? OnDismissRequest { get; init; }

    /// <summary>关闭完成回调（退场播完、真正关窗后触发一次；控件的收尾逻辑挂这里）。</summary>
    public Action? OnClosed { get; init; }

    /// <summary>内容宽跟随锚宽（级联子菜单与父项同宽；量测端按锚已量测宽设最小宽）。</summary>
    public bool MatchAnchorWidth { get; init; }

    /// <summary>内容宽恒等于锚宽（AutoSuggestBox 建议容器）；与 <see cref="MatchAnchorWidth"/> 可并用，精确优先于下限。</summary>
    public bool AnchorWidthExact { get; init; }

    /// <summary>强制应用内叠层弹窗（不建独立窗、不夺锚点焦点；AutoSuggestBox 用，焦点陷阱对话框恒叠层）。</summary>
    public bool UseOverlayLayer { get; init; }

    /// <summary>焦点陷阱（对话框语义；默认关）。</summary>
    public bool FocusTrapping { get; init; }

    /// <summary>默认按钮元素（对话框语义；可空，须为 Content 子树内的按钮组件元素）。</summary>
    public Element? DefaultButton { get; init; }

    protected override PopupAnchorModifierNode Create()
    {
        var node = new PopupAnchorModifierNode();
        Update(node);
        return node;
    }

    protected override void Update(PopupAnchorModifierNode node)
    {
        if (!OpenManagedByNode)
        {
            node.IsOpen = IsOpen;
            node.State.AnchorPointLocal = AnchorPoint;
        }

        var state = node.State;
        state.PlacementMode = PlacementMode;
        state.PlacementStrategy = PlacementStrategy;
        state.OffsetX = OffsetX;
        state.OffsetY = OffsetY;
        state.CenterItemIndex = CenterItemIndex;
        state.MaxPopupHeight = MaxPopupHeight;
        state.DecorationInsets = DecorationInsets;
        state.AnchorToParent = AnchorToParent;
        state.EntranceSlide = EntranceSlide;
        state.IsLightDismissEnabled = IsLightDismissEnabled;
        state.OnDismissRequest = OnDismissRequest;
        state.OnClosed = OnClosed;
        state.MatchAnchorWidth = MatchAnchorWidth;
        state.AnchorWidthExact = AnchorWidthExact;
        state.UseOverlayLayer = UseOverlayLayer;
        state.FocusTrapping = FocusTrapping;
    }

    /// <summary>
    /// 相等只比定义字段（不含内容 Element 实例）：内容每帧新建、由协调器每趟重新同步，
    /// 纳入相等判定会让描述符永不相等、modifier 节点每趟 Reset（配对虽保留但白白重置）。
    /// 回调/策略按引用比较（每次渲染新建闭包必然不等，届时 UpdateNode 刷新引用即可）。
    /// </summary>
    public override bool Equals(object? obj) =>
        obj is PopupAnchorElement other &&
        other.IsOpen == IsOpen &&
        other.OpenManagedByNode == OpenManagedByNode &&
        other.PlacementMode == PlacementMode &&
        other.OffsetX.Equals(OffsetX) &&
        other.OffsetY.Equals(OffsetY) &&
        other.CenterItemIndex == CenterItemIndex &&
        other.MaxPopupHeight.Equals(MaxPopupHeight) &&
        other.DecorationInsets.Equals(DecorationInsets) &&
        Nullable.Equals(other.AnchorPoint, AnchorPoint) &&
        other.AnchorToParent == AnchorToParent &&
        other.EntranceSlide == EntranceSlide &&
        other.IsLightDismissEnabled == IsLightDismissEnabled &&
        other.MatchAnchorWidth == MatchAnchorWidth &&
        other.AnchorWidthExact == AnchorWidthExact &&
        other.UseOverlayLayer == UseOverlayLayer &&
        ReferenceEquals(other.DefaultButton, DefaultButton) &&
        other.FocusTrapping == FocusTrapping &&
        Equals(other.OnDismissRequest, OnDismissRequest) &&
        Equals(other.OnClosed, OnClosed) &&
        Equals(other.PlacementStrategy, PlacementStrategy);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsOpen);
        hash.Add(OpenManagedByNode);
        hash.Add(PlacementMode);
        hash.Add(OffsetX);
        hash.Add(OffsetY);
        hash.Add(CenterItemIndex);
        hash.Add(MaxPopupHeight);
        hash.Add(DecorationInsets);
        hash.Add(AnchorPoint);
        hash.Add(AnchorToParent);
        hash.Add(EntranceSlide);
        hash.Add(IsLightDismissEnabled);
        hash.Add(MatchAnchorWidth);
        hash.Add(AnchorWidthExact);
        hash.Add(UseOverlayLayer);
        hash.Add(DefaultButton);
        hash.Add(FocusTrapping);
        hash.Add(OnDismissRequest);
        hash.Add(OnClosed);
        hash.Add(PlacementStrategy);
        return hash.ToHashCode();
    }
}
