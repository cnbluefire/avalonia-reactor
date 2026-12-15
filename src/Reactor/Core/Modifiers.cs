using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;

namespace Reactor.Core;

public delegate void DrawNext(DrawScope scope);

/// <summary>测量阶段传给节点和布局策略的上下文。</summary>
public sealed class MeasureContext
{
    public AvaloniaTextShaper? TextShaper { get; init; }

    public double Density { get; init; } = 1;

    public LayoutDirection LayoutDirection { get; init; } = LayoutDirection.Ltr;
}

/// <summary>摆放阶段的上下文。</summary>
public sealed class PlacementContext
{
    public double Density { get; init; } = 1;

    public LayoutDirection LayoutDirection { get; init; } = LayoutDirection.Ltr;
}

/// <summary>
/// 挂在节点上的一段行为。默认什么都不做，只把绘制调用转给下一个。
/// 顺序就是语义：先加的在外层，后加的在内层。
/// 命中不再走 modifier 链，而是由 PointerInputModifierNode 参与命中路径。
///
/// 它对应 Compose 的 <c>Modifier.Node</c>：是**可变**的运行时对象，由
/// <see cref="Modifier"/> 描述符创建，并跟随节点的挂载/卸载走
/// <see cref="OnAttach"/> / <see cref="OnDetach"/>；同一个描述符更新时用
/// <see cref="Reset"/> 重置可复用状态。
/// </summary>
public abstract class ModifierNode
{
    /// <summary>当前挂载的节点；未挂载为 null。对应 Compose 的 <c>Modifier.Node.node</c>。</summary>
    internal Node? Host { get; private set; }

    internal void Attach(Node node)
    {
        if (ReferenceEquals(Host, node))
            return;

        if (Host is not null)
            Detach();

        Host = node;
        OnAttach();
    }

    internal void Detach()
    {
        if (Host is null)
            return;

        OnDetach();
        Host = null;
    }

    /// <summary>第一次挂到节点上时调用。Compose 用来注册观察者、失效回调。</summary>
    protected virtual void OnAttach()
    {
    }

    /// <summary>从节点上摘除时调用。Compose 用来释放观察者、取消回调。</summary>
    protected virtual void OnDetach()
    {
    }

    /// <summary>描述符更新时重置可复用状态。默认不做任何事。</summary>
    public virtual void Reset()
    {
    }

    public virtual void Draw(DrawScope scope, DrawNext next) => next(scope);
}

/// <summary>只参与绘制阶段的 modifier。对应 Compose 的 <c>DrawModifierNode</c>。</summary>
public abstract class DrawModifierNode : ModifierNode
{
}

/// <summary>
/// 只参与测量/定位的 modifier。对应 Compose 的 <c>LayoutModifierNode</c>。
///
/// 它包裹节点的“内容”（MeasurePolicy 或叶子测量结果）：<see cref="Measure"/> 收到一个
/// 代表内层的 <see cref="Measurable"/>，可以缩小约束、改变结果尺寸，并通过
/// <see cref="MeasureScope.Layout"/> 的摆放闭包决定内层放在哪里。
/// <see cref="ModifierChain"/> 里第一个 layout modifier 在最外层。
/// </summary>
public abstract class LayoutModifierNode : ModifierNode
{
    public abstract MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints);

}

/// <summary>只在语义树里产生信息的 modifier。对应 Compose 的 <c>SemanticsModifierNode</c>。</summary>
public abstract class SemanticsModifierNode : ModifierNode
{
    /// <summary>这个 modifier 提供的语义配置；由 <see cref="SemanticsOwner"/> 汇总。</summary>
    public abstract SemanticsConfiguration Configuration { get; }
}

/// <summary>参与焦点链的 modifier。对应 Compose 的 <c>FocusTargetNode</c> 一类。</summary>
public abstract class FocusModifierNode : ModifierNode
{
}

/// <summary>修饰描述符的同步快检标志位。HasDelegates 表示该描述符携带委托字段，
/// 同步复用时必须刷新字段（不能用相等短路跳过）。</summary>
[Flags]
public enum ModifierTraits
{
    None = 0,

    /// <summary>携带委托字段（回调/解析器/探针等），复用时必须 Update 刷新。</summary>
    HasDelegates = 1 << 0,
}

/// <summary>
/// 不可变的 modifier 描述符。对应 Compose 的 <c>Modifier</c>：它只描述“想要什么”，
/// 本身不持有运行时状态；真正的行为在 <see cref="ModifierNode"/> 里。
///
/// 用 <see cref="Then"/> 串联，顺序和 Compose 一样：先调用的在外层。
/// 声明层把描述符交给节点的 <see cref="ModifierChain.Set"/>，由后者按顺序
/// 创建/复用运行时节点。
/// </summary>
public abstract class Modifier
{
    /// <summary>空链。加到空链上等价于什么都不加。</summary>
    public static readonly Modifier Empty = EmptyModifier.Instance;

    /// <summary>同步快检标志位（见 <see cref="ModifierTraits"/>）。</summary>
    public virtual ModifierTraits Traits => ModifierTraits.None;

    /// <summary>是否携带委托字段（复用时必须刷新，见 <see cref="ModifierTraits.HasDelegates"/>）。</summary>
    public bool HasDelegates => Traits.HasFlag(ModifierTraits.HasDelegates);

    public Modifier Then(Modifier next)
    {
        ArgumentNullException.ThrowIfNull(next);

        if (next is EmptyModifier)
            return this;

        if (this is EmptyModifier)
            return next;

        return new CombinedModifier(this, next);
    }

    /// <summary>把链摊平成“最外层到最内层”的描述符列表。</summary>
    internal abstract void Collect(List<Modifier> output);

    /// <summary>创建一个新的运行时节点。</summary>
    internal abstract ModifierNode CreateNode();

    /// <summary>运行时节点类型。用于复用同位置的旧节点。</summary>
    internal abstract Type NodeType { get; }

    /// <summary>把描述符的新参数写进已存在的运行时节点。</summary>
    internal virtual void UpdateNode(ModifierNode node)
    {
    }

    /// <summary>
    /// 预置实例元素的指定实例（ExistingNode 模式：Create 直接返回该实例）；
    /// 普通元素为 null。链复用同位置旧节点时，若新元素指定了不同的预置实例，
    /// 必须换实例而非复用+Update——预置实例携带元素所有者的状态
    ///（如 Focusable 的焦点态、InteractionSource），复用旧实例会把状态串到错误元素上，
    /// 甚至在两条修饰链中同时出现同一实例（双焦点等树外 bug）。
    /// </summary>
    internal virtual ModifierNode? PreferredInstance => null;
}

/// <summary>两个描述符串联。它只在 <see cref="Modifier.Then"/> 内部出现。</summary>
internal sealed class CombinedModifier : Modifier
{
    private readonly Modifier _first;
    private readonly Modifier _second;

    public CombinedModifier(Modifier first, Modifier second)
    {
        _first = first;
        _second = second;
    }

    internal override void Collect(List<Modifier> output)
    {
        _first.Collect(output);
        _second.Collect(output);
    }

    internal override ModifierNode CreateNode() =>
        throw new InvalidOperationException("组合描述符必须先摊平再创建节点。");

    internal override Type NodeType =>
        throw new InvalidOperationException("组合描述符必须先摊平再读取节点类型。");
}

/// <summary>空链的内部实现。</summary>
internal sealed class EmptyModifier : Modifier
{
    public static readonly EmptyModifier Instance = new();

    private EmptyModifier()
    {
    }

    internal override void Collect(List<Modifier> output)
    {
    }

    internal override ModifierNode CreateNode() =>
        throw new InvalidOperationException("空描述符没有运行时节点。");

    internal override Type NodeType =>
        throw new InvalidOperationException("空描述符没有运行时节点类型。");
}

/// <summary>
/// “描述符 ↔ 运行时节点”的桥。对应 Compose 的 <c>ModifierNodeElement&lt;T&gt;</c>：
/// 一个不可变描述符负责创建节点，并在下次更新时把新参数写进同一个节点。
/// </summary>
public abstract class ModifierNodeElement<TNode> : Modifier
    where TNode : ModifierNode
{
    internal sealed override void Collect(List<Modifier> output) => output.Add(this);

    internal sealed override ModifierNode CreateNode() => Create();

    internal sealed override Type NodeType => typeof(TNode);

    internal sealed override void UpdateNode(ModifierNode node) => Update((TNode)node);

    protected abstract TNode Create();

    protected abstract void Update(TNode node);
}

/// <summary>
/// 有序 modifier 列表。负责把链式调用折叠成一次调用。
///
/// 它有两条入口：
/// <list type="bullet">
/// <item><see cref="Add"/> / <see cref="Insert"/> 直接挂一个已存在的运行时节点，供命令式代码和测试使用；</item>
/// <item><see cref="Set"/> 接收不可变 <see cref="Modifier"/> 描述符，按顺序创建或复用运行时节点，供声明层使用。</item>
/// </list>
/// 节点每次挂上/摘下都会触发 <see cref="ModifierNode.Attach"/> / <see cref="ModifierNode.Detach"/>。
/// </summary>
public sealed class ModifierChain : IReadOnlyList<ModifierNode>
{
    private readonly Node _owner;
    private readonly List<Entry> _items = new();

    internal ModifierChain(Node owner)
    {
        _owner = owner;
    }

    public int Count => _items.Count;

    public ModifierNode this[int index] => _items[index].Node;

    public void Add(ModifierNode modifier) => Insert(_items.Count, modifier);

    /// <summary>
    /// 挂一个内部节点：<see cref="Set"/> 重建链时保留它（相对顺序不变，始终在描述符节点之前）。
    /// 供节点自身的基础设施使用（如滚动容器的裁剪与拖动节点），不走描述符相等比对。
    /// </summary>
    public void AddPinned(ModifierNode modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        modifier.Attach(_owner);
        _items.Add(new Entry(null, modifier, Pinned: true));
        _owner.InvalidateMeasure();
    }

    /// <summary>挂钉但不失效量测（仅绘制）：钉住的是纯元数据（如集合项语义）时用——
    /// 量测中途挂钉若失效量测，刚测好的本节点会被打回失效，且后续根量测缓存可能吞掉重测。</summary>
    public void AddPinnedWithoutMeasureInvalidation(ModifierNode modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        modifier.Attach(_owner);
        _items.Add(new Entry(null, modifier, Pinned: true));
        _owner.InvalidateDraw();
    }

    public void Insert(int index, ModifierNode modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        if (index < 0 || index > _items.Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        modifier.Attach(_owner);
        _items.Insert(index, new Entry(null, modifier));
        _owner.InvalidateMeasure();
    }

    public bool Remove(ModifierNode modifier)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (!ReferenceEquals(_items[i].Node, modifier))
                continue;

            _items.RemoveAt(i);
            modifier.Detach();
            _owner.InvalidateMeasure();
            return true;
        }

