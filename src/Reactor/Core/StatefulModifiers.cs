using System;

namespace Reactor.Core;

/// <summary>
/// 状态背景填充节点（对应 Compose 的 <c>Modifier.background(color, shape)</c> 的状态版）：
/// 颜色由解析委托按 <see cref="VisualState"/>（主题+交互快照+启用态）决定，绘制期读 source 快照自动重绘。
/// 组装层（控件工厂或用户代码）给出颜色规则，节点本身通用、不认识任何控件。
/// </summary>
public sealed class StatefulBackgroundModifierNode : DrawModifierNode
{
    /// <summary>交互状态来源（为空则悬停/按下/聚焦皆假）。</summary>
    public InteractionSource? Source { get; set; }

    /// <summary>颜色解析委托；返回 null 表示不填充。</summary>
    public Func<VisualState, Color?>? ColorResolver { get; set; }

    /// <summary>启用态（解析器入参；禁用时由规则决定灰显色）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>圆角（对应 WinUI ControlCornerRadius=4 等模板值）。</summary>
    public CornerRadius Radius { get; set; }

    /// <summary>填充范围选择器（把整块边界收成子矩形，如 Tab 的底部指示条）；为空则整块。</summary>
    public Func<Rect, Rect>? BoundsSelector { get; set; }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        if (ColorResolver is not null)
        {
            var theme = ThemeAmbient.Current;
            var state = Source?.CaptureState(theme, Enabled) ?? new VisualState(false, false, false, Enabled, theme);
            if (ColorResolver(state) is { } color)
            {
                var bounds = BoundsSelector?.Invoke(scope.SpaceBounds) ?? scope.SpaceBounds;
                scope.Fill(bounds, Radius, color);
            }
        }

        next(scope);
    }
}

/// <summary><see cref="StatefulBackgroundModifierNode"/> 的不可变描述符。</summary>
public sealed class StatefulBackgroundElement : ModifierNodeElement<StatefulBackgroundModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public StatefulBackgroundElement(Func<VisualState, Color?>? colorResolver = null)
    {
        ColorResolver = colorResolver;
    }

    public Func<VisualState, Color?>? ColorResolver { get; }

    public InteractionSource? Source { get; init; }

    public bool Enabled { get; init; } = true;

    public CornerRadius Radius { get; init; }

    public Func<Rect, Rect>? BoundsSelector { get; init; }

    protected override StatefulBackgroundModifierNode Create() => new()
    {
        Source = Source,
        ColorResolver = ColorResolver,
        Enabled = Enabled,
        Radius = Radius,
        BoundsSelector = BoundsSelector,
    };

    protected override void Update(StatefulBackgroundModifierNode node)
    {
        node.Source = Source;
        node.ColorResolver = ColorResolver;
        node.Enabled = Enabled;
        node.Radius = Radius;
        node.BoundsSelector = BoundsSelector;
    }

    public override bool Equals(object? obj) =>
        obj is StatefulBackgroundElement other &&
        Equals(other.ColorResolver, ColorResolver) &&
        ReferenceEquals(other.Source, Source) &&
        other.Enabled == Enabled &&
        other.Radius.Equals(Radius) &&
        Equals(other.BoundsSelector, BoundsSelector);

    public override int GetHashCode() => HashCode.Combine(ColorResolver, Source, Enabled, Radius, BoundsSelector);
}

/// <summary>
/// 状态边框描边节点（对应 Compose 的 <c>Modifier.border</c> 的状态版）：画笔色由解析委托决定，
/// 支持内缩（默认描边双线等模板效果靠两个边框节点叠加）。
/// </summary>
public sealed class StatefulBorderModifierNode : DrawModifierNode
{
    /// <summary>交互状态来源（为空则三态皆假）。</summary>
    public InteractionSource? Source { get; set; }

    /// <summary>颜色解析委托；返回 null 表示不描边。</summary>
    public Func<VisualState, Color?>? ColorResolver { get; set; }

