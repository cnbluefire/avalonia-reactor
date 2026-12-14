using System;
using System.Collections.Generic;
using System.Numerics;
using Reactor.Core;
using Reactor.Declarative.Controls;

namespace Reactor.Declarative;

/// <summary>
/// Modifier 链工厂扩展（对应 Compose 的 <c>Modifier.xxx()</c> 链式工厂）：
/// 每个方法把一个新描述符追加到链尾（最内层），也可直接从 <see cref="Modifier.Empty"/> 起链。
/// 描述符是易失参数单：每帧新建、按值相等比对，运行时节点由链负责跨帧复用。
/// </summary>
public static class ModifierFluentExtensions
{
    public static Modifier Padding(this Modifier modifier, Thickness insets) =>
        modifier.Then(new PaddingElement(insets));

    public static Modifier Padding(this Modifier modifier, double all) =>
        modifier.Padding(Thickness.All(all));

    public static Modifier Padding(this Modifier modifier, double horizontal, double vertical) =>
        modifier.Padding(new Thickness(horizontal, vertical, horizontal, vertical));

    public static Modifier Size(this Modifier modifier, double? width, double? height) =>
        modifier.Then(new SizeElement(width, height));

    public static Modifier FillMax(this Modifier modifier) =>
        modifier.Then(new FillMaxElement());

    public static Modifier Offset(this Modifier modifier, Point value) =>
        modifier.Then(new OffsetElement(value));

    public static Modifier Background(this Modifier modifier, Color color, CornerRadius radius = default) =>
        modifier.Then(new BackgroundElement(color, radius));

    public static Modifier Border(this Modifier modifier, Color color, double width = 1, CornerRadius radius = default) =>
        modifier.Then(new BorderElement(color, width, radius));

    /// <summary>投影（对应 Compose 的 <c>Modifier.shadow</c>）：在内容之前画分层模糊阴影；elevation 折算外扩模糊半径（×2）。</summary>
    public static Modifier Shadow(
        this Modifier modifier, double elevation = 4, CornerRadius? radius = null, Color? color = null) =>
        modifier.Then(new DropShadowElement(elevation * 2, color, radius ?? CornerRadius.All(4)));

    public static Modifier Clip(this Modifier modifier, CornerRadius radius = default, Thickness? insets = null) =>
        modifier.Then(new ClipElement(insets, radius));

    public static Modifier Clip(this Modifier modifier, double radius) =>
        modifier.Clip(CornerRadius.All(radius));

    /// <summary>视觉属性主入口（原 GraphicsLayer）：逐通道值 + 逐通道插值器 + 双枢轴全参可空，未写字段不碰先写值。</summary>
    public static Modifier VisualProperties(
        this Modifier modifier,
        double? opacity = null,
        double? translationX = null,
        double? translationY = null,
        double? scaleX = null,
        double? scaleY = null,
        double? rotation = null,
        PivotFraction? scalePivot = null,
        PivotFraction? rotationPivot = null,
        AnimationSpec<float>? opacityTransition = null,
        AnimationSpec<float>? translationXTransition = null,
        AnimationSpec<float>? translationYTransition = null,
        AnimationSpec<float>? scaleXTransition = null,
        AnimationSpec<float>? scaleYTransition = null,
        AnimationSpec<float>? rotationTransition = null,
        LayerCachePolicy? cachePolicy = null) =>
        modifier.Then(new VisualPropertiesElement(
            opacity, translationX, translationY, scaleX, scaleY, rotation,
            scalePivot, rotationPivot,
            opacityTransition, translationXTransition, translationYTransition,
            scaleXTransition, scaleYTransition, rotationTransition,
            cachePolicy));

    /// <summary>整体不透明度（合并糖）：只写不透明度通道，可带插值器。</summary>
    public static Modifier Opacity(
        this Modifier modifier, double value, AnimationSpec<float>? transition = null) =>
        modifier.Then(new VisualPropertiesElement(opacity: value, opacityTransition: transition));