        return false;
    }

    public void Clear()
    {
        foreach (var entry in _items)
            entry.Node.Detach();

        _items.Clear();
        _owner.InvalidateMeasure();
    }

    /// <summary>
    /// 用不可变描述符重建链。和 Compose 一样优先复用运行时节点：
    /// 同位置、同类型（含同一预置实例）一律 <see cref="Modifier.UpdateNode"/> 刷新字段、不再 Reset
    /// （偏写描述符的字面清场收在各自 Update 内，如 VisualProperties）；仅结构变化
    ///（类型或预置实例变化）才建新节点。描述符相等且无委托时完全跳过，手势/动画瞬态不动；
    /// 带委托描述符即使相等也必 Update（刷新闭包字段）。
    /// </summary>
    public void Set(Modifier modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);

        var descriptors = new List<Modifier>();
        modifier.Collect(descriptors);

        // 钉住的内部节点不参与描述符比对：原样保留在链首，描述符只对动态后缀重建。
        var dynamic = new List<Entry>(_items.Count);
        foreach (var entry in _items)
        {
            if (!entry.Pinned)
                dynamic.Add(entry);
        }

        var rebuilt = new List<Entry>(descriptors.Count);
        var changed = descriptors.Count != dynamic.Count;
        for (var i = 0; i < descriptors.Count; i++)
        {
            var element = descriptors[i];
            Modifier? existingElement = null;
            ModifierNode? existingNode = null;
            if (i < dynamic.Count)
            {
                existingElement = dynamic[i].Element;
                existingNode = dynamic[i].Node;
            }

            if (existingNode is not null && existingNode.GetType() == element.NodeType)
            {
                // 预置实例已变更（ExistingNode 模式）：旧实例属于旧元素、不得复用+Update，
                // 走创建路径取指定实例；旧条目不进 rebuilt，由尾部清理统一摘除。
                if (element.PreferredInstance is { } preferred &&
                    !ReferenceEquals(preferred, existingNode))
                {
                    var replacement = element.CreateNode();
                    replacement.Attach(_owner);
                    rebuilt.Add(new Entry(element, replacement));
                    changed = true;
                    continue;
                }

                if (!element.Equals(existingElement))
                {
                    element.UpdateNode(existingNode);
                    changed = true;
                }
                else if (element.HasDelegates)
                {
                    // 带委托的描述符: 身份相等也必须刷新字段(最新闭包), 但不 Reset、不标脏——
                    // 委托替换不影响量测, 节点内部状态(按下追踪等)也不因相等而失效。
                    element.UpdateNode(existingNode);
                }

                rebuilt.Add(new Entry(element, existingNode));
                continue;
            }

            var node = element.CreateNode();
            node.Attach(_owner);
            rebuilt.Add(new Entry(element, node));
            changed = true;
        }

        var reused = new HashSet<ModifierNode>();
        foreach (var entry in rebuilt)
            reused.Add(entry.Node);

        foreach (var old in dynamic)
        {
            if (!reused.Contains(old.Node))
            {
                old.Node.Detach();
                changed = true;
            }
        }

        if (!changed)
            return;

        var pinned = new List<Entry>(_items.Count);
        foreach (var entry in _items)
        {
            if (entry.Pinned)
                pinned.Add(entry);
        }

        _items.Clear();
        _items.AddRange(pinned);
        _items.AddRange(rebuilt);
        _owner.InvalidateMeasure();
    }

    public void Draw(DrawScope scope, DrawNext core)
    {
        var next = core;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var modifier = _items[i].Node;
            var inner = next;

            if (modifier is LayoutModifierNode layout)
            {
                next = s => DrawWithLayoutSpace(s, layout, inner);
                continue;
            }

            next = s => modifier.Draw(s, inner);
        }

        next(scope);
    }

    /// <summary>
    /// 穿过 layout modifier 时，把内层绘制切到它的内容空间。
    /// modifier 自己的绘制（如果它同时覆写了 <see cref="ModifierNode.Draw"/>）
    /// 仍留在外层空间，只有 <c>next</c> 看到内容空间。
    /// </summary>
    private void DrawWithLayoutSpace(DrawScope scope, LayoutModifierNode modifier, DrawNext inner)
    {
        var coordinator = _owner.FindLayoutCoordinator(modifier);
        if (coordinator is null)
        {
            modifier.Draw(scope, inner);
            return;
        }

        modifier.Draw(scope, s =>
        {
            var previous = s.PushLayoutSpace(
                coordinator.ContentOffset,
                coordinator.ContentSizeArranged(new Size(s.SpaceBounds.Width, s.SpaceBounds.Height)));
            try
            {
                inner(s);
            }
            finally
            {
                s.PopLayoutSpace(previous);
            }
        });
    }

    public T? Find<T>() where T : class
    {
        foreach (var entry in _items)
        {
            if (entry.Node is T match)
                return match;
        }

        return null;
    }

    public IEnumerable<T> FindAll<T>() where T : class
    {
        foreach (var entry in _items)
        {
            if (entry.Node is T match)
                yield return match;
        }
    }

    /// <summary>
    /// 合并后的有效视觉属性：动态节点按链序逐字段覆盖，钉住节点（基础设施写入）最后生效；
    /// 无任何视觉属性节点时返回 null。返回的副本不入链，每次调用新建。
    /// </summary>
    internal VisualProperties? EffectiveVisualProperties()
    {
        VisualProperties? result = null;
        foreach (var entry in _items)
        {
            if (entry.Pinned || entry.Node is not VisualProperties node)
                continue;

            result ??= new VisualProperties();
            node.CopySetFieldsTo(result);
        }

        foreach (var entry in _items)
        {
            if (!entry.Pinned || entry.Node is not VisualProperties node)
                continue;

            result ??= new VisualProperties();
            node.CopySetFieldsTo(result);
        }

        return result;
    }

    public IEnumerator<ModifierNode> GetEnumerator()
    {
        foreach (var entry in _items)
            yield return entry.Node;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>运行时节点 + 生成它的描述符。命令式 <see cref="Add"/> 的描述符为 null。</summary>
    private readonly record struct Entry(Modifier? Element, ModifierNode Node, bool Pinned = false);
}

/// <summary>给节点加背景色。绘制在内容之前。运行时节点，对应 Compose 的 DrawModifierNode。</summary>
public sealed class Background : DrawModifierNode
{
    public Background(Color color, CornerRadius radius = default)
    {
        Color = color;
        Radius = radius;
    }

    public Color Color { get; set; }

    public CornerRadius Radius { get; set; }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        scope.Fill(scope.SpaceBounds, Radius, Color);
        next(scope);
    }
}

/// <summary>给节点加边框。绘制在内容之后。运行时节点，对应 Compose 的 DrawModifierNode。</summary>
public sealed class Border : DrawModifierNode
{
    public Border(Color color, double width = 1, CornerRadius radius = default)
    {
        Color = color;
        Width = width;
        Radius = radius;
    }

    public Color Color { get; set; }

    public double Width { get; set; }

    public CornerRadius Radius { get; set; }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        next(scope);
        scope.Stroke(scope.SpaceBounds, Radius, Color, Width);
    }
}

/// <summary>
/// 异形（内容掩膜）阴影来源策略（见 <see cref="DropShadow.SourcePolicy"/>，命名对齐 WinUI
/// Composition 的 <c>CompositionDropShadow.SourcePolicy</c>）。
/// </summary>
public enum DropShadowSourcePolicy
{
    /// <summary>自动：本节点本身即文本/图片叶子时继承内容掩膜，容器节点（含文本/图片后代）回落矩形阴影。</summary>
    Auto,

    /// <summary>继承宿主内容 alpha 轮廓作掩膜（文本/图片/任意形状；WinUI 同名值）。</summary>
    InheritFromVisualContent,

    /// <summary>圆角矩形盒阴影（宿主边界形状）。</summary>
    Rect,
}

/// <summary>
/// 投影（对应 Compose <c>Modifier.shadow</c> 的绘制侧）：在内容之前按圆角矩形画真模糊盒阴影
///（回放层翻译为 Avalonia <c>BoxShadows</c>，后端 Skia 高斯模糊；多层规格直接叠加，
/// 对齐 WinUI ThemeShadow 的 ambient + directional 双层配方）。
/// 节点不改变量测，投影画到节点边界之外（不被自身裁剪，由外层 Clip/预留空间决定是否裁边）。
/// 入场延时淡入由外层 Transition 规格的 Delay 驱动（见绑定器）；淡入须挂在只画阴影的叶子层上，
/// 挂在祖先会因透明度沿子树级联把内容一起藏住。
/// </summary>
public sealed class DropShadow : DrawModifierNode
{
    /// <summary>按规格列表构造（WinUI 双层配方等由此传入）。</summary>
    public DropShadow(CornerRadius radius = default, params BoxShadowSpec[] shadows)
    {
        Radius = radius;
        Shadows = shadows;
        BaseShadows = shadows;
    }

    /// <summary>便捷构造：单层阴影（模糊半径 + 颜色 + 偏移向下 2）。</summary>
    public DropShadow(double blurRadius = 12, Color? color = null, CornerRadius radius = default, Point? offset = null)
        : this(radius, new BoxShadowSpec(
            offset?.X ?? 0, offset?.Y ?? 2, blurRadius, 0,
            // 旧分层近似的等效不透明度折算：单层真阴影按颜色 alpha 的四分之一计，避免过重。
            ScaleAlpha(color ?? new Color(255, 0, 0, 0), 0.25)))
    {
    }

    static Color ScaleAlpha(Color color, double factor) =>
        new((byte)Math.Round(color.A * factor), color.R, color.G, color.B);

    /// <summary>投影圆角（应与被投影元素的圆角一致）。</summary>
    public CornerRadius Radius { get; set; }

    /// <summary>阴影规格列表（空 = 不画）。</summary>
    public IReadOnlyList<BoxShadowSpec> Shadows { get; set; } = Array.Empty<BoxShadowSpec>();

    /// <summary>未缩放的原始规格（描述符写入时同步；裁剪动画按此缩放 alpha 另写 <see cref="Shadows"/>）。</summary>
    internal IReadOnlyList<BoxShadowSpec> BaseShadows { get; set; } = Array.Empty<BoxShadowSpec>();

    /// <summary>
    /// 阴影来源策略（对齐 WinUI CompositionDropShadow.SourcePolicy）：InheritFromVisualContent 恒以本节点
    /// 子树内容的 alpha 轮廓（文本/图片/任意绘制）为掩膜生成模糊染色投影；Auto 仅当本节点本身即文本/图片
    /// 叶子时同 InheritFromVisualContent，容器节点（含文本/图片后代）回落矩形阴影；Rect 恒矩形阴影（本节点直接发矩形 op）。
    /// Auto/InheritFromVisualContent 时本节点不发矩形 op，由渲染层在子树绘制完成后裁决合成（见 CompositionNodeVisual.RebuildMask）。
    /// </summary>
    public DropShadowSourcePolicy SourcePolicy { get; set; } = DropShadowSourcePolicy.Auto;

    public override void Draw(DrawScope scope, DrawNext next)
    {
        if (SourcePolicy == DropShadowSourcePolicy.Rect && Shadows.Count > 0)
            scope.ShadowRoundedRect(scope.SpaceBounds, Radius, Shadows);
        next(scope);
    }
}

/// <summary>给子树加裁剪。绘制时压栈，命中时先检查裁剪矩形。运行时节点，对应 Compose 的 DrawModifierNode。
/// 不 seal：渲染层按 FindAll&lt;Clip&gt; 为子树建嵌套裁剪容器，动画裁剪变体（如 AnimatedClip）
/// 须经本类型才能裁到子视觉内容——单独的 PushClipOp 只裁自身绘制。</summary>
public class Clip : DrawModifierNode
{
    public Clip(Thickness? insets = null, CornerRadius radius = default)
    {
        _insets = insets ?? Thickness.Zero;
        _radius = radius;
    }

    private Thickness _insets;
    private CornerRadius _radius;

    public Thickness Insets
    {
        get => _insets;
        set
        {
            if (_insets.Equals(value))
                return;

            _insets = value;
            Host?.InvalidateDraw();
        }
    }

    public CornerRadius Radius
    {
        get => _radius;
        set
        {
            if (_radius.Equals(value))
                return;

            _radius = value;
            Host?.InvalidateDraw();
        }
    }