    /// <summary>启用态（解析器入参）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>线宽（模板口径 1）。</summary>
    public double Width { get; set; } = 1;

    /// <summary>描边圆角。</summary>
    public CornerRadius Radius { get; set; }

    /// <summary>向内收缩量（双描边时内层边框用）。</summary>
    public double Inset { get; set; }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        if (ColorResolver is not null && Width > 0)
        {
            var theme = ThemeAmbient.Current;
            var state = Source?.CaptureState(theme, Enabled) ?? new VisualState(false, false, false, Enabled, theme);
            if (ColorResolver(state) is { } color)
            {
                var bounds = Inset > 0
                    ? scope.SpaceBounds.Deflate(new Thickness(Inset, Inset, Inset, Inset))
                    : scope.SpaceBounds;
                var radius = Inset > 0
                    ? CornerRadius.All(Math.Max(0, Radius.TopLeft - Inset))
                    : Radius;
                scope.Stroke(bounds, radius, color, Width);
            }
        }

        next(scope);
    }
}

/// <summary><see cref="StatefulBorderModifierNode"/> 的不可变描述符。</summary>
public sealed class StatefulBorderElement : ModifierNodeElement<StatefulBorderModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public StatefulBorderElement(Func<VisualState, Color?>? colorResolver = null)
    {
        ColorResolver = colorResolver;
    }

    public Func<VisualState, Color?>? ColorResolver { get; }

    public InteractionSource? Source { get; init; }

    public bool Enabled { get; init; } = true;

    public double Width { get; init; } = 1;

    public CornerRadius Radius { get; init; }

    public double Inset { get; init; }

    protected override StatefulBorderModifierNode Create() => new()
    {
        Source = Source,
        ColorResolver = ColorResolver,
        Enabled = Enabled,
        Width = Width,
        Radius = Radius,
        Inset = Inset,
    };

    protected override void Update(StatefulBorderModifierNode node)
    {
        node.Source = Source;
        node.ColorResolver = ColorResolver;
        node.Enabled = Enabled;
        node.Width = Width;
        node.Radius = Radius;
        node.Inset = Inset;
    }

    public override bool Equals(object? obj) =>
        obj is StatefulBorderElement other &&
        Equals(other.ColorResolver, ColorResolver) &&
        ReferenceEquals(other.Source, Source) &&
        other.Enabled == Enabled &&
        other.Width == Width &&
        other.Radius.Equals(Radius) &&
        other.Inset == Inset;

    public override int GetHashCode() => HashCode.Combine(ColorResolver, Source, Enabled, Width, Radius, Inset);
}

/// <summary>
/// WinUI 焦点双环绘制节点（视觉件）：焦点时外层 1px 外框 + 内层 1px 边框（主题 FocusStroke 两色），
/// 圆角随 <see cref="UiTheme.ControlCornerRadius"/>。焦点来源：显式探针委托优先，其次 source 快照，
/// 再次同节点钉住的 <see cref="Focusable"/>。
/// </summary>
public sealed class FocusRingModifierNode : DrawModifierNode
{
    /// <summary>交互状态来源（读其聚焦快照）。</summary>
    public InteractionSource? Source { get; set; }

    /// <summary>焦点探针（多焦点目标场景，如双拇指任一聚焦即亮环）；优先于 source 与同链 Focusable。</summary>
    public Func<bool>? FocusedProbe { get; set; }

    // 任一为真即亮环（探针/来源键盘快照/同链 Focusable 键盘位三路任一命中）：显式来源与同链 Focusable
    // 来源被错配时（如流式 API 只给了来源、节点侧是另一份），短路的 ?? 链会让假值吞掉真值使环永不亮。
    // 只有键盘焦点亮环；探针须返回键盘口径（双拇指任一键盘聚焦）。
    bool IsKeyboardFocused =>
        FocusedProbe?.Invoke() == true ||
        Source?.IsKeyboardFocused == true ||
        Host?.Modifiers.Find<Focusable>()?.IsKeyboardFocused == true;