    /// <summary>平移（合并糖）：双轴各写值，可带逐轴插值器。</summary>
    public static Modifier Translation(
        this Modifier modifier, double x, double y,
        AnimationSpec<float>? transitionX = null, AnimationSpec<float>? transitionY = null) =>
        modifier.Then(new VisualPropertiesElement(
            translationX: x, translationY: y,
            translationXTransition: transitionX, translationYTransition: transitionY));

    /// <summary>横向平移（合并糖）。</summary>
    public static Modifier TranslationX(
        this Modifier modifier, double value, AnimationSpec<float>? transition = null) =>
        modifier.Then(new VisualPropertiesElement(translationX: value, translationXTransition: transition));

    /// <summary>纵向平移（合并糖）。</summary>
    public static Modifier TranslationY(
        this Modifier modifier, double value, AnimationSpec<float>? transition = null) =>
        modifier.Then(new VisualPropertiesElement(translationY: value, translationYTransition: transition));

    /// <summary>均匀缩放（合并糖）：双轴同值、可带同一插值器与枢轴（缺省中心）。</summary>
    public static Modifier Scale(
        this Modifier modifier, double uniform,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) =>
        modifier.Then(new VisualPropertiesElement(
            scaleX: uniform, scaleY: uniform, scalePivot: pivot,
            scaleXTransition: transition, scaleYTransition: transition));

    /// <summary>双轴缩放（合并糖）：逐轴值与插值器，枢轴共用缩放枢轴（缺省中心）。</summary>
    public static Modifier Scale(
        this Modifier modifier, double x, double y,
        AnimationSpec<float>? transitionX = null, AnimationSpec<float>? transitionY = null,
        PivotFraction? pivot = null) =>
        modifier.Then(new VisualPropertiesElement(
            scaleX: x, scaleY: y, scalePivot: pivot,
            scaleXTransition: transitionX, scaleYTransition: transitionY));

    /// <summary>横向缩放（合并糖）。</summary>
    public static Modifier ScaleX(
        this Modifier modifier, double value,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) =>
        modifier.Then(new VisualPropertiesElement(
            scaleX: value, scalePivot: pivot, scaleXTransition: transition));

    /// <summary>纵向缩放（合并糖）。</summary>
    public static Modifier ScaleY(
        this Modifier modifier, double value,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) =>
        modifier.Then(new VisualPropertiesElement(
            scaleY: value, scalePivot: pivot, scaleYTransition: transition));

    /// <summary>旋转（弧度，顺时针为正；合并糖）：可带旋转枢轴（缺省中心）与插值器。</summary>
    public static Modifier Rotation(
        this Modifier modifier, double radians,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) =>
        modifier.Then(new VisualPropertiesElement(
            rotation: radians, rotationPivot: pivot, rotationTransition: transition));

    /// <summary>缩放枢轴（合并糖）：只写缩放枢轴字段。</summary>
    public static Modifier ScalePivot(this Modifier modifier, PivotFraction pivot) =>
        modifier.Then(new VisualPropertiesElement(scalePivot: pivot));

    /// <summary>旋转枢轴（合并糖）：只写旋转枢轴字段。</summary>
    public static Modifier RotationPivot(this Modifier modifier, PivotFraction pivot) =>
        modifier.Then(new VisualPropertiesElement(rotationPivot: pivot));

    public static Modifier Clickable(this Modifier modifier, Action? onClick = null, bool enabled = true, InteractionSource? source = null) =>
        modifier.Then(new ClickableElement(onClick) { Enabled = enabled, InteractionSource = source });

    public static Modifier StatefulBackground(
        this Modifier modifier,
        Func<VisualState, Color?>? colorResolver = null,
        InteractionSource? source = null,
        CornerRadius radius = default,
        bool enabled = true,
        Func<Rect, Rect>? boundsSelector = null) =>
        modifier.Then(new StatefulBackgroundElement(colorResolver)
        {
            Source = source,
            Radius = radius,
            Enabled = enabled,
            BoundsSelector = boundsSelector,
        });

    public static Modifier StatefulBorder(
        this Modifier modifier,
        Func<VisualState, Color?>? colorResolver = null,
        InteractionSource? source = null,
        double width = 1,
        CornerRadius radius = default,
        double inset = 0,
        bool enabled = true) =>
        modifier.Then(new StatefulBorderElement(colorResolver)
        {
            Source = source,
            Width = width,
            Radius = radius,
            Inset = inset,
            Enabled = enabled,
        });