    /// <summary>
    /// 裁剪所在的 layout 空间在节点本地坐标里的矩形（不扣 <see cref="Insets"/>）。
    /// clip 前面的 layout modifier 会把空间推进到内容区；没有 layout modifier 时就是整个节点。
    /// </summary>
    internal Rect GetSpaceBounds(Node node)
    {
        var offset = Point.Zero;
        var size = node.Size;
        var coordinator = node.OuterCoordinator;

        foreach (var modifier in node.Modifiers)
        {
            if (ReferenceEquals(modifier, this))
                break;

            if (modifier is not LayoutModifierNode)
                continue;

            if (coordinator is null)
                break;

            var contentOffset = coordinator.ContentOffset;
            offset = offset.Offset(contentOffset.X, contentOffset.Y);
            size = coordinator.ContentSizeArranged(size);
            coordinator = coordinator.Inner;
        }

        return new Rect(offset.X, offset.Y, size.Width, size.Height);
    }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        scope.PushClip(scope.SpaceBounds.Deflate(Insets), Radius);
        try
        {
            next(scope);
        }
        finally
        {
            scope.Pop();
        }
    }
}

/// <summary>
/// 动画裁剪：裁剪窗以 <see cref="CenterFromTop"/> 为轴由 <see cref="MinHeight"/> 向整节点高按
/// <see cref="Progress"/> 生长（ComboBox 式展开）。置于阴影外层时背景/阴影/内容一同被裁。
/// 必须继承 <see cref="Clip"/>：渲染层只对 Clip 节点为子树建嵌套裁剪容器（SyncClips），
/// 单独的 PushClipOp 只裁自身绘制、裁不到子视觉内容。绘制时只更新 Insets（同 SplitClip 模式）。
/// </summary>
public sealed class AnimatedClip : Clip
{
    public AnimatedClip(Animatable<float, AnimationVector1D> progress, double centerFromTop, double minHeight, CornerRadius radius)
        : base(null, radius)
    {
        Progress = progress;
        CenterFromTop = centerFromTop;
        MinHeight = minHeight;
    }

    private Animatable<float, AnimationVector1D> _progress;
    private double _centerFromTop;
    private double _minHeight;

    public Animatable<float, AnimationVector1D> Progress
    {
        get => _progress;
        set
        {
            if (ReferenceEquals(_progress, value))
                return;
            _progress = value;
            Host?.InvalidateDraw();
        }
    }

    public double CenterFromTop
    {
        get => _centerFromTop;
        set
        {
            if (_centerFromTop.Equals(value))
                return;
            _centerFromTop = value;
            Host?.InvalidateDraw();
        }
    }

    public double MinHeight
    {
        get => _minHeight;
        set
        {
            if (_minHeight.Equals(value))
                return;
            _minHeight = value;
            Host?.InvalidateDraw();
        }
    }

    public override void Draw(DrawScope scope, DrawNext next)
    {
        var p = Math.Clamp(Progress.Value, 0f, 1f);
        var b = scope.SpaceBounds;
        // 全开窗高须以轴为中心覆盖整节点（轴偏离中线时放大到 2×长边，同 SplitClip 口径），
        // 否则进度 1 时裁剪窗仍盖不满另一侧边沿（轴距 121 / 节点高 283 时底部漏盖 20px）。
        var fullHeight = 2 * Math.Max(CenterFromTop, b.Height - CenterFromTop);
        var h = MinHeight + (fullHeight - MinHeight) * p;
        var top = Math.Clamp(CenterFromTop - h / 2, 0, b.Height);
        var bottom = Math.Clamp(CenterFromTop + h / 2, 0, b.Height);
        var insets = new Thickness(0, top, 0, b.Height - bottom);
        if (Insets != insets)
            Insets = insets;
        base.Draw(scope, next);
    }
}

/// <summary><see cref="AnimatedClip"/> 的不可变描述符。</summary>
public sealed class AnimatedClipElement : ModifierNodeElement<AnimatedClip>
{
    public AnimatedClipElement(Animatable<float, AnimationVector1D> progress, double centerFromTop, double minHeight, CornerRadius radius)
    {
        Progress = progress;
        CenterFromTop = centerFromTop;
        MinHeight = minHeight;
        Radius = radius;
    }

    public Animatable<float, AnimationVector1D> Progress { get; }

    public double CenterFromTop { get; }

    public double MinHeight { get; }

    public CornerRadius Radius { get; }

    protected override AnimatedClip Create() => new(Progress, CenterFromTop, MinHeight, Radius);

    protected override void Update(AnimatedClip node)
    {
        node.Progress = Progress;
        node.CenterFromTop = CenterFromTop;
        node.MinHeight = MinHeight;
        node.Radius = Radius;
    }

    public override bool Equals(object? obj) =>
        obj is AnimatedClipElement other &&
        ReferenceEquals(other.Progress, Progress) &&
        other.CenterFromTop.Equals(CenterFromTop) &&
        other.MinHeight.Equals(MinHeight) &&
        other.Radius.Equals(Radius);

    public override int GetHashCode() => HashCode.Combine(Progress, CenterFromTop, MinHeight, Radius);
}

/// <summary>
/// 内边距 modifier。对应 Compose 的 <c>Modifier.padding</c>：
/// 测量时把约束减去四边，摆放时把内容偏移到内边距之内，尺寸加上四边。
/// 它是 <see cref="LayoutModifierNode"/>，因此会包裹节点内容并参与 modifier 顺序。
/// </summary>
public sealed class PaddingModifierNode : LayoutModifierNode
{
    public PaddingModifierNode(Thickness insets)
    {
        Insets = insets;
    }

    public Thickness Insets { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        var contentConstraints = constraints.Deflate(Insets);
        var placeable = content.Measure(contentConstraints);

        var width = placeable.Width + Insets.Horizontal;
        var height = placeable.Height + Insets.Vertical;
        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(
            size.Width,
            size.Height,
            s =>
            {
                s.Arrange(
                    placeable,
                    Insets.Left,
                    Insets.Top,
                    new Size(
                        Math.Max(0, s.ParentWidth - Insets.Horizontal),
                        Math.Max(0, s.ParentHeight - Insets.Vertical)));
            });
    }

}

/// <summary>读取节点有效上内边距（修饰器链上各 PaddingModifierNode 之和）。
/// 弹窗居中/枢轴口径按此折算列上内边距。</summary>
internal static class PaddingLookup
{
    public static double TopOf(Node? node)
    {
        if (node is null)
            return 0;

        var top = 0.0;
        foreach (var padding in node.Modifiers.FindAll<PaddingModifierNode>())
            top += padding.Insets.Top;
        return top;
    }
}

/// <summary>
/// 固定尺寸 modifier。对应 Compose 的 <c>Modifier.size</c>：
/// 指定的维度收紧子内容约束，未指定的维度沿用父约束；最终尺寸被父约束裁剪。
/// </summary>
public sealed class SizeModifierNode : LayoutModifierNode
{
    public SizeModifierNode(double? width, double? height)
    {
        Width = width;
        Height = height;
    }

    public double? Width { get; set; }

    public double? Height { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        var contentConstraints = new Constraints(
            Width ?? constraints.MinWidth,
            Width ?? constraints.MaxWidth,
            Height ?? constraints.MinHeight,
            Height ?? constraints.MaxHeight);

        var placeable = content.Measure(contentConstraints);
        var size = constraints.Constrain(new Size(
            Width ?? placeable.Width,
            Height ?? placeable.Height));

        // 量测期定宽只定义期望尺寸；排列期内容空间跟随实际槽位尺寸（与 Min/MaxSize 节点同口径）：
        // 父槽拉大时内容（如选择头行内权重分配）按最终尺寸重排，绘制空间与布局空间一致。
        return scope.Layout(size.Width, size.Height, s => s.Arrange(
            placeable, 0, 0,
            new Size(s.ParentWidth, s.ParentHeight)));
    }

}

/// <summary>
/// 最小尺寸 modifier。对应 Compose 的 <c>Modifier.defaultMinSize</c>：
/// 把内容约束的最小尺寸抬到指定值（不超过父最大约束），内容不足时自身尺寸补到下限。
/// </summary>
public sealed class MinSizeModifierNode : LayoutModifierNode
{
    public MinSizeModifierNode(double? minWidth, double? minHeight)
    {
        MinWidth = minWidth;
        MinHeight = minHeight;
    }

    public double? MinWidth { get; set; }

    public double? MinHeight { get; set; }

    static double RaisedMin(double? min, double currentMin, double max)
    {
        var raised = Math.Max(currentMin, min ?? 0);
        return double.IsInfinity(max) ? raised : Math.Min(raised, max);
    }

    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        var contentConstraints = new Constraints(
            RaisedMin(MinWidth, constraints.MinWidth, constraints.MaxWidth),
            constraints.MaxWidth,
            RaisedMin(MinHeight, constraints.MinHeight, constraints.MaxHeight),
            constraints.MaxHeight);

        var placeable = content.Measure(contentConstraints);
        var size = constraints.Constrain(new Size(
            Math.Max(placeable.Width, contentConstraints.MinWidth),
            Math.Max(placeable.Height, contentConstraints.MinHeight)));

        return scope.Layout(size.Width, size.Height, s =>
        {
            s.Arrange(placeable, 0, 0, new Size(s.ParentWidth, s.ParentHeight));
        });
    }

}

/// <summary><see cref="MinSizeModifierNode"/> 的不可变描述符，对应 Compose 的 <c>Modifier.defaultMinSize</c>。</summary>
public sealed class MinSizeElement : ModifierNodeElement<MinSizeModifierNode>
{
    public MinSizeElement(double? minWidth, double? minHeight)
    {
        MinWidth = minWidth;
        MinHeight = minHeight;
    }

    public double? MinWidth { get; }

    public double? MinHeight { get; }

    protected override MinSizeModifierNode Create() => new(MinWidth, MinHeight);

    protected override void Update(MinSizeModifierNode node)
    {
        node.MinWidth = MinWidth;
        node.MinHeight = MinHeight;
    }

    public override bool Equals(object? obj) =>
        obj is MinSizeElement other &&
        other.MinWidth.Equals(MinWidth) &&
        other.MinHeight.Equals(MinHeight);

    public override int GetHashCode() => HashCode.Combine(MinWidth, MinHeight);
}

/// <summary>
/// 最大尺寸 modifier（MaxSize 对应面）：把内容约束的最大尺寸压到指定值（不低于父最小约束），
/// 内容超出时自身尺寸截到上限。与 <see cref="MinSizeModifierNode"/> 对偶。
/// </summary>
public sealed class MaxSizeModifierNode : LayoutModifierNode
{
    public MaxSizeModifierNode(double? maxWidth, double? maxHeight)
    {
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;
    }

    public double? MaxWidth { get; set; }

    public double? MaxHeight { get; set; }

    static double LoweredMax(double? max, double currentMax) =>
        max is null ? currentMax : Math.Min(currentMax, max.Value);

    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        var contentConstraints = new Constraints(
            constraints.MinWidth,
            Math.Max(LoweredMax(MaxWidth, constraints.MaxWidth), constraints.MinWidth),
            constraints.MinHeight,
            Math.Max(LoweredMax(MaxHeight, constraints.MaxHeight), constraints.MinHeight));

        var placeable = content.Measure(contentConstraints);
        var size = constraints.Constrain(new Size(
            Math.Min(placeable.Width, contentConstraints.MaxWidth),
            Math.Min(placeable.Height, contentConstraints.MaxHeight)));

        return scope.Layout(size.Width, size.Height, s =>
        {
            s.Arrange(placeable, 0, 0, new Size(s.ParentWidth, s.ParentHeight));
        });
    }
}

/// <summary><see cref="MaxSizeModifierNode"/> 的不可变描述符。</summary>
public sealed class MaxSizeElement : ModifierNodeElement<MaxSizeModifierNode>
{
    public MaxSizeElement(double? maxWidth, double? maxHeight)
    {
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;
    }

    public double? MaxWidth { get; }

    public double? MaxHeight { get; }

    protected override MaxSizeModifierNode Create() => new(MaxWidth, MaxHeight);

    protected override void Update(MaxSizeModifierNode node)
    {
        node.MaxWidth = MaxWidth;
        node.MaxHeight = MaxHeight;
    }

