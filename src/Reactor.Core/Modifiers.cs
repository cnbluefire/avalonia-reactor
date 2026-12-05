using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;

namespace Reactor.Core;

public delegate Size MeasureNext(Constraints constraints);

public delegate void PlaceNext(Point position);

public delegate void DrawNext(DrawScope scope);

public delegate Node? HitTestNext(Point point);

/// <summary>测量阶段传给节点和 modifier 的上下文。</summary>
public sealed class MeasureContext
{
    public ITextShaper? TextShaper { get; init; }

    public double Density { get; init; } = 1;
}

/// <summary>定位阶段的上下文。</summary>
public sealed class PlacementContext
{
    public double Density { get; init; } = 1;
}

/// <summary>命中阶段的上下文。</summary>
public sealed class HitTestContext
{
    public double Density { get; init; } = 1;
}

public sealed class MeasureScope
{
    internal MeasureScope(Node node, MeasureContext context)
    {
        Node = node;
        Context = context;
    }

    public Node Node { get; }

    public MeasureContext Context { get; }

    public ITextShaper? TextShaper => Context.TextShaper;

    public Size MeasureChild(Node child, Constraints constraints) =>
        child.Measure(constraints, Context);

    public Size MeasureChild(Node child, double maxWidth, double maxHeight) =>
        child.Measure(Constraints.Loose(maxWidth, maxHeight), Context);
}

public sealed class PlacementScope
{
    internal PlacementScope(Node node, PlacementContext context, Point offset)
    {
        Node = node;
        Context = context;
        Offset = offset;
    }

    public Node Node { get; }

    public PlacementContext Context { get; }

    /// <summary>当前布局包装器累积的偏移。Padding 用它把子节点整体推开。</summary>
    public Point Offset { get; }

    public void PlaceChild(Node child, Point position) =>
        child.Place(new Point(Offset.X + position.X, Offset.Y + position.Y), Context);

    public PlacementScope WithOffset(Point offset) =>
        new(Node, Context, new Point(Offset.X + offset.X, Offset.Y + offset.Y));
}

public sealed class HitTestScope
{
    internal HitTestScope(Node node, HitTestContext context)
    {
        Node = node;
        Context = context;
    }

    public Node Node { get; }

    public HitTestContext Context { get; }
}

/// <summary>
/// 挂在节点上的一段行为。默认什么都不做，只把调用转给下一个。
/// 顺序就是语义：先加的在外层，后加的在内层。
/// </summary>
public abstract class ModifierNode
{
    public virtual Size Measure(MeasureScope scope, Constraints constraints, MeasureNext next) =>
        next(constraints);

    public virtual void Place(PlacementScope scope, Point position, PlaceNext next) =>
        next(position);

    public virtual void Draw(DrawScope scope, DrawNext next) =>
        next(scope);

    public virtual Node? HitTest(HitTestScope scope, Point point, HitTestNext next) =>
        next(point);
}

/// <summary>有序 modifier 列表。负责把链式调用折叠成一次调用。</summary>
public sealed class ModifierChain : IReadOnlyList<ModifierNode>
{
    private readonly List<ModifierNode> _items = new();

    public int Count => _items.Count;

    public ModifierNode this[int index] => _items[index];

    public void Add(ModifierNode modifier) => _items.Add(modifier);

    public void Insert(int index, ModifierNode modifier) => _items.Insert(index, modifier);

    public bool Remove(ModifierNode modifier) => _items.Remove(modifier);

    public void Clear() => _items.Clear();

    public Size Measure(MeasureScope scope, Constraints constraints, MeasureNext core)
    {
        var next = core;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var modifier = _items[i];
            var inner = next;
            next = c => modifier.Measure(scope, c, inner);
        }