    public override void Draw(DrawScope scope, DrawNext next)
    {
        if (IsKeyboardFocused)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var radius = CornerRadius.All(UiTheme.ControlCornerRadius);
            scope.Stroke(bounds.Inflate(Thickness.All(1)), CornerRadius.All(UiTheme.ControlCornerRadius + 1), theme.FocusStrokeColorOuter, 1);
            scope.Stroke(bounds, radius, theme.FocusStrokeColorInner, 1);
        }

        next(scope);
    }
}

/// <summary><see cref="FocusRingModifierNode"/> 的不可变描述符（单例模式同 FocusGroup）。</summary>
public sealed class FocusRingElement : ModifierNodeElement<FocusRingModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public static readonly FocusRingElement Instance = new();

    public FocusRingElement()
    {
    }

    public InteractionSource? Source { get; init; }

    /// <summary>焦点探针（多焦点目标场景）；非空时优先于 Source 与同链 Focusable。</summary>
    public Func<bool>? FocusedProbe { get; init; }

    protected override FocusRingModifierNode Create() => new() { Source = Source, FocusedProbe = FocusedProbe };

    protected override void Update(FocusRingModifierNode node)
    {
        node.Source = Source;
        node.FocusedProbe = FocusedProbe;
    }

    public override bool Equals(object? obj) =>
        obj is FocusRingElement other && ReferenceEquals(other.Source, Source)
        && Equals(other.FocusedProbe, FocusedProbe);

    public override int GetHashCode() => HashCode.Combine(Source, FocusedProbe);
}

/// <summary>
/// 通用键盘激活节点（功能件）：焦点后 Space/Enter 触发回调，禁用时不触发也不消费。
/// 取代各控件手写的 Key 兄弟类（Button/Tab/MenuItem/Toggle 共用）。
/// </summary>
public sealed class KeyActivateModifierNode : KeyInputModifierNode
{
    /// <summary>是否可操作（禁用时不触发）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>激活回调（点击路径与键盘路径共用同一触发口径由组装层保证）。</summary>
    public Action? Callback { get; set; }

    /// <summary>组装层状态持有者（纯数据对象，供按节点回找句柄，如浮层默认按钮解析；节点不解释其类型）。</summary>
    internal object? Holder { get; set; }

    public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass)
    {
        if (pass != KeyEventPass.Main ||
            keyEvent.Type != KeyEventType.KeyDown ||
            keyEvent.Key is not (Key.Space or Key.Enter) ||
            !Enabled)
        {
            return false;
        }

        Callback?.Invoke();
        return true;
    }
}

/// <summary><see cref="KeyActivateModifierNode"/> 的不可变描述符。</summary>
public sealed class KeyActivateElement : ModifierNodeElement<KeyActivateModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public KeyActivateElement(Action? callback = null)
    {
        Callback = callback;
    }

    public Action? Callback { get; }

    public bool Enabled { get; init; } = true;

    /// <summary>状态持有者回挂（供组装层按节点找回状态对象，同钉住节点的 Holder 口径）。</summary>
    public object? Holder { get; init; }

    protected override KeyActivateModifierNode Create() => new() { Enabled = Enabled, Callback = Callback, Holder = Holder };

    protected override void Update(KeyActivateModifierNode node)
    {
        node.Enabled = Enabled;
        node.Callback = Callback;
        node.Holder = Holder;
    }

    public override bool Equals(object? obj) =>
        obj is KeyActivateElement other && Equals(other.Callback, Callback) && other.Enabled == Enabled
        && ReferenceEquals(other.Holder, Holder);

    public override int GetHashCode() => HashCode.Combine(Callback, Enabled, Holder);
}

/// <summary>
/// 通用键盘处理器节点（功能件）：把键盘事件转发给组装层给出的委托并回传是否消费。
/// 方向键步进（Slider）、翻页键（滚动容器）等非“激活”键逻辑住在状态对象方法里，节点只做派发。
/// </summary>
public sealed class KeyHandlerModifierNode : KeyInputModifierNode
{
    /// <summary>键盘事件处理委托（与 <see cref="KeyInputModifierNode.OnKeyEvent"/> 同参同回）。</summary>
    public Func<KeyEvent, KeyEventPass, bool>? Handler { get; set; }