    public override bool Equals(object? obj) =>
        obj is MaxSizeElement other &&
        other.MaxWidth.Equals(MaxWidth) &&
        other.MaxHeight.Equals(MaxHeight);

    public override int GetHashCode() => HashCode.Combine(MaxWidth, MaxHeight);
}

/// <summary>
/// 尽量填满父约束的 modifier。对应 Compose 的 <c>Modifier.fillMaxSize</c>：
/// 用最大尺寸的紧约束测量内容，自身也取这个尺寸；无穷大时退回最小尺寸。
/// </summary>
public sealed class FillMaxModifierNode : LayoutModifierNode
{
    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        var width = double.IsInfinity(constraints.MaxWidth) ? constraints.MinWidth : constraints.MaxWidth;
        var height = double.IsInfinity(constraints.MaxHeight) ? constraints.MinHeight : constraints.MaxHeight;

        var placeable = content.Measure(Constraints.Tight(width, height));
        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s => s.Arrange(
            placeable, 0, 0, new Size(s.ParentWidth, s.ParentHeight)));
    }
}

/// <summary>
/// 只平移内容的 modifier。对应 Compose 的 <c>Modifier.offset</c>：
/// 测量尺寸不变，摆放时给内容加偏移。
/// </summary>
public sealed class OffsetModifierNode : LayoutModifierNode
{
    public OffsetModifierNode(Point value)
    {
        Value = value;
    }

    public Point Value { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        var placeable = content.Measure(constraints);
        return scope.Layout(
            placeable.Width,
            placeable.Height,
            s => s.Arrange(placeable, Value.X, Value.Y, new Size(s.ParentWidth, s.ParentHeight)));
    }
}

/// <summary>
/// <see cref="Background"/> 的不可变描述符。声明层用它表达“要一个背景”，
/// 由 <see cref="ModifierChain.Set"/> 负责创建/更新运行时节点。
/// </summary>
public sealed class BackgroundElement : ModifierNodeElement<Background>
{
    public BackgroundElement(Color color, CornerRadius radius = default)
    {
        Color = color;
        Radius = radius;
    }

    public Color Color { get; }

    public CornerRadius Radius { get; }

    protected override Background Create() => new(Color, Radius);

    protected override void Update(Background node)
    {
        node.Color = Color;
        node.Radius = Radius;
    }

    public override bool Equals(object? obj) =>
        obj is BackgroundElement other &&
        other.Color.Equals(Color) &&
        other.Radius.Equals(Radius);

    public override int GetHashCode() => HashCode.Combine(Color, Radius);
}

/// <summary>
/// 悬停穿透标记（无绘制/测量行为）：轻Dismiss 浮层打开期间抑制底层悬停是默认语义，
/// 但挂了此标记的子树仍接收悬停进入/离开（MenuBar 顶栏在菜单打开时靠它做 hover-switch，
/// 对应 WinUI 的 pass-through element）。仅作宿主根的准入判据标记。
/// </summary>
public sealed class HoverPassThrough : ModifierNode
{
}

/// <summary><see cref="HoverPassThrough"/> 的不可变描述符（无状态恒等）。</summary>
public sealed class HoverPassThroughElement : ModifierNodeElement<HoverPassThrough>
{
    protected override HoverPassThrough Create() => new();

    protected override void Update(HoverPassThrough node)
    {
    }

    public override bool Equals(object? obj) => obj is HoverPassThroughElement;

    public override int GetHashCode() => typeof(HoverPassThroughElement).GetHashCode();
}

/// <summary><see cref="DropShadow"/> 的不可变描述符（对应 Compose 的 <c>Modifier.shadow</c> 参数面）。</summary>
public sealed class DropShadowElement : ModifierNodeElement<DropShadow>
{
    /// <summary>按规格列表构造（WinUI 双层配方等由此传入；数组在构造期定型）。</summary>
    public DropShadowElement(CornerRadius radius = default, params BoxShadowSpec[] shadows)
    {
        Radius = radius;
        Shadows = shadows;
    }

    /// <summary>便捷构造：单层阴影（模糊半径 + 颜色 + 偏移向下 2）。</summary>
    public DropShadowElement(double blurRadius = 12, Color? color = null, CornerRadius radius = default, Point? offset = null)
        : this(radius, new BoxShadowSpec(
            offset?.X ?? 0, offset?.Y ?? 2, blurRadius, 0,
            ScaleAlpha(color ?? new Color(255, 0, 0, 0), 0.25)))
    {
    }

    static Color ScaleAlpha(Color color, double factor) =>
        new((byte)Math.Round(color.A * factor), color.R, color.G, color.B);

    /// <summary>投影圆角（应与被投影元素一致）。</summary>
    public CornerRadius Radius { get; }

    /// <summary>阴影规格列表（空 = 不画）。</summary>
    public IReadOnlyList<BoxShadowSpec> Shadows { get; }

    /// <summary>阴影来源策略三态（见 <see cref="DropShadow.SourcePolicy"/>）。</summary>
    public DropShadowSourcePolicy SourcePolicy { get; init; } = DropShadowSourcePolicy.Auto;

    protected override DropShadow Create()
    {
        var node = new DropShadow(Radius, Shadows.ToArray());
        node.SourcePolicy = SourcePolicy;
        return node;
    }

    protected override void Update(DropShadow node)
    {
        node.Radius = Radius;
        node.BaseShadows = Shadows;
        node.Shadows = Shadows;
        node.SourcePolicy = SourcePolicy;
    }

    public override bool Equals(object? obj)
    {
        if (obj is not DropShadowElement other || !other.Radius.Equals(Radius) || other.SourcePolicy != SourcePolicy || other.Shadows.Count != Shadows.Count)
            return false;
        for (var i = 0; i < Shadows.Count; i++)
        {
            if (!other.Shadows[i].Equals(Shadows[i]))
                return false;
        }

        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Radius);
        hash.Add(SourcePolicy);
        foreach (var shadow in Shadows)
            hash.Add(shadow);
        return hash.ToHashCode();
    }
}

/// <summary><see cref="Border"/> 的不可变描述符。</summary>
public sealed class BorderElement : ModifierNodeElement<Border>
{
    public BorderElement(Color color, double width = 1, CornerRadius radius = default)
    {
        Color = color;
        Width = width;
        Radius = radius;
    }

    public Color Color { get; }

    public double Width { get; }

    public CornerRadius Radius { get; }

    protected override Border Create() => new(Color, Width, Radius);

    protected override void Update(Border node)
    {
        node.Color = Color;
        node.Width = Width;
        node.Radius = Radius;
    }

    public override bool Equals(object? obj) =>
        obj is BorderElement other &&
        other.Color.Equals(Color) &&
        other.Width.Equals(Width) &&
        other.Radius.Equals(Radius);

    public override int GetHashCode() => HashCode.Combine(Color, Width, Radius);
}

/// <summary><see cref="Clip"/> 的不可变描述符。</summary>
public sealed class ClipElement : ModifierNodeElement<Clip>
{
    public ClipElement(Thickness? insets = null, CornerRadius radius = default)
    {
        Insets = insets ?? Thickness.Zero;
        Radius = radius;
    }

    public Thickness Insets { get; }

    public CornerRadius Radius { get; }

    protected override Clip Create() => new(Insets, Radius);

    protected override void Update(Clip node)
    {
        node.Insets = Insets;
        node.Radius = Radius;
    }

    public override bool Equals(object? obj) =>
        obj is ClipElement other &&
        other.Insets.Equals(Insets) &&
        other.Radius.Equals(Radius);

    public override int GetHashCode() => HashCode.Combine(Insets, Radius);
}

/// <summary><see cref="PaddingModifierNode"/> 的不可变描述符，对应 Compose 的 <c>Modifier.padding</c>。</summary>
public sealed class PaddingElement : ModifierNodeElement<PaddingModifierNode>
{
    public PaddingElement(Thickness insets)
    {
        Insets = insets;
    }

    public Thickness Insets { get; }

    protected override PaddingModifierNode Create() => new(Insets);

    protected override void Update(PaddingModifierNode node) => node.Insets = Insets;

    public override bool Equals(object? obj) =>
        obj is PaddingElement other && other.Insets.Equals(Insets);

    public override int GetHashCode() => Insets.GetHashCode();
}

/// <summary><see cref="SizeModifierNode"/> 的不可变描述符，对应 Compose 的 <c>Modifier.size</c>。</summary>
public sealed class SizeElement : ModifierNodeElement<SizeModifierNode>
{
    public SizeElement(double? width, double? height)
    {
        Width = width;
        Height = height;
    }

    public double? Width { get; }

    public double? Height { get; }

    protected override SizeModifierNode Create() => new(Width, Height);

    protected override void Update(SizeModifierNode node)
    {
        node.Width = Width;
        node.Height = Height;
    }

    public override bool Equals(object? obj) =>
        obj is SizeElement other &&
        other.Width.Equals(Width) &&
        other.Height.Equals(Height);

    public override int GetHashCode() => HashCode.Combine(Width, Height);
}

/// <summary>
/// 只填宽度的布局修饰（对应 Compose 的 <c>Modifier.fillMaxWidth</c>）：宽度取约束上限（无界时按内容），
/// 高度按内容。菜单项等“行”控件用它把命中区/底色拉满容器宽而不影响高度自然量。
/// </summary>
public sealed class FillMaxWidthModifierNode : LayoutModifierNode
{
    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        if (double.IsInfinity(constraints.MaxWidth))
        {
            var placeable = content.Measure(constraints);
            return scope.Layout(
                placeable.Width,
                placeable.Height,
                s => s.Arrange(placeable, 0, 0, new Size(s.ParentWidth, placeable.Height)));
        }

        var width = constraints.MaxWidth;
        var placeable2 = content.Measure(constraints with { MinWidth = width, MaxWidth = width });
        var size = constraints.Constrain(new Size(width, placeable2.Height));
        return scope.Layout(size.Width, size.Height, s => s.Arrange(
            placeable2, 0, 0, new Size(s.ParentWidth, placeable2.Height)));
    }
}

/// <summary><see cref="FillMaxWidthModifierNode"/> 的不可变描述符。</summary>
public sealed class FillMaxWidthElement : ModifierNodeElement<FillMaxWidthModifierNode>
{
    protected override FillMaxWidthModifierNode Create() => new();

    protected override void Update(FillMaxWidthModifierNode node)
    {
    }

    public override bool Equals(object? obj) => obj is FillMaxWidthElement;

    public override int GetHashCode() => 0;
}

/// <summary>
/// 只填高度的布局修饰（对应 Compose 的 <c>Modifier.fillMaxHeight</c>）：高度取约束上限（无界时按内容），
/// 宽度按内容。与 <see cref="FillMaxWidthModifierNode"/> 对称，供竖向分隔件在行内纵贯可用高。
/// </summary>
public sealed class FillMaxHeightModifierNode : LayoutModifierNode
{
    public override MeasureResult Measure(
        MeasureScope scope,
        Measurable content,
        Constraints constraints)
    {
        if (double.IsInfinity(constraints.MaxHeight))
        {
            var placeable = content.Measure(constraints);
            return scope.Layout(
                placeable.Width,
                placeable.Height,
                s => s.Arrange(placeable, 0, 0, new Size(placeable.Width, s.ParentHeight)));
        }

        var height = constraints.MaxHeight;
        var placeable2 = content.Measure(constraints with { MinHeight = height, MaxHeight = height });
        var size = constraints.Constrain(new Size(placeable2.Width, height));
        return scope.Layout(size.Width, size.Height, s => s.Arrange(
            placeable2, 0, 0, new Size(placeable2.Width, s.ParentHeight)));
    }
}

/// <summary><see cref="FillMaxHeightModifierNode"/> 的不可变描述符。</summary>
public sealed class FillMaxHeightElement : ModifierNodeElement<FillMaxHeightModifierNode>
{
    protected override FillMaxHeightModifierNode Create() => new();