    public static Modifier FocusRing(this Modifier modifier, InteractionSource? source = null) =>
        modifier.Then(new FocusRingElement { Source = source });

    public static Modifier KeyActivate(this Modifier modifier, Action? callback = null, bool enabled = true) =>
        modifier.Then(new KeyActivateElement(callback) { Enabled = enabled });

    public static Modifier PointerHandler(
        this Modifier modifier,
        Action<PointerEvent, PointerEventPass, Size>? handler = null,
        Action? cancelled = null) =>
        modifier.Then(new PointerHandlerElement(handler) { Cancelled = cancelled });

    public static Modifier FocusRequester(this Modifier modifier, FocusRequester requester) =>
        modifier.Then(new FocusRequesterElement(requester));

    public static Modifier FocusProperties(this Modifier modifier, Action<FocusProperties> configure) =>
        modifier.Then(new FocusPropertiesElement(configure));

    public static Modifier FocusGroup(this Modifier modifier) =>
        modifier.Then(FocusGroupElement.Instance);

    public static Modifier OnFocusEvent(this Modifier modifier, Action<FocusState> handler) =>
        modifier.Then(new FocusEventElement(handler));

    public static Modifier Transition(this Modifier modifier, Transition transition, AnimationSpec<float>? animation = null) =>
        modifier.Then(new TransitionElement(transition, animation));

    public static Modifier CompositionRef(this Modifier modifier, CompositionRef reference) =>
        modifier.Then(new CompositionRefElement(reference));

    /// <summary>子项自身对齐（父数据）：声明本元素在父槽位内的水平/垂直对齐；单轴可空表示该轴按父容器规则回退。</summary>
    public static Modifier Align(
        this Modifier modifier, HorizontalAlignment? horizontal = null, VerticalAlignment? vertical = null) =>
        modifier.Then(new AlignElement(horizontal, vertical));

    public static Modifier AlignLeft(this Modifier modifier) => modifier.Align(HorizontalAlignment.Left);
    public static Modifier AlignRight(this Modifier modifier) => modifier.Align(HorizontalAlignment.Right);
    public static Modifier AlignCenterHorizontal(this Modifier modifier) => modifier.Align(HorizontalAlignment.Center);
    public static Modifier AlignTop(this Modifier modifier) => modifier.Align(vertical: VerticalAlignment.Top);
    public static Modifier AlignBottom(this Modifier modifier) => modifier.Align(vertical: VerticalAlignment.Bottom);
    public static Modifier AlignCenterVertical(this Modifier modifier) => modifier.Align(vertical: VerticalAlignment.Center);

    /// <summary>Row/Column 子项主轴权重（对应 Compose 的 RowScope/ColumnScope.weight）：量测期按比例分剩余主轴空间。</summary>
    public static Modifier Weight(this Modifier modifier, float weight = 1, bool fill = true) =>
        modifier.Then(new WeightElement(weight, fill));

    /// <summary>Grid 子项定位（对应 WinUI Grid.Row/Column 附加属性）：行/列（0 起）与跨度；格内对齐归子项 Align 修饰器。</summary>
    public static Modifier GridCell(
        this Modifier modifier, int row = 0, int column = 0, int rowSpan = 1, int columnSpan = 1) =>
        modifier.Then(new GridCellElement(row, column, rowSpan, columnSpan));
}

/// <summary>
/// 元素 fluent 修饰扩展（对应 SwiftUI 的 View 修饰链 <c>view.padding()</c>）：
/// 每个方法返回同具体类型的元素副本，新的描述符追加到其 Modifier 链尾（最内层），原元素不变。
/// 链的顺序即命中/绘制口径的顺序：先写的在外层（与 Compose 一致）。
/// </summary>
public static class ElementFluentExtensions
{
    static T With<T>(T element, Modifier modifier) where T : Element =>
        element with { Modifier = element.Modifier.Then(modifier) };

    public static T Padding<T>(this T element, Thickness insets) where T : Element =>
        element.WithPadding(insets);