    public override bool OnKeyEvent(KeyEvent keyEvent, KeyEventPass pass) =>
        Handler?.Invoke(keyEvent, pass) ?? false;
}

/// <summary><see cref="KeyHandlerModifierNode"/> 的不可变描述符。</summary>
public sealed class KeyHandlerElement : ModifierNodeElement<KeyHandlerModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public KeyHandlerElement(Func<KeyEvent, KeyEventPass, bool>? handler = null)
    {
        Handler = handler;
    }

    public Func<KeyEvent, KeyEventPass, bool>? Handler { get; }

    protected override KeyHandlerModifierNode Create() => new() { Handler = Handler };

    protected override void Update(KeyHandlerModifierNode node) => node.Handler = Handler;

    public override bool Equals(object? obj) =>
        obj is KeyHandlerElement other && Equals(other.Handler, Handler);

    public override int GetHashCode() => Handler?.GetHashCode() ?? 0;
}

/// <summary>
/// 通用指针处理器节点（功能件）：把指针事件转发给组装层给出的委托，节点本身不认识任何控件。
/// 控件的拖动/翻页/连发等功能逻辑住在状态对象的委托里（普通对象方法），节点只做派发与取消转发。
/// </summary>
public sealed class PointerHandlerModifierNode : PointerInputModifierNode
{
    /// <summary>指针事件处理委托（与 <see cref="PointerInputModifierNode.OnPointerEvent"/> 同参）。</summary>
    public Action<PointerEvent, PointerEventPass, Size>? Handler { get; set; }

    /// <summary>指针链取消通知（与 <see cref="PointerInputModifierNode.OnCancelPointerInput"/> 同步）。</summary>
    public Action? Cancelled { get; set; }

    public override void OnPointerEvent(PointerEvent pointerEvent, PointerEventPass pass, Size size) =>
        Handler?.Invoke(pointerEvent, pass, size);

    public override void OnCancelPointerInput() => Cancelled?.Invoke();
}

/// <summary><see cref="PointerHandlerModifierNode"/> 的不可变描述符。</summary>
public sealed class PointerHandlerElement : ModifierNodeElement<PointerHandlerModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public PointerHandlerElement(Action<PointerEvent, PointerEventPass, Size>? handler = null)
    {
        Handler = handler;
    }

    public Action<PointerEvent, PointerEventPass, Size>? Handler { get; }

    public Action? Cancelled { get; init; }

    protected override PointerHandlerModifierNode Create() => new() { Handler = Handler, Cancelled = Cancelled };

    protected override void Update(PointerHandlerModifierNode node)
    {
        node.Handler = Handler;
        node.Cancelled = Cancelled;
    }

    public override bool Equals(object? obj) =>
        obj is PointerHandlerElement other && Equals(other.Handler, Handler) && Equals(other.Cancelled, Cancelled);

    public override int GetHashCode() => HashCode.Combine(Handler, Cancelled);
}

/// <summary>
/// 通用自定义绘制节点（视觉件，内部专用）：绘制与量测都走组装层给出的委托，状态住在工厂持有的纯状态对象里
/// （经 <see cref="Holder"/> 暴露给测试/更新路径查找）。用于 Toggle/Slider/Scrollbar/Progress 这类
/// 自定义几何控件——它们的绘制代码以委托形式留在组装层，节点本身不再按控件分门别类。
/// 钉在链首（最外）时绘制空间为整块边界。
/// </summary>
internal sealed class CustomDrawModifierNode : LayoutModifierNode
{
    /// <summary>状态持有对象（工厂创建、测试断言终点用；节点不解释其类型）。</summary>
    public object? Holder { get; set; }

    /// <summary>绘制委托（在外层空间执行；末尾自动继续内层绘制）。</summary>
    public Action<DrawScope>? DrawAction { get; set; }