    protected override void Update(FillMaxHeightModifierNode node)
    {
    }

    public override bool Equals(object? obj) => obj is FillMaxHeightElement;

    public override int GetHashCode() => 0;
}

/// <summary><see cref="FillMaxModifierNode"/> 的不可变描述符，对应 Compose 的 <c>Modifier.fillMaxSize</c>。</summary>
public sealed class FillMaxElement : ModifierNodeElement<FillMaxModifierNode>
{
    protected override FillMaxModifierNode Create() => new();

    protected override void Update(FillMaxModifierNode node)
    {
    }

    public override bool Equals(object? obj) => obj is FillMaxElement;

    public override int GetHashCode() => 0;
}

/// <summary><see cref="OffsetModifierNode"/> 的不可变描述符，对应 Compose 的 <c>Modifier.offset</c>。</summary>
public sealed class OffsetElement : ModifierNodeElement<OffsetModifierNode>
{
    public OffsetElement(Point value)
    {
        Value = value;
    }

    public OffsetElement(double x, double y)
        : this(new Point(x, y))
    {
    }

    public Point Value { get; }

    protected override OffsetModifierNode Create() => new(Value);

    protected override void Update(OffsetModifierNode node) => node.Value = Value;

    public override bool Equals(object? obj) =>
        obj is OffsetElement other && other.Value.Equals(Value);

    public override int GetHashCode() => Value.GetHashCode();
}

/// <summary>
/// 焦点链标记。对应 Compose 的 <c>FocusTargetNode</c>；<see cref="FocusOwner"/> 负责
/// Tab 顺序、焦点路径和键盘两趟派发。
/// </summary>
public sealed class Focusable : FocusModifierNode
{
    public Focusable()
    {
        Requester = new FocusRequester(this);
    }

    /// <summary>是否允许获得焦点。Compose 的 <c>focusProperties.canFocus</c>。</summary>
    public bool CanFocus { get; set; } = true;

    /// <summary>一维焦点遍历的排序权重；数值小的在前，相同值保持文档顺序。</summary>
    public int TabIndex { get; set; }

    /// <summary>
    /// 是否是 Tab 遍历的停靠点（WinUI IsTabStop 语义）：false 时 Tab 跳过它，
    /// 但点击/编程式请求仍可聚焦（滚动容器即此形态）。
    /// </summary>
    public bool IsTabStop { get; set; } = true;

    /// <summary>是否正好是当前焦点目标。等于 <c>FocusState == Active</c>。</summary>
    public bool IsFocused { get; internal set; }

    /// <summary>当前焦点是否由键盘导航获得（只有键盘焦点绘制焦点框；点击/编程式落焦为 false）。</summary>
    public bool IsKeyboardFocused { get; internal set; }

    /// <summary>当前焦点状态；由 <see cref="FocusOwner"/> 维护。</summary>
    public FocusState FocusState { get; internal set; } = FocusState.Inactive;

    /// <summary>焦点状态变化时触发，参数是变化后的状态。</summary>
    public event Action<FocusState>? FocusStateChanged;

    /// <summary>请求焦点的句柄；也可以直接调用 <see cref="RequestFocus"/>。</summary>
    public FocusRequester Requester { get; }

    /// <summary>可选的交互状态汇聚点：获得/失去焦点时同步写入其聚焦快照（组装层接线）。</summary>
    public InteractionSource? InteractionSource { get; internal set; }

    /// <summary>当前管理它的焦点树；未挂到任何焦点树时为 null。</summary>
    internal FocusOwner? Owner { get; set; }

    /// <summary>请 <see cref="Owner"/> 把焦点给这个目标；所有者尚未扫描到本目标（刚物化）时，
    /// 按树根注册表找到所有者、刷新其目标表后重试一次。</summary>
    public bool RequestFocus()
    {
        if (Owner is null)
        {
            for (var node = Host; node is not null; node = node.Parent)
            {
                if (FocusOwner.Registry.TryGetValue(node, out var owner))
                {
                    owner.RebuildTargets();
                    break;
                }
            }
        }

        return Owner?.RequestFocus(this) == true;
    }

    internal void SetKeyboardFocused(bool value)
    {
        if (IsKeyboardFocused == value)
            return;

        IsKeyboardFocused = value;
        InteractionSource?.SetKeyboardFocused(value);
    }

    internal void SetFocusState(FocusState state, bool keyboardFocused = false)
    {
        if (FocusState == state)
        {
            SetKeyboardFocused(state == FocusState.Active && keyboardFocused);
            return;
        }

        FocusState = state;
        IsFocused = state == FocusState.Active;
        InteractionSource?.SetFocused(IsFocused);
        SetKeyboardFocused(state == FocusState.Active && keyboardFocused);
        FocusStateChanged?.Invoke(state);
    }
}

/// <summary>
/// <see cref="Focusable"/> 的不可变描述符，对应 Compose 的 <c>Modifier.focusable</c>。
/// 预置节点模式（existingNode 非空）：复用调用方已创建的节点实例（状态对象已持有它并订阅其事件），
/// Update 只同步声明字段、不新建。
/// </summary>
public sealed class FocusableElement : ModifierNodeElement<Focusable>
{
    public FocusableElement(
        InteractionSource? interactionSource = null, bool canFocus = true, int tabIndex = 0,
        Focusable? existingNode = null, bool isTabStop = true)
    {
        InteractionSource = interactionSource;
        CanFocus = canFocus;
        TabIndex = tabIndex;
        ExistingNode = existingNode;
        IsTabStop = isTabStop;
    }

    public InteractionSource? InteractionSource { get; }

    public bool CanFocus { get; }

    public int TabIndex { get; }

    public bool IsTabStop { get; }

    /// <summary>预置节点（状态对象已持有的那一实例）；为空则由描述符新建。</summary>
    public Focusable? ExistingNode { get; }

    internal override ModifierNode? PreferredInstance => ExistingNode;

    protected override Focusable Create()
    {
        var node = ExistingNode ?? new Focusable();
        Apply(node);
        return node;
    }

    protected override void Update(Focusable node) => Apply(node);

    void Apply(Focusable node)
    {
        // 描述符未给来源时不覆盖节点既有来源：预置实例（existingNode）常在构造时接好来源，
        // 无条件写回 null 会在创建时就抹掉接线，焦点环绘制永远读不到聚焦态（Tab 环不亮的根因）。
        if (InteractionSource is not null)
            node.InteractionSource = InteractionSource;

        node.CanFocus = CanFocus;
        node.TabIndex = TabIndex;
        node.IsTabStop = IsTabStop;
    }

    public override bool Equals(object? obj) =>
        obj is FocusableElement other &&
        ReferenceEquals(other.ExistingNode, ExistingNode) &&
        ReferenceEquals(other.InteractionSource, InteractionSource) &&
        other.CanFocus == CanFocus &&
        other.TabIndex == TabIndex &&
        other.IsTabStop == IsTabStop;

    public override int GetHashCode() => HashCode.Combine(ExistingNode, InteractionSource, CanFocus, TabIndex, IsTabStop);
}

/// <summary>
/// 焦点属性修饰。对应 Compose 的 <c>FocusPropertiesModifierNode</c>：
/// 它把一个 <see cref="Action{FocusProperties}"/> 作用到下方的焦点目标上，
/// 由 <see cref="FocusOwner"/> 在搜索焦点时读取。
///
/// 名字里的 Properties 表示“焦点属性”，Node 表示它是运行时 modifier 节点；
/// 它本身不持有焦点，只改变目标的可聚焦性和方向跳转。
/// </summary>
public sealed class FocusPropertiesModifierNode : FocusModifierNode
{
    public FocusPropertiesModifierNode(Action<FocusProperties> scope)
    {
        Scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    /// <summary>把属性写进传入的 <see cref="FocusProperties"/>；后应用的覆盖先应用的。</summary>
    public Action<FocusProperties> Scope { get; set; }

    public void ApplyFocusProperties(FocusProperties properties) => Scope(properties);
}

/// <summary>
/// 焦点组标记。对应 Compose 的 <c>Modifier.focusGroup()</c>。
///
/// 它只标记“这是一个焦点组”，让 <see cref="FocusOwner"/> 在做二维方向搜索时
/// 优先留在同一组内；组本身是否可聚焦仍由 <see cref="Focusable"/> 决定。
/// </summary>
public sealed class FocusGroupNode : FocusModifierNode
{
}

/// <summary>
/// 焦点请求绑定。对应 Compose 的 <c>FocusRequesterModifierNode</c>：
/// 把 <see cref="FocusRequester"/> 绑到当前节点的子树，请求时找子树里第一个可聚焦目标。
/// </summary>
public sealed class FocusRequesterModifierNode : FocusModifierNode
{
    private FocusRequester _requester;

    public FocusRequesterModifierNode(FocusRequester requester)
    {
        _requester = requester ?? throw new ArgumentNullException(nameof(requester));
    }

    /// <summary>绑定的请求句柄；更新时自动从旧句柄注销、向新句柄注册。</summary>
    public FocusRequester Requester
    {
        get => _requester;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_requester, value))
                return;

            if (Host is not null)
                _requester.RemoveNode(this);

            _requester = value;

            if (Host is not null)
                _requester.AddNode(this);
        }
    }

    protected override void OnAttach()
    {
        base.OnAttach();
        _requester.AddNode(this);
    }

    protected override void OnDetach()
    {
        _requester.RemoveNode(this);
        base.OnDetach();
    }

    /// <summary>在当前子树里按文档顺序请求第一个可聚焦目标。</summary>
    internal bool RequestFocus()
    {
        if (Host is null)
            return false;

        return RequestFocusInSubtree(Host);
    }

    private static bool RequestFocusInSubtree(Node node)
    {
        if (!node.IsVisible)
            return false;

        foreach (var modifier in node.Modifiers)
        {
            if (modifier is Focusable focusable && focusable.RequestFocus())
                return true;
        }

        foreach (var child in node.Children)
        {
            if (RequestFocusInSubtree(child))
                return true;
        }

        return false;
    }
}

/// <summary>
/// 焦点事件观察者。对应 Compose 的 <c>FocusEventModifierNode</c>：
/// 当子树里的聚合焦点状态变化时收到一次 <see cref="OnFocusEvent"/>。
///
/// 聚合状态取“自己或子树里第一个非 Inactive 的焦点目标”：祖先容器因此也能
/// 知道“我的子树里有焦点”，而不需要自己变成焦点目标。
/// </summary>
public abstract class FocusEventModifierNode : FocusModifierNode
{
    /// <summary>上一次派发出去的状态；由 <see cref="FocusOwner"/> 维护，避免重复通知。</summary>
    internal FocusState LastDispatchedState { get; set; } = FocusState.Inactive;

    public abstract void OnFocusEvent(FocusState focusState);
}

/// <summary>用委托实现的 <see cref="FocusEventModifierNode"/>，方便声明层直接挂回调。</summary>
public sealed class FocusEventNode : FocusEventModifierNode
{
    public FocusEventNode(Action<FocusState> handler)
    {
        Handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Action<FocusState> Handler { get; set; }

    public override void OnFocusEvent(FocusState focusState) => Handler(focusState);
}

/// <summary><see cref="FocusPropertiesModifierNode"/> 的不可变描述符。</summary>
public sealed class FocusPropertiesElement : ModifierNodeElement<FocusPropertiesModifierNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    private readonly Action<FocusProperties> _scope;

    public FocusPropertiesElement(Action<FocusProperties> scope)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
    }

    protected override FocusPropertiesModifierNode Create() => new(_scope);

    protected override void Update(FocusPropertiesModifierNode node) => node.Scope = _scope;

    public override bool Equals(object? obj) =>
        obj is FocusPropertiesElement other && Equals(other._scope, _scope);

    public override int GetHashCode() => _scope.GetHashCode();
}

