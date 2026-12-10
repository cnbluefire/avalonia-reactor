using System;
using System.Numerics;
using Reactor.Core;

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

    public static Modifier GraphicsLayer(
        this Modifier modifier,
        double opacity = 1,
        Matrix3x2? transform = null,
        TransformOrigin transformOrigin = default,
        LayerCachePolicy cachePolicy = LayerCachePolicy.None,
        AnimationSpec<float>? animation = null) =>
        modifier.Then(new GraphicsLayerElement(opacity, transform, transformOrigin, cachePolicy, animation));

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

    public static T GraphicsLayer<T>(
        this T element,
        double opacity = 1,
        Matrix3x2? transform = null,
        TransformOrigin transformOrigin = default,
        LayerCachePolicy cachePolicy = LayerCachePolicy.None,
        AnimationSpec<float>? animation = null) where T : Element =>
        With(element, new GraphicsLayerElement(opacity, transform, transformOrigin, cachePolicy, animation));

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

    public static T Transition<T>(this T element, Transition transition, AnimationSpec<float>? animation = null) where T : Element =>
        With(element, new TransitionElement(transition, animation));

    public static T CompositionRef<T>(this T element, CompositionRef reference) where T : Element =>
        With(element, new CompositionRefElement(reference));
}