        return next(constraints);
    }

    public void Place(PlacementScope scope, Point position, PlaceNext core)
    {
        var next = core;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var modifier = _items[i];
            var inner = next;
            next = p => modifier.Place(scope, p, inner);
        }

        next(position);
    }

    public void Draw(DrawScope scope, DrawNext core)
    {
        var next = core;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var modifier = _items[i];
            var inner = next;
            next = s => modifier.Draw(s, inner);
        }

        next(scope);
    }

    public Node? HitTest(HitTestScope scope, Point point, HitTestNext core)
    {
        var next = core;
        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var modifier = _items[i];
            var inner = next;
            next = p => modifier.HitTest(scope, p, inner);
        }

        return next(point);
    }

    public IEnumerator<ModifierNode> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>一个可以点击的目标。PointerRouter 只认这个接口，不认具体控件。</summary>
public interface IClickable
{
    bool Enabled { get; }

    bool Hovered { get; }

    bool Pressed { get; }

    void SetHovered(bool value);

    void SetPressed(bool value);

    void Invoke();
}

/// <summary>给节点加背景色。绘制在内容之前。</summary>
public sealed class Background : ModifierNode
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
        scope.Fill(scope.Node.Bounds, Radius, Color);
        next(scope);
    }
}

/// <summary>给节点加边框。绘制在内容之后。</summary>
public sealed class Border : ModifierNode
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
        scope.Stroke(scope.Node.Bounds, Radius, Color, Width);
    }
}

/// <summary>给子树加裁剪。绘制时压栈，命中时先检查裁剪矩形。</summary>
public sealed class Clip : ModifierNode
{
    public Clip(Thickness? insets = null, CornerRadius radius = default)
    {
        Insets = insets ?? Thickness.Zero;
        Radius = radius;
    }

    public Thickness Insets { get; set; }

    public CornerRadius Radius { get; set; }

    public Rect GetClipRect(Node node) => node.Bounds.Deflate(Insets);

    public override void Draw(DrawScope scope, DrawNext next)
    {
        scope.PushClip(GetClipRect(scope.Node), Radius);
        try
        {
            next(scope);
        }
        finally
        {
            scope.Pop();
        }
    }

    public override Node? HitTest(HitTestScope scope, Point point, HitTestNext next)
    {
        if (!GetClipRect(scope.Node).Contains(point))
            return null;

        return next(point);
    }
}

/// <summary>点击手势。负责 hover/press 状态和最终回调，不做全局路由。</summary>
public sealed class Clickable : ModifierNode, IClickable
{
    public Clickable(Action? onClick = null)
    {
        OnClick = onClick;
    }

    public Action? OnClick { get; set; }

    public bool Enabled { get; set; } = true;

    public bool Hovered { get; private set; }

    public bool Pressed { get; private set; }

    public void SetHovered(bool value) => Hovered = value;

    public void SetPressed(bool value) => Pressed = value;

    public void Invoke()
    {
        if (Enabled)
            OnClick?.Invoke();
    }

    public override Node? HitTest(HitTestScope scope, Point point, HitTestNext next) =>
        Enabled ? next(point) : null;
}

/// <summary>焦点链标记。具体 Tab 顺序和键盘分发由 FocusManager 负责。</summary>
public sealed class Focusable : ModifierNode
{
    public int TabIndex { get; set; }

    public bool IsFocused { get; internal set; }
}

/// <summary>无障碍描述。具体 UIA 暴露由 SemanticsBridge 负责。</summary>
public sealed class Semantics : ModifierNode
{
    public string? Role { get; set; }

    public string? Name { get; set; }

    public string? Value { get; set; }
}

/// <summary>显式要求把这个节点提升成独立层。</summary>
public sealed class GraphicsLayer : ModifierNode
{
    public double Opacity { get; set; } = 1;

    public Matrix3x2 Transform { get; set; } = Matrix3x2.Identity;

    public LayerCachePolicy CachePolicy { get; set; } = LayerCachePolicy.None;
}

/// <summary>原始指针事件入口。具体手势识别由 GestureDetector 负责。</summary>
public sealed class PointerInput : ModifierNode
{
    public Action<PointerEvent>? OnPointerEvent { get; set; }

    public override Node? HitTest(HitTestScope scope, Point point, HitTestNext next) =>
        next(point);
}