    /// <summary>内容后绘制委托（内层绘制完成后执行，如越界发光叠层）。</summary>
    public Action<DrawScope>? DrawAfterAction { get; set; }

    /// <summary>量测委托；为空则直通内容量测结果。</summary>
    public Func<MeasureScope, Measurable, Constraints, MeasureResult>? MeasureAction { get; set; }

    public override MeasureResult Measure(MeasureScope scope, Measurable content, Constraints constraints)
    {
        if (MeasureAction is not null)
            return MeasureAction(scope, content, constraints);

        var placeable = content.Measure(constraints);
        // 排列尺寸全额转发给内层（本层不改变尺寸；旧式 Place 会把内层重置回期望尺寸）。
        return scope.Layout(placeable.Width, placeable.Height, s => s.Arrange(
            placeable, 0, 0, new Size(s.ParentWidth, s.ParentHeight)));
    }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        DrawAction?.Invoke(scope);
        next(scope);
        DrawAfterAction?.Invoke(scope);
    }
}

/// <summary><see cref="Modifier"/> 的自定义绘制扩展（第一方与第三方控件共用同一入口）：把绘制/量测委托挂进链，节点本身保持内部。</summary>
public static class ModifierCustomDrawExtensions
{
    /// <summary>
    /// 在链上追加自定义绘制节：<paramref name="holder"/> 为状态回挂（可空，供按节点反查状态），
    /// <paramref name="draw"/> 在绘制期执行（读交互快照自动失效重绘），<paramref name="measure"/> 接管量测（为空直通内容）。
    /// 委托须稳定引用（状态对象的方法或一次性构造的委托字段），描述符按引用与委托相等判定复用。
    /// </summary>
    public static Modifier CustomDraw(
        this Modifier modifier,
        object? holder,
        Action<DrawScope>? draw = null,
        Func<MeasureScope, Measurable, Constraints, MeasureResult>? measure = null,
        Action<DrawScope>? drawAfter = null) =>
        modifier.Then(new CustomDrawElement(holder, draw, measure, drawAfter));
}

/// <summary>
/// <see cref="CustomDrawModifierNode"/> 的不可变描述符：携带状态持有者与绘制/量测委托，
/// 供声明层组件把自绘控件拼成普通元素树（状态对象须稳定、委托须稳定引用，相等性按引用与委托相等判定）。
/// </summary>
internal sealed class CustomDrawElement : ModifierNodeElement<CustomDrawModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public CustomDrawElement(
        object? holder,
        Action<DrawScope>? drawAction = null,
        Func<MeasureScope, Measurable, Constraints, MeasureResult>? measureAction = null,
        Action<DrawScope>? drawAfterAction = null)
    {
        Holder = holder;
        DrawAction = drawAction;
        MeasureAction = measureAction;
        DrawAfterAction = drawAfterAction;
    }

    public object? Holder { get; }

    public Action<DrawScope>? DrawAction { get; }

    public Func<MeasureScope, Measurable, Constraints, MeasureResult>? MeasureAction { get; }

    public Action<DrawScope>? DrawAfterAction { get; }

    protected override CustomDrawModifierNode Create() => new()
    {
        Holder = Holder,
        DrawAction = DrawAction,
        MeasureAction = MeasureAction,
        DrawAfterAction = DrawAfterAction,
    };

    protected override void Update(CustomDrawModifierNode node)
    {
        node.Holder = Holder;
        node.DrawAction = DrawAction;
        node.MeasureAction = MeasureAction;
        node.DrawAfterAction = DrawAfterAction;
    }

    public override bool Equals(object? obj) =>
        obj is CustomDrawElement other &&
        ReferenceEquals(other.Holder, Holder) &&
        Equals(other.DrawAction, DrawAction) &&
        Equals(other.MeasureAction, MeasureAction) &&
        Equals(other.DrawAfterAction, DrawAfterAction);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Holder);
        hash.Add(DrawAction);
        hash.Add(MeasureAction);
        hash.Add(DrawAfterAction);
        return hash.ToHashCode();
    }
}