/// <summary><see cref="FocusGroupNode"/> 的不可变描述符；本身没有参数。</summary>
public sealed class FocusGroupElement : ModifierNodeElement<FocusGroupNode>
{
    public static readonly FocusGroupElement Instance = new();

    private FocusGroupElement()
    {
    }

    protected override FocusGroupNode Create() => new();

    protected override void Update(FocusGroupNode node)
    {
    }

    public override bool Equals(object? obj) => obj is FocusGroupElement;

    public override int GetHashCode() => 0;
}

/// <summary><see cref="FocusRequesterModifierNode"/> 的不可变描述符。</summary>
public sealed class FocusRequesterElement : ModifierNodeElement<FocusRequesterModifierNode>
{
    public FocusRequesterElement(FocusRequester requester)
    {
        Requester = requester ?? throw new ArgumentNullException(nameof(requester));
    }

    public FocusRequester Requester { get; }

    protected override FocusRequesterModifierNode Create() => new(Requester);

    protected override void Update(FocusRequesterModifierNode node) => node.Requester = Requester;

    public override bool Equals(object? obj) =>
        obj is FocusRequesterElement other && ReferenceEquals(other.Requester, Requester);

    public override int GetHashCode() => Requester.GetHashCode();
}

/// <summary><see cref="FocusEventNode"/> 的不可变描述符。</summary>
public sealed class FocusEventElement : ModifierNodeElement<FocusEventNode>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public FocusEventElement(Action<FocusState> handler)
    {
        Handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    public Action<FocusState> Handler { get; }

    protected override FocusEventNode Create() => new(Handler);

    protected override void Update(FocusEventNode node) => node.Handler = Handler;

    public override bool Equals(object? obj) =>
        obj is FocusEventElement other && Equals(other.Handler, Handler);

    public override int GetHashCode() => Handler.GetHashCode();
}

/// <summary>
/// 焦点 modifier 的链式入口，对应 Compose 的 <c>Modifier.focusRequester</c> /
/// <c>focusProperties</c> / <c>focusGroup</c> / <c>onFocusChanged</c>。
/// 声明层把 <see cref="Modifier"/> 交给 <see cref="Element.Modifier"/> 即可。
/// </summary>
public static class FocusModifiers
{
    /// <summary>把请求句柄绑到当前节点子树。</summary>
    public static Modifier FocusRequester(this Modifier modifier, FocusRequester requester) =>
        modifier.Then(new FocusRequesterElement(requester));

    /// <summary>设置焦点属性；作用到下方第一个焦点目标。</summary>
    public static Modifier FocusProperties(
        this Modifier modifier,
        Action<FocusProperties> scope) =>
        modifier.Then(new FocusPropertiesElement(scope));

    /// <summary>把当前节点标记为焦点组。</summary>
    public static Modifier FocusGroup(this Modifier modifier) =>
        modifier.Then(FocusGroupElement.Instance);

    /// <summary>观察子树聚合焦点状态变化。</summary>
    public static Modifier OnFocusEvent(this Modifier modifier, Action<FocusState> handler) =>
        modifier.Then(new FocusEventElement(handler));
}

/// <summary>
/// 无障碍描述。对应 Compose 的 <c>Modifier.semantics { }</c>。
/// 具体 UIA 暴露由桥接层读取 <see cref="SemanticsOwner"/> 完成。
///
/// 这里保留几个常用便利属性，其余属性可以直接写 <see cref="Configuration"/>。
/// </summary>
public sealed class Semantics : SemanticsModifierNode
{
    public override SemanticsConfiguration Configuration { get; } = new();

    /// <summary>朗读描述；映射到 <see cref="SemanticsProperties.ContentDescription"/>。</summary>
    public string? Name
    {
        get => Configuration.Get(SemanticsProperties.ContentDescription);
        set
        {
            if (value is null)
                Configuration.Remove(SemanticsProperties.ContentDescription);
            else
                Configuration.Set(SemanticsProperties.ContentDescription, value);
        }
    }

    /// <summary>状态描述；映射到 <see cref="SemanticsProperties.StateDescription"/>。</summary>
    public string? Value
    {
        get => Configuration.Get(SemanticsProperties.StateDescription);
        set
        {
            if (value is null)
                Configuration.Remove(SemanticsProperties.StateDescription);
            else
                Configuration.Set(SemanticsProperties.StateDescription, value);
        }
    }

    /// <summary>无障碍角色；未设置时返回 null。</summary>
    public SemanticsRole? Role
    {
        get => Configuration.TryGet(SemanticsProperties.Role, out var role) ? role : null;
        set
        {
            if (value.HasValue)
                Configuration.Set(SemanticsProperties.Role, value.Value);
            else
                Configuration.Remove(SemanticsProperties.Role);
        }
    }

    /// <summary>对应 Compose 的 <c>mergeDescendants = true</c>。</summary>
    public bool MergeDescendants
    {
        get => Configuration.IsMergingSemanticsOfDescendants;
        set => Configuration.IsMergingSemanticsOfDescendants = value;
    }

    /// <summary>开关/复选状态；映射到 <see cref="SemanticsProperties.ToggleableState"/>。</summary>
    public ToggleableState? ToggleableState
    {
        get => Configuration.TryGet(SemanticsProperties.ToggleableState, out var value)
            ? value
            : null;
        set
        {
            if (value.HasValue)
                Configuration.Set(SemanticsProperties.ToggleableState, value.Value);
            else
                Configuration.Remove(SemanticsProperties.ToggleableState);
        }
    }

    /// <summary>展开状态；映射到 <see cref="SemanticsProperties.Expanded"/>。</summary>
    public bool? Expanded
    {
        get => Configuration.TryGet(SemanticsProperties.Expanded, out var value) ? value : null;
        set
        {
            if (value.HasValue)
                Configuration.Set(SemanticsProperties.Expanded, value.Value);
            else
                Configuration.Remove(SemanticsProperties.Expanded);
        }
    }

    /// <summary>水平滚动状态；映射到 <see cref="SemanticsProperties.HorizontalScrollAxisRange"/>。</summary>
    public ScrollAxisRange? HorizontalScrollAxisRange
    {
        get => Configuration.Get(SemanticsProperties.HorizontalScrollAxisRange);
        set => SetOrRemove(SemanticsProperties.HorizontalScrollAxisRange, value);
    }

    /// <summary>垂直滚动状态；映射到 <see cref="SemanticsProperties.VerticalScrollAxisRange"/>。</summary>
    public ScrollAxisRange? VerticalScrollAxisRange
    {
        get => Configuration.Get(SemanticsProperties.VerticalScrollAxisRange);
        set => SetOrRemove(SemanticsProperties.VerticalScrollAxisRange, value);
    }

    /// <summary>滚动动作；映射到 <see cref="SemanticsProperties.ScrollBy"/>。</summary>
    public ScrollByAction? ScrollBy
    {
        get => Configuration.Get(SemanticsProperties.ScrollBy);
        set => SetOrRemove(SemanticsProperties.ScrollBy, value);
    }

    /// <summary>按索引滚动动作；映射到 <see cref="SemanticsProperties.ScrollToIndex"/>。</summary>
    public ScrollToIndexAction? ScrollToIndex
    {
        get => Configuration.Get(SemanticsProperties.ScrollToIndex);
        set => SetOrRemove(SemanticsProperties.ScrollToIndex, value);
    }

    /// <summary>可编辑文本；映射到 <see cref="SemanticsProperties.EditableText"/>。</summary>
    public string? EditableText
    {
        get => Configuration.Get(SemanticsProperties.EditableText);
        set => SetOrRemove(SemanticsProperties.EditableText, value);
    }

    /// <summary>设置可编辑文本动作；映射到 <see cref="SemanticsProperties.SetText"/>。</summary>
    public SetTextAction? SetText
    {
        get => Configuration.Get(SemanticsProperties.SetText);
        set => SetOrRemove(SemanticsProperties.SetText, value);
    }

    /// <summary>范围进度信息；映射到 <see cref="SemanticsProperties.ProgressBarRangeInfo"/>。</summary>
    public ProgressBarRangeInfo? ProgressBarRangeInfo
    {
        get => Configuration.Get(SemanticsProperties.ProgressBarRangeInfo);
        set => SetOrRemove(SemanticsProperties.ProgressBarRangeInfo, value);
    }

    /// <summary>设置范围进度动作；映射到 <see cref="SemanticsProperties.SetProgress"/>。</summary>
    public SetProgressAction? SetProgress
    {
        get => Configuration.Get(SemanticsProperties.SetProgress);
        set => SetOrRemove(SemanticsProperties.SetProgress, value);
    }

    /// <summary>集合行列信息；映射到 <see cref="SemanticsProperties.CollectionInfo"/>。</summary>
    public CollectionInfo? CollectionInfo
    {
        get => Configuration.Get(SemanticsProperties.CollectionInfo);
        set => SetOrRemove(SemanticsProperties.CollectionInfo, value);
    }

    /// <summary>集合项位置；映射到 <see cref="SemanticsProperties.CollectionItemInfo"/>。</summary>
    public CollectionItemInfo? CollectionItemInfo
    {
        get => Configuration.Get(SemanticsProperties.CollectionItemInfo);
        set => SetOrRemove(SemanticsProperties.CollectionItemInfo, value);
    }

    /// <summary>可选组标记；映射到 <see cref="SemanticsProperties.SelectableGroup"/>。</summary>
    public bool? SelectableGroup
    {
        get => Configuration.TryGet(SemanticsProperties.SelectableGroup, out var value) ? value : null;
        set
        {
            if (value.HasValue)
                Configuration.Set(SemanticsProperties.SelectableGroup, value.Value);
            else
                Configuration.Remove(SemanticsProperties.SelectableGroup);
        }
    }

    /// <summary>选择模式；映射到 <see cref="SemanticsProperties.SelectionMode"/>。</summary>
    public SelectionMode? SelectionMode
    {
        get => Configuration.TryGet(SemanticsProperties.SelectionMode, out var value) ? value : null;
        set
        {
            if (value.HasValue)
                Configuration.Set(SemanticsProperties.SelectionMode, value.Value);
            else
                Configuration.Remove(SemanticsProperties.SelectionMode);
        }
    }

    /// <summary>加入多选动作；映射到 <see cref="SemanticsProperties.OnAddToSelection"/>。</summary>
    public Action? OnAddToSelection
    {
        get => Configuration.Get(SemanticsProperties.OnAddToSelection);
        set => SetOrRemove(SemanticsProperties.OnAddToSelection, value);
    }

    /// <summary>移出多选动作；映射到 <see cref="SemanticsProperties.OnRemoveFromSelection"/>。</summary>
    public Action? OnRemoveFromSelection
    {
        get => Configuration.Get(SemanticsProperties.OnRemoveFromSelection);
        set => SetOrRemove(SemanticsProperties.OnRemoveFromSelection, value);
    }

    /// <summary>对应 Compose 的 <c>clearAndSetSemantics { }</c>。</summary>
    public bool ClearAndSetSemantics
    {
        get => Configuration.ClearAndSetSemantics;
        set => Configuration.ClearAndSetSemantics = value;
    }

    /// <summary>可空引用统一走这里：null 删除键，非 null 写入键。</summary>
    private void SetOrRemove<T>(SemanticsPropertyKey<T> key, T? value)
        where T : class
    {
        if (value is null)
            Configuration.Remove(key);
        else
            Configuration.Set(key, value);
    }
}