    static T WithPadding<T>(this T element, Thickness insets) where T : Element =>
        With(element, new PaddingElement(insets));

    public static T Padding<T>(this T element, double all) where T : Element =>
        element.WithPadding(Thickness.All(all));

    public static T Padding<T>(this T element, double horizontal, double vertical) where T : Element =>
        element.WithPadding(new Thickness(horizontal, vertical, horizontal, vertical));

    public static T Size<T>(this T element, double? width, double? height) where T : Element =>
        With(element, new SizeElement(width, height));

    public static T FillMax<T>(this T element) where T : Element =>
        With(element, new FillMaxElement());

    public static T Offset<T>(this T element, Point value) where T : Element =>
        With(element, new OffsetElement(value));

    public static T Background<T>(this T element, Color color, CornerRadius radius = default) where T : Element =>
        With(element, new BackgroundElement(color, radius));

    public static T Border<T>(this T element, Color color, double width = 1, CornerRadius radius = default) where T : Element =>
        With(element, new BorderElement(color, width, radius));

    /// <summary>投影（对应 Compose 的 <c>Modifier.shadow</c>）：默认 elevation 4 的柔和默认阴影。</summary>
    public static T Shadow<T>(this T element, double elevation = 4, CornerRadius? radius = null, Color? color = null) where T : Element =>
        With(element, new DropShadowElement(elevation * 2, color, radius ?? CornerRadius.All(4)));

    public static T Clip<T>(this T element, CornerRadius radius = default, Thickness? insets = null) where T : Element =>
        With(element, new ClipElement(insets, radius));

    public static T Clip<T>(this T element, double radius) where T : Element =>
        element.Clip(CornerRadius.All(radius));

    /// <summary>视觉属性主入口（元素版）：逐通道值 + 逐通道插值器 + 双枢轴全参可空，未写字段不碰先写值。</summary>
    public static T VisualProperties<T>(
        this T element,
        double? opacity = null,
        double? translationX = null,
        double? translationY = null,
        double? scaleX = null,
        double? scaleY = null,
        double? rotation = null,
        PivotFraction? scalePivot = null,
        PivotFraction? rotationPivot = null,
        AnimationSpec<float>? opacityTransition = null,
        AnimationSpec<float>? translationXTransition = null,
        AnimationSpec<float>? translationYTransition = null,
        AnimationSpec<float>? scaleXTransition = null,
        AnimationSpec<float>? scaleYTransition = null,
        AnimationSpec<float>? rotationTransition = null,
        LayerCachePolicy? cachePolicy = null) where T : Element =>
        With(element, new VisualPropertiesElement(
            opacity, translationX, translationY, scaleX, scaleY, rotation,
            scalePivot, rotationPivot,
            opacityTransition, translationXTransition, translationYTransition,
            scaleXTransition, scaleYTransition, rotationTransition,
            cachePolicy));

    /// <summary>不透明度（元素合并糖）。</summary>
    public static T Opacity<T>(this T element, double value, AnimationSpec<float>? transition = null) where T : Element =>
        With(element, new VisualPropertiesElement(opacity: value, opacityTransition: transition));

    /// <summary>平移（元素合并糖）。</summary>
    public static T Translation<T>(
        this T element, double x, double y,
        AnimationSpec<float>? transitionX = null, AnimationSpec<float>? transitionY = null) where T : Element =>
        With(element, new VisualPropertiesElement(
            translationX: x, translationY: y,
            translationXTransition: transitionX, translationYTransition: transitionY));

    /// <summary>横向平移（元素合并糖）。</summary>
    public static T TranslationX<T>(this T element, double value, AnimationSpec<float>? transition = null) where T : Element =>
        With(element, new VisualPropertiesElement(translationX: value, translationXTransition: transition));

    /// <summary>纵向平移（元素合并糖）。</summary>
    public static T TranslationY<T>(this T element, double value, AnimationSpec<float>? transition = null) where T : Element =>
        With(element, new VisualPropertiesElement(translationY: value, translationYTransition: transition));