/// <summary>
/// <see cref="Semantics"/> 的不可变描述符，对应 Compose 的 <c>Modifier.semantics { }</c>。
/// 常规模式：描述符持有配置快照（按值相等判复用），同步时把内容整体拷贝进既有节点的配置。
/// 预置节点模式（existingNode 非空）：复用调用方已创建的节点实例，配置由持有它的状态对象直接维护，
/// 描述符的 Configuration 不再写入（仅保留相等键语义：按引用相等判复用）。
/// </summary>
public sealed class SemanticsElement : ModifierNodeElement<Semantics>
{
    public override ModifierTraits Traits => ModifierTraits.HasDelegates;

    public SemanticsElement(SemanticsConfiguration configuration, Semantics? existingNode = null)
    {
        Configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        ExistingNode = existingNode;
    }

    public SemanticsConfiguration Configuration { get; }

    /// <summary>预置节点（状态对象已持有的那一实例）；为空则由描述符新建。</summary>
    public Semantics? ExistingNode { get; }

    internal override ModifierNode? PreferredInstance => ExistingNode;

    protected override Semantics Create()
    {
        var node = ExistingNode ?? new Semantics();
        if (ExistingNode is null)
            node.Configuration.CopyFrom(Configuration);

        return node;
    }

    protected override void Update(Semantics node)
    {
        if (ExistingNode is null)
            node.Configuration.CopyFrom(Configuration);
    }

    public override bool Equals(object? obj) =>
        obj is SemanticsElement other &&
        (ExistingNode is not null || other.ExistingNode is not null
            ? ReferenceEquals(other.ExistingNode, ExistingNode)
            : Configuration.Equals(other.Configuration));

    public override int GetHashCode() =>
        ExistingNode is not null ? HashCode.Combine(ExistingNode) : Configuration.GetHashCode();
}

/// <summary>
/// 视觉缩放/旋转的枢轴比例（分量为节点本地尺寸的比例，0..1）：<c>X = 0.5</c> 表示横向中心。
/// 对应 Compose 的 <c>TransformOrigin</c>；缺省（<see cref="VisualProperties"/> 未声明时）取 <see cref="Center"/>。
/// </summary>
public readonly record struct PivotFraction(double X, double Y)
{
    /// <summary>节点中心 (0.5, 0.5)，缺省枢轴。</summary>
    public static readonly PivotFraction Center = new(0.5, 0.5);

    /// <summary>节点左上角 (0, 0)，从原点缩放/旋转时使用。</summary>
    public static readonly PivotFraction TopLeft = new(0, 0);
}

/// <summary>
/// 元素视觉属性的运行时节点（原 GraphicsLayer 改名并全拆通道）：不透明度、平移、缩放、旋转六个标量通道，
/// 缩放/旋转双枢轴（默认均为中心），逐通道可选插值器，以及层缓存策略。
/// 它不产生绘制指令，只控制宿主节点既有主视觉的呈现属性；渲染与命中测试共用 <see cref="GetTransformMatrix"/>。
/// 链上可出现多个本节点（逐属性 fluent 糖各写各的字段）：有效值由
/// <see cref="ModifierChain.EffectiveVisualProperties"/> 按链序合并（后写覆盖对应字段，钉住节点最后生效）。
/// 直接写属性（描述符更新/命令式）即标记该字段为已设置，供合并读取。
/// </summary>
public sealed class VisualProperties : ModifierNode
{
    private double _opacity = 1;
    private double _translationX;
    private double _translationY;
    private double _scaleX = 1;
    private double _scaleY = 1;
    private double _rotation;
    private PivotFraction _scalePivot = PivotFraction.Center;
    private PivotFraction _rotationPivot = PivotFraction.Center;
    private LayerCachePolicy _cachePolicy = LayerCachePolicy.None;

    internal bool HasOpacity { get; private set; }
    internal bool HasTranslationX { get; private set; }
    internal bool HasTranslationY { get; private set; }
    internal bool HasScaleX { get; private set; }
    internal bool HasScaleY { get; private set; }
    internal bool HasRotation { get; private set; }
    internal bool HasScalePivot { get; private set; }
    internal bool HasRotationPivot { get; private set; }
    internal bool HasCachePolicy { get; private set; }

    /// <summary>整体不透明度（默认 1），与节点自身不透明度相乘。</summary>
    public double Opacity { get => _opacity; set { _opacity = value; HasOpacity = true; } }

    /// <summary>横向平移（默认 0），不受任何枢轴影响。</summary>
    public double TranslationX { get => _translationX; set { _translationX = value; HasTranslationX = true; } }

    /// <summary>纵向平移（默认 0），不受任何枢轴影响。</summary>
    public double TranslationY { get => _translationY; set { _translationY = value; HasTranslationY = true; } }

    /// <summary>横向缩放（默认 1），绕 <see cref="ScalePivot"/>。</summary>
    public double ScaleX { get => _scaleX; set { _scaleX = value; HasScaleX = true; } }

    /// <summary>纵向缩放（默认 1），绕 <see cref="ScalePivot"/>。</summary>
    public double ScaleY { get => _scaleY; set { _scaleY = value; HasScaleY = true; } }

    /// <summary>旋转角（弧度，顺时针为正，默认 0），绕 <see cref="RotationPivot"/>。</summary>
    public double Rotation { get => _rotation; set { _rotation = value; HasRotation = true; } }

    /// <summary>缩放枢轴比例（默认中心），只影响缩放。</summary>
    public PivotFraction ScalePivot { get => _scalePivot; set { _scalePivot = value; HasScalePivot = true; } }

    /// <summary>旋转枢轴比例（默认中心），只影响旋转。</summary>
    public PivotFraction RotationPivot { get => _rotationPivot; set { _rotationPivot = value; HasRotationPivot = true; } }

    public LayerCachePolicy CachePolicy { get => _cachePolicy; set { _cachePolicy = value; HasCachePolicy = true; } }

    /// <summary>逐通道插值器：非空且为 Tween 系时，该通道值变化走组合层服务端补间（终值先行）；为空立即生效；
    /// 弹簧等其余规格按立即生效处理。同一属性只许一层驱动（组合或立即）。</summary>
    public AnimationSpec<float>? OpacityTransition { get; set; }
    public AnimationSpec<float>? TranslationXTransition { get; set; }
    public AnimationSpec<float>? TranslationYTransition { get; set; }
    public AnimationSpec<float>? ScaleXTransition { get; set; }
    public AnimationSpec<float>? ScaleYTransition { get; set; }
    public AnimationSpec<float>? RotationTransition { get; set; }

    public override void Reset()
    {
        _opacity = 1; HasOpacity = false;
        _translationX = 0; HasTranslationX = false;
        _translationY = 0; HasTranslationY = false;
        _scaleX = 1; HasScaleX = false;
        _scaleY = 1; HasScaleY = false;
        _rotation = 0; HasRotation = false;
        _scalePivot = PivotFraction.Center; HasScalePivot = false;
        _rotationPivot = PivotFraction.Center; HasRotationPivot = false;
        _cachePolicy = LayerCachePolicy.None; HasCachePolicy = false;
        OpacityTransition = null;
        TranslationXTransition = null;
        TranslationYTransition = null;
        ScaleXTransition = null;
        ScaleYTransition = null;
        RotationTransition = null;
    }

    /// <summary>把本节点已设置的字段拷进目标（合并读取用，链序后写覆盖）。</summary>
    internal void CopySetFieldsTo(VisualProperties target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (HasOpacity) target.Opacity = _opacity;
        if (HasTranslationX) target.TranslationX = _translationX;
        if (HasTranslationY) target.TranslationY = _translationY;
        if (HasScaleX) target.ScaleX = _scaleX;
        if (HasScaleY) target.ScaleY = _scaleY;
        if (HasRotation) target.Rotation = _rotation;
        if (HasScalePivot) target.ScalePivot = _scalePivot;
        if (HasRotationPivot) target.RotationPivot = _rotationPivot;
        if (HasCachePolicy) target.CachePolicy = _cachePolicy;
        if (OpacityTransition is not null) target.OpacityTransition = OpacityTransition;
        if (TranslationXTransition is not null) target.TranslationXTransition = TranslationXTransition;
        if (TranslationYTransition is not null) target.TranslationYTransition = TranslationYTransition;
        if (ScaleXTransition is not null) target.ScaleXTransition = ScaleXTransition;
        if (ScaleYTransition is not null) target.ScaleYTransition = ScaleYTransition;
        if (RotationTransition is not null) target.RotationTransition = RotationTransition;
    }

    /// <summary>
    /// 六通道值换算成本地矩阵：依次缩放（绕缩放枢轴）、旋转（绕旋转枢轴）、平移。
    /// System.Numerics 用行向量约定：v' = v * M，绕枢轴变换为 T(-pivot) * M * T(pivot)。
    /// 渲染和命中测试必须用同一矩阵，避免两边对“绕哪里转”理解不一致。
    /// </summary>
    public Matrix3x2 GetTransformMatrix(Size size)
    {
        var scaleX = (float)_scaleX;
        var scaleY = (float)_scaleY;
        var rotation = (float)_rotation;
        var tx = (float)_translationX;
        var ty = (float)_translationY;
        if (scaleX == 1f && scaleY == 1f && rotation == 0f && tx == 0f && ty == 0f)
            return Matrix3x2.Identity;

        var spx = (float)(_scalePivot.X * size.Width);
        var spy = (float)(_scalePivot.Y * size.Height);
        var rpx = (float)(_rotationPivot.X * size.Width);
        var rpy = (float)(_rotationPivot.Y * size.Height);

        var matrix = Matrix3x2.Identity;
        if (scaleX != 1f || scaleY != 1f)
        {
            matrix *= Matrix3x2.CreateTranslation(-spx, -spy);
            matrix *= Matrix3x2.CreateScale(scaleX, scaleY);
            matrix *= Matrix3x2.CreateTranslation(spx, spy);
        }

        if (rotation != 0f)
        {
            matrix *= Matrix3x2.CreateTranslation(-rpx, -rpy);
            matrix *= Matrix3x2.CreateRotation(rotation);
            matrix *= Matrix3x2.CreateTranslation(rpx, rpy);
        }

        if (tx != 0f || ty != 0f)
            matrix *= Matrix3x2.CreateTranslation(tx, ty);

        return matrix;
    }
}

/// <summary>
/// <see cref="VisualProperties"/> 的不可变描述符。声明层用它描述视觉属性值与逐通道插值器；
/// 全部参数可空：null 表示本描述符不碰该字段（支持链上多次声明按字段合并，未写保留先写值）。
/// 插值器实例应共享（相等性按引用），每次渲染新建规格实例会使描述符不等、可能重启动画。
/// </summary>
public sealed class VisualPropertiesElement : ModifierNodeElement<VisualProperties>
{
    public VisualPropertiesElement(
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
        LayerCachePolicy? cachePolicy = null)
    {
        Opacity = opacity;
        TranslationX = translationX;
        TranslationY = translationY;
        ScaleX = scaleX;
        ScaleY = scaleY;
        Rotation = rotation;
        ScalePivot = scalePivot;
        RotationPivot = rotationPivot;
        OpacityTransition = opacityTransition;
        TranslationXTransition = translationXTransition;
        TranslationYTransition = translationYTransition;
        ScaleXTransition = scaleXTransition;
        ScaleYTransition = scaleYTransition;
        RotationTransition = rotationTransition;
        CachePolicy = cachePolicy;
    }

    public double? Opacity { get; }
    public double? TranslationX { get; }
    public double? TranslationY { get; }
    public double? ScaleX { get; }
    public double? ScaleY { get; }
    public double? Rotation { get; }
    public PivotFraction? ScalePivot { get; }
    public PivotFraction? RotationPivot { get; }
    public AnimationSpec<float>? OpacityTransition { get; }
    public AnimationSpec<float>? TranslationXTransition { get; }
    public AnimationSpec<float>? TranslationYTransition { get; }
    public AnimationSpec<float>? ScaleXTransition { get; }
    public AnimationSpec<float>? ScaleYTransition { get; }
    public AnimationSpec<float>? RotationTransition { get; }
    public LayerCachePolicy? CachePolicy { get; }

    protected override VisualProperties Create()
    {
        var node = new VisualProperties();
        Apply(node);
        return node;
    }

    protected override void Update(VisualProperties node)
    {
        // 本元素是偏写描述符（只写已声明字段，支撑同链字段级合并）：旧声明未覆盖的字段
        // 须先清回默认再写本趟声明，故清场收进 Update 内部——ModifierChain.Set 不再 Reset。
        node.Reset();
        Apply(node);
    }

    /// <summary>只写本描述符已声明（非空）的字段；其余不动，支撑同链多次声明的字段级合并。</summary>
    private void Apply(VisualProperties node)
    {
        if (Opacity is { } opacity) node.Opacity = opacity;
        if (TranslationX is { } tx) node.TranslationX = tx;
        if (TranslationY is { } ty) node.TranslationY = ty;
        if (ScaleX is { } sx) node.ScaleX = sx;
        if (ScaleY is { } sy) node.ScaleY = sy;
        if (Rotation is { } rotation) node.Rotation = rotation;
        if (ScalePivot is { } scalePivot) node.ScalePivot = scalePivot;
        if (RotationPivot is { } rotationPivot) node.RotationPivot = rotationPivot;
        if (OpacityTransition is not null) node.OpacityTransition = OpacityTransition;
        if (TranslationXTransition is not null) node.TranslationXTransition = TranslationXTransition;
        if (TranslationYTransition is not null) node.TranslationYTransition = TranslationYTransition;
        if (ScaleXTransition is not null) node.ScaleXTransition = ScaleXTransition;
        if (ScaleYTransition is not null) node.ScaleYTransition = ScaleYTransition;
        if (RotationTransition is not null) node.RotationTransition = RotationTransition;
        if (CachePolicy is { } cachePolicy) node.CachePolicy = cachePolicy;
    }

    public override bool Equals(object? obj) =>
        obj is VisualPropertiesElement other &&
        other.Opacity.Equals(Opacity) &&
        other.TranslationX.Equals(TranslationX) &&
        other.TranslationY.Equals(TranslationY) &&
        other.ScaleX.Equals(ScaleX) &&
        other.ScaleY.Equals(ScaleY) &&
        other.Rotation.Equals(Rotation) &&
        other.ScalePivot.Equals(ScalePivot) &&
        other.RotationPivot.Equals(RotationPivot) &&
        ReferenceEquals(other.OpacityTransition, OpacityTransition) &&
        ReferenceEquals(other.TranslationXTransition, TranslationXTransition) &&
        ReferenceEquals(other.TranslationYTransition, TranslationYTransition) &&
        ReferenceEquals(other.ScaleXTransition, ScaleXTransition) &&
        ReferenceEquals(other.ScaleYTransition, ScaleYTransition) &&
        ReferenceEquals(other.RotationTransition, RotationTransition) &&
        other.CachePolicy.Equals(CachePolicy);

    public override int GetHashCode() => HashCode.Combine(
        HashCode.Combine(
            Opacity, TranslationX, TranslationY, ScaleX, ScaleY, Rotation, ScalePivot, RotationPivot),
        HashCode.Combine(
            OpacityTransition, TranslationXTransition, TranslationYTransition, ScaleXTransition,
            ScaleYTransition, RotationTransition, CachePolicy));
}

/// <summary>
/// 网格单元格放置数据（对齐 WinUI Grid 的附加属性）：行/列（0 起）与跨度。
/// 单元格内对齐归子项自身（Align 修饰器），不在放置数据里重复声明。
/// 由 <see cref="GridLayout"/> 在量测/排列时读取。
/// </summary>
public sealed class GridCellPlacement : ModifierNode
{
    public int Row { get; set; }
    public int Column { get; set; }
    public int RowSpan { get; set; } = 1;
    public int ColumnSpan { get; set; } = 1;

    public override void Reset()
    {
        Row = 0;
        Column = 0;
        RowSpan = 1;
        ColumnSpan = 1;
    }
}

/// <summary><see cref="GridCellPlacement"/> 的不可变描述符。</summary>
public sealed class GridCellElement : ModifierNodeElement<GridCellPlacement>
{
    public GridCellElement(
        int row = 0,
        int column = 0,
        int rowSpan = 1,
        int columnSpan = 1)
    {
        Row = row;
        Column = column;
        RowSpan = rowSpan;
        ColumnSpan = columnSpan;
    }

    public int Row { get; }
    public int Column { get; }
    public int RowSpan { get; }
    public int ColumnSpan { get; }

    protected override GridCellPlacement Create() => new()
    {
        Row = Row,
        Column = Column,
        RowSpan = RowSpan,
        ColumnSpan = ColumnSpan,
    };

    protected override void Update(GridCellPlacement node)
    {
        node.Row = Row;
        node.Column = Column;
        node.RowSpan = RowSpan;
        node.ColumnSpan = ColumnSpan;
    }

    public override bool Equals(object? obj) =>
        obj is GridCellElement other &&
        other.Row == Row &&
        other.Column == Column &&
        other.RowSpan == RowSpan &&
        other.ColumnSpan == ColumnSpan;

    public override int GetHashCode() => HashCode.Combine(Row, Column, RowSpan, ColumnSpan);
}

/// <summary>
/// 画布绝对定位数据（对齐 WinUI Canvas 的 Left/Top/Right/Bottom 附加属性）：每边可空，缺省按 0；
/// 未给左时由最终宽减去 Right 与子项宽得到横坐标（纵向同理）。由 <see cref="CanvasLayout"/> 读取。
/// </summary>
public sealed class CanvasPlacement : ModifierNode
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Right { get; set; }
    public double? Bottom { get; set; }

    public override void Reset()
    {
        Left = Top = Right = Bottom = null;
    }
}

/// <summary><see cref="CanvasPlacement"/> 的不可变描述符。</summary>
public sealed class CanvasPlacementElement : ModifierNodeElement<CanvasPlacement>
{
    public CanvasPlacementElement(double? left = null, double? top = null, double? right = null, double? bottom = null)
    {
        Left = left;
        Top = top;
        Right = right;
        Bottom = bottom;
    }

    public double? Left { get; }
    public double? Top { get; }
    public double? Right { get; }
    public double? Bottom { get; }

    protected override CanvasPlacement Create() => new() { Left = Left, Top = Top, Right = Right, Bottom = Bottom };

    protected override void Update(CanvasPlacement node)
    {
        node.Left = Left;
        node.Top = Top;
        node.Right = Right;
        node.Bottom = Bottom;
    }

    public override bool Equals(object? obj) =>
        obj is CanvasPlacementElement other &&
        other.Left.Equals(Left) &&
        other.Top.Equals(Top) &&
        other.Right.Equals(Right) &&
        other.Bottom.Equals(Bottom);

    public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);
}

/// <summary>
/// Flex 子项放置数据（对齐 MS Reactor Yoga 的 Flex 附加属性）：增长/收缩权重、基准尺寸与交叉轴自对齐，
/// 由 <see cref="FlexLayout"/> 读取。默认 Grow=0、Shrink=1、Basis=按内容。
/// </summary>
public sealed class FlexItemPlacement : ModifierNode
{
    public double Grow { get; set; }
    public double Shrink { get; set; } = 1;
    public double? Basis { get; set; }
    public FlexAlignSelf? AlignSelf { get; set; }

    public override void Reset()
    {
        Grow = 0;
        Shrink = 1;
        Basis = null;
        AlignSelf = null;
    }
}

/// <summary><see cref="FlexItemPlacement"/> 的不可变描述符。</summary>
public sealed class FlexItemElement : ModifierNodeElement<FlexItemPlacement>
{
    public FlexItemElement(double grow = 0, double shrink = 1, double? basis = null, FlexAlignSelf? alignSelf = null)
    {
        Grow = grow;
        Shrink = shrink;
        Basis = basis;
        AlignSelf = alignSelf;
    }

    public double Grow { get; }
    public double Shrink { get; }
    public double? Basis { get; }
    public FlexAlignSelf? AlignSelf { get; }

    protected override FlexItemPlacement Create() => new() { Grow = Grow, Shrink = Shrink, Basis = Basis, AlignSelf = AlignSelf };

    protected override void Update(FlexItemPlacement node)
    {
        node.Grow = Grow;
        node.Shrink = Shrink;
        node.Basis = Basis;
        node.AlignSelf = AlignSelf;
    }

    public override bool Equals(object? obj) =>
        obj is FlexItemElement other &&
        other.Grow.Equals(Grow) &&
        other.Shrink.Equals(Shrink) &&
        other.Basis.Equals(Basis) &&
        other.AlignSelf == AlignSelf;

    public override int GetHashCode() => HashCode.Combine(Grow, Shrink, Basis, AlignSelf);
}

/// <summary>
/// 子项自身对齐数据（对齐 Avalonia Layoutable 的 HorizontalAlignment/VerticalAlignment，
/// 但不进 Element 基类——挂修饰器链，由父容器在排列时读取）：每轴可空，空表示该轴未声明、
/// 按父容器规则回退（Box/Row/Column 回退内容对齐、Grid 回退 Stretch）。
/// 多个 Align 节点并存时按轴取第一个非空值（糖函数可叠加，如 AlignRight().AlignBottom()）。
/// </summary>
public sealed class AlignPlacement : ModifierNode
{
    public HorizontalAlignment? Horizontal { get; set; }
    public VerticalAlignment? Vertical { get; set; }

    public override void Reset()
    {
        Horizontal = null;
        Vertical = null;
    }
}

/// <summary><see cref="AlignPlacement"/> 的不可变描述符。</summary>
public sealed class AlignElement : ModifierNodeElement<AlignPlacement>
{
    public AlignElement(HorizontalAlignment? horizontal = null, VerticalAlignment? vertical = null)
    {
        Horizontal = horizontal;
        Vertical = vertical;
    }

    public HorizontalAlignment? Horizontal { get; }
    public VerticalAlignment? Vertical { get; }

    protected override AlignPlacement Create() => new() { Horizontal = Horizontal, Vertical = Vertical };

    protected override void Update(AlignPlacement node)
    {
        node.Horizontal = Horizontal;
        node.Vertical = Vertical;
    }

    public override bool Equals(object? obj) =>
        obj is AlignElement other && other.Horizontal == Horizontal && other.Vertical == Vertical;

    public override int GetHashCode() => HashCode.Combine(Horizontal, Vertical);
}

/// <summary>
/// Row/Column 子项主轴权重数据（对应 Compose 的 RowScope/ColumnScope.weight）：
/// 由 RowLayout/ColumnLayout 在量测期按比例分配剩余主轴空间；主轴无限时忽略（按期望尺寸量测）。
/// </summary>
public sealed class WeightPlacement : ModifierNode
{
    public float Weight { get; set; } = 1;
    public bool Fill { get; set; } = true;

    public override void Reset()
    {
        Weight = 1;
        Fill = true;
    }
}

/// <summary><see cref="WeightPlacement"/> 的不可变描述符。权重必须为正。</summary>
public sealed class WeightElement : ModifierNodeElement<WeightPlacement>
{
    public WeightElement(float weight = 1, bool fill = true)
    {
        if (weight <= 0)
            throw new ArgumentOutOfRangeException(nameof(weight), weight, "Weight must be positive.");
        Weight = weight;
        Fill = fill;
    }

    public float Weight { get; }
    public bool Fill { get; }

    protected override WeightPlacement Create() => new() { Weight = Weight, Fill = Fill };

    protected override void Update(WeightPlacement node)
    {
        node.Weight = Weight;
        node.Fill = Fill;
    }

    public override bool Equals(object? obj) =>
        obj is WeightElement other && other.Weight.Equals(Weight) && other.Fill == Fill;

    public override int GetHashCode() => HashCode.Combine(Weight, Fill);
}