    /// <summary>均匀缩放（元素合并糖）。</summary>
    public static T Scale<T>(
        this T element, double uniform,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) where T : Element =>
        With(element, new VisualPropertiesElement(
            scaleX: uniform, scaleY: uniform, scalePivot: pivot,
            scaleXTransition: transition, scaleYTransition: transition));

    /// <summary>双轴缩放（元素合并糖）。</summary>
    public static T Scale<T>(
        this T element, double x, double y,
        AnimationSpec<float>? transitionX = null, AnimationSpec<float>? transitionY = null,
        PivotFraction? pivot = null) where T : Element =>
        With(element, new VisualPropertiesElement(
            scaleX: x, scaleY: y, scalePivot: pivot,
            scaleXTransition: transitionX, scaleYTransition: transitionY));

    /// <summary>横向缩放（元素合并糖）。</summary>
    public static T ScaleX<T>(
        this T element, double value,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) where T : Element =>
        With(element, new VisualPropertiesElement(
            scaleX: value, scalePivot: pivot, scaleXTransition: transition));

    /// <summary>纵向缩放（元素合并糖）。</summary>
    public static T ScaleY<T>(
        this T element, double value,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) where T : Element =>
        With(element, new VisualPropertiesElement(
            scaleY: value, scalePivot: pivot, scaleYTransition: transition));

    /// <summary>旋转（弧度，顺时针为正；元素合并糖）。</summary>
    public static T Rotation<T>(
        this T element, double radians,
        AnimationSpec<float>? transition = null, PivotFraction? pivot = null) where T : Element =>
        With(element, new VisualPropertiesElement(
            rotation: radians, rotationPivot: pivot, rotationTransition: transition));

    /// <summary>缩放枢轴（元素合并糖）。</summary>
    public static T ScalePivot<T>(this T element, PivotFraction pivot) where T : Element =>
        With(element, new VisualPropertiesElement(scalePivot: pivot));

    /// <summary>旋转枢轴（元素合并糖）。</summary>
    public static T RotationPivot<T>(this T element, PivotFraction pivot) where T : Element =>
        With(element, new VisualPropertiesElement(rotationPivot: pivot));

    public static T Clickable<T>(this T element, Action? onClick = null, bool enabled = true, InteractionSource? source = null) where T : Element =>
        With(element, new ClickableElement(onClick) { Enabled = enabled, InteractionSource = source });

    public static T StatefulBackground<T>(
        this T element,
        Func<VisualState, Color?>? colorResolver = null,
        InteractionSource? source = null,
        CornerRadius radius = default,
        bool enabled = true,
        Func<Rect, Rect>? boundsSelector = null) where T : Element =>
        With(element, new StatefulBackgroundElement(colorResolver)
        {
            Source = source,
            Radius = radius,
            Enabled = enabled,
            BoundsSelector = boundsSelector,
        });

    public static T StatefulBorder<T>(
        this T element,
        Func<VisualState, Color?>? colorResolver = null,
        InteractionSource? source = null,
        double width = 1,
        CornerRadius radius = default,
        double inset = 0,
        bool enabled = true) where T : Element =>
        With(element, new StatefulBorderElement(colorResolver)
        {
            Source = source,
            Width = width,
            Radius = radius,
            Inset = inset,
            Enabled = enabled,
        });

    public static T FocusRing<T>(this T element, InteractionSource? source = null) where T : Element =>
        With(element, new FocusRingElement { Source = source });

    public static T KeyActivate<T>(this T element, Action? callback = null, bool enabled = true) where T : Element =>
        With(element, new KeyActivateElement(callback) { Enabled = enabled });

    public static T PointerHandler<T>(
        this T element,
        Action<PointerEvent, PointerEventPass, Size>? handler = null,
        Action? cancelled = null) where T : Element =>
        With(element, new PointerHandlerElement(handler) { Cancelled = cancelled });

    public static T FocusRequester<T>(this T element, FocusRequester requester) where T : Element =>
        With(element, new FocusRequesterElement(requester));

    public static T FocusProperties<T>(this T element, Action<FocusProperties> configure) where T : Element =>
        With(element, new FocusPropertiesElement(configure));

    public static T FocusGroup<T>(this T element) where T : Element =>
        With(element, FocusGroupElement.Instance);

    public static T OnFocusEvent<T>(this T element, Action<FocusState> handler) where T : Element =>
        With(element, new FocusEventElement(handler));

    public static T BringIntoViewRequester<T>(this T element, BringIntoViewRequester requester) where T : Element =>
        With(element, Modifier.Empty.BringIntoViewRequester(requester));

    /// <summary>把“挂载即按对齐定位到指定项”挂到虚拟列表元素上（列表级定位，虚拟化友好）：
    /// 元素首次量测时登记一次，配置（索引/对齐）不变不重触发。</summary>
    public static T BringItemIntoView<T>(this T element, int index, ScrollAlignment alignment) where T : Element =>
        With(element, Modifier.Empty.BringItemIntoView(index, alignment));

    /// <summary>右键菜单附加（WinUI <c>ContextFlyout</c> 对等形态）：菜单挂到元素本身（无包装层），
    /// 次键松开在点击点弹出、菜单项点击后关闭；开关状态住配对锚点节点（见 ContextMenuModifierNode）。
    /// 对照 Compose 的 ContextMenuArea（内部亦包 Box，此处连那一层也省——同 Modifier 链即附加属性）。</summary>
    public static T ContextMenu<T>(
        this T element, IReadOnlyList<Element> items, bool enabled = true,
        FlyoutPlacementMode placement = FlyoutPlacementMode.Top) where T : Element
    {
        var link = new ContextMenuLink();
        // 渲染期读脉冲建立观察：节点开关（脉冲递增）由此排程重组，协调器再据节点开态同步内容。
        _ = link.Pulse.Value;
        var decorated = ControlRenders.BuildContextMenuSurface(items, link.Close);
        var anchored = With(element, new PopupAnchorElement
        {
            Content = decorated,
            IsOpen = false,
            OpenManagedByNode = true,
            IsLightDismissEnabled = true,
            OnDismissRequest = link.Close,
            PlacementMode = placement,
            DecorationInsets = ThemeShadow.WindowedPopupExtent,
            EntranceSlide = true,
        });
        return With(anchored, new ContextMenuElement { Enabled = enabled, Link = link });
    }

    public static T Transition<T>(this T element, Transition transition, AnimationSpec<float>? animation = null) where T : Element =>
        With(element, new TransitionElement(transition, animation));

    public static T CompositionRef<T>(this T element, CompositionRef reference) where T : Element =>
        With(element, new CompositionRefElement(reference));

    /// <summary>子项自身对齐（元素版）：声明本元素在父槽位内的对齐；单轴可空表示该轴按父容器规则回退。</summary>
    public static T Align<T>(
        this T element, HorizontalAlignment? horizontal = null, VerticalAlignment? vertical = null) where T : Element =>
        With(element, new AlignElement(horizontal, vertical));

    public static T AlignLeft<T>(this T element) where T : Element => element.Align(HorizontalAlignment.Left);
    public static T AlignRight<T>(this T element) where T : Element => element.Align(HorizontalAlignment.Right);
    public static T AlignCenterHorizontal<T>(this T element) where T : Element => element.Align(HorizontalAlignment.Center);
    public static T AlignTop<T>(this T element) where T : Element => element.Align(vertical: VerticalAlignment.Top);
    public static T AlignBottom<T>(this T element) where T : Element => element.Align(vertical: VerticalAlignment.Bottom);
    public static T AlignCenterVertical<T>(this T element) where T : Element => element.Align(vertical: VerticalAlignment.Center);

    /// <summary>Row/Column 子项主轴权重（元素版，对应 Compose 的 RowScope/ColumnScope.weight）。</summary>
    public static T Weight<T>(this T element, float weight = 1, bool fill = true) where T : Element =>
        With(element, new WeightElement(weight, fill));

    /// <summary>Grid 子项定位（元素版，对应 WinUI Grid.Row/Column 附加属性）。</summary>
    public static T GridCell<T>(
        this T element, int row = 0, int column = 0, int rowSpan = 1, int columnSpan = 1) where T : Element =>
        With(element, new GridCellElement(row, column, rowSpan, columnSpan));
}
