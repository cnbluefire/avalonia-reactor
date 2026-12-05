using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Reactor.Core;

public enum NodeKind
{
    Container,
    Text,
    Image,
    Path,
    Custom,
}

/// <summary>节点的稳定身份。跨帧保留，用来做新旧对比和状态绑定。</summary>
public readonly record struct NodeId(long Value)
{
    private static long _next;

    public static NodeId Next() => new(Interlocked.Increment(ref _next));

    public override string ToString() => $"n{Value}";
}

/// <summary>
/// 长期存在的 UI 节点。它保存父子关系、布局结果、modifier 链；
/// 不保存声明式参数（那是 Element 的职责）。
/// </summary>
public abstract class Node
{
    private readonly NodeList _children;

    protected Node(NodeKind kind)
    {
        Id = NodeId.Next();
        Kind = kind;
        _children = new NodeList(this);
    }

    public NodeId Id { get; }

    public NodeKind Kind { get; }

    public Node? Parent { get; internal set; }

    public NodeList Children => _children;

    public ModifierChain Modifiers { get; } = new();

    public LayoutBehavior Layout { get; set; } = LeafLayout.Instance;

    public Size Size { get; private set; }

    public Point Position { get; private set; }

    public Rect Bounds => new(Position.X, Position.Y, Size.Width, Size.Height);

    public bool IsVisible { get; set; } = true;

    public double Opacity { get; set; } = 1;

    public int ZIndex { get; set; }

    public bool IsHitTestVisible { get; set; } = true;

    /// <summary>节点上的附加数据。协调器用它保存 Key 等身份信息，Core 不解释它。</summary>
    public object? Tag { get; set; }

    /// <summary>本节点的绘制结果是否还有效。失效后所属层需要重新生成 DrawList。</summary>
    public bool IsDrawValid { get; private set; }

    public bool IsMeasureValid { get; private set; }

    public bool IsArrangeValid { get; private set; }

    public Node Add(params Node[] children)
    {
        foreach (var child in children)
            _children.Add(child);

        return this;
    }

    public Size Measure(Constraints constraints, MeasureContext context)
    {
        var scope = new MeasureScope(this, context);
        Size = Modifiers.Measure(scope, constraints, c => MeasureCore(c, context));
        IsMeasureValid = true;
        IsDrawValid = false;
        return Size;
    }

    protected virtual Size MeasureCore(Constraints constraints, MeasureContext context) =>
        Layout.Measure(this, constraints, new MeasureScope(this, context));

    public void Place(Point position, PlacementContext context)
    {
        var scope = new PlacementScope(this, context, Point.Zero);
        Modifiers.Place(scope, position, p =>
        {
            Position = p;
            PlaceCore(context);
        });
        IsArrangeValid = true;
        IsDrawValid = false;
    }

    protected virtual void PlaceCore(PlacementContext context) =>
        Layout.Place(this, new PlacementScope(this, context, Point.Zero));

    public void Draw(DrawList list, DrawContext context)
    {
        if (!IsVisible || Opacity <= 0)
            return;

        var scope = new DrawScope(this, list, context);
        Modifiers.Draw(scope, s =>
        {
            DrawCore(s);
            foreach (var child in PaintOrder())
                child.Draw(list, context);
        });
        scope.EnsureBalanced();
        IsDrawValid = true;
    }

    protected virtual void DrawCore(DrawScope scope)
    {
    }

    /// <summary>画序：ZIndex 升序，同 z 保持文档顺序。</summary>
    public IEnumerable<Node> PaintOrder()
    {
        if (_children.Count <= 1)
            return _children;

        return _children
            .Select((child, index) => (child, index))
            .OrderBy(pair => pair.child.ZIndex)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.child);
    }

    public Node? HitTest(Point point, HitTestContext context)
    {
        if (!IsVisible || Opacity <= 0)
            return null;

        var scope = new HitTestScope(this, context);
        return Modifiers.HitTest(scope, point, p => HitTestCore(p, context));
    }

    protected virtual Node? HitTestCore(Point point, HitTestContext context)
    {
        if (!Bounds.Contains(point))
            return null;

        foreach (var child in PaintOrder().Reverse())
        {
            var hit = child.HitTest(point, context);
            if (hit != null)
                return hit;
        }

        return IsHitTestVisible ? this : null;
    }

    public T? FindAncestor<T>() where T : class
    {
        for (Node? node = this; node != null; node = node.Parent)
        {
            foreach (var modifier in node.Modifiers)
            {
                if (modifier is T match)
                    return match;
            }
        }

        return null;
    }

    public IClickable? FindClickable() => FindAncestor<IClickable>();

    public void InvalidateMeasure()
    {
        if (!IsMeasureValid && !IsArrangeValid && !IsDrawValid)
            return;

        IsMeasureValid = false;
        IsArrangeValid = false;
        IsDrawValid = false;
        Parent?.InvalidateMeasure();
    }

    public void InvalidateArrange()
    {
        if (!IsArrangeValid && !IsDrawValid)
            return;

        IsArrangeValid = false;
        IsDrawValid = false;
        Parent?.InvalidateArrange();
    }

    public void InvalidateDraw()
    {
        if (!IsDrawValid)
            return;

        IsDrawValid = false;
        Parent?.InvalidateDraw();
    }

    public override string ToString() => $"{Kind}#{Id.Value} {Bounds}";
}

/// <summary>
/// 节点的子节点集合。所有结构修改都在这里统一维护 Parent 和脏标记。
/// </summary>
public sealed class NodeList : IReadOnlyList<Node>
{
    private readonly List<Node> _items = new();
    private readonly Node _owner;

    internal NodeList(Node owner)
    {
        _owner = owner;
    }

    public int Count => _items.Count;

    public Node this[int index] => _items[index];

    public void Add(Node child) => Insert(_items.Count, child);

    public void Insert(int index, Node child)
    {
        if (child is null)
            throw new ArgumentNullException(nameof(child));

        if (child.Parent != null)
            throw new InvalidOperationException("Node already has a parent.");

        if (index < 0 || index > _items.Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        child.Parent = _owner;
        _items.Insert(index, child);
        _owner.InvalidateMeasure();
    }

    public bool Remove(Node child)
    {
        if (!_items.Remove(child))
            return false;

        child.Parent = null;
        _owner.InvalidateMeasure();
        return true;
    }

    public void RemoveAt(int index)
    {
        var child = _items[index];
        _items.RemoveAt(index);
        child.Parent = null;
        _owner.InvalidateMeasure();
    }

    public void Clear()
    {
        foreach (var child in _items)
            child.Parent = null;

        _items.Clear();
        _owner.InvalidateMeasure();
    }

    public int IndexOf(Node child) => _items.IndexOf(child);

    public void Move(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= _items.Count)
            throw new ArgumentOutOfRangeException(nameof(oldIndex));

        if (newIndex < 0 || newIndex >= _items.Count)
            throw new ArgumentOutOfRangeException(nameof(newIndex));

        if (oldIndex == newIndex)
            return;

        var child = _items[oldIndex];
        _items.RemoveAt(oldIndex);
        _items.Insert(newIndex, child);
        _owner.InvalidateMeasure();
    }

    public void Move(Node child, int newIndex)
    {
        var oldIndex = IndexOf(child);
        if (oldIndex < 0)
            throw new InvalidOperationException("Node is not a child of this owner.");

        Move(oldIndex, newIndex);
    }

    public IEnumerator<Node> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>通用容器节点。具体排列方式由 Layout 决定。</summary>
public sealed class ContainerNode : Node
{
    public ContainerNode(LayoutBehavior? layout = null) : base(NodeKind.Container)
    {
        Layout = layout ?? LeafLayout.Instance;
    }
}

/// <summary>文本节点。它只持有 ITextLayout，不做整形。</summary>
public sealed class TextNode : Node
{
    private readonly ITextShaper _shaper;
    private string _text;
    private TextStyle _style;
    private double _maxWidth;
    private ITextLayout? _layout;
    private double _layoutMaxWidth = double.NaN;

    public TextNode(ITextShaper shaper, string text, TextStyle style, double maxWidth = double.PositiveInfinity)
        : base(NodeKind.Text)
    {
        _shaper = shaper;
        _text = text;
        _style = style;
        _maxWidth = maxWidth;
    }

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;

            _text = value;
            InvalidateLayout();
        }
    }

    public TextStyle Style
    {
        get => _style;
        set
        {
            if (_style == value)
                return;

            _style = value;
            InvalidateLayout();
        }
    }

    public double MaxWidth
    {
        get => _maxWidth;
        set
        {
            if (_maxWidth.Equals(value))
                return;

            _maxWidth = value;
            InvalidateLayout();
        }
    }

    public ITextLayout? LastLayout => _layout;

    private void InvalidateLayout()
    {
        _layout = null;
        _layoutMaxWidth = double.NaN;
        InvalidateMeasure();
    }

    private ITextLayout GetLayout(Constraints constraints)
    {
        var maxWidth = Math.Min(constraints.MaxWidth, _maxWidth);
        if (double.IsNaN(maxWidth) || maxWidth < 0)
            maxWidth = 0;

        if (_layout != null && _layoutMaxWidth.Equals(maxWidth))
            return _layout;

        _layout = _shaper.Create(_text, _style, maxWidth);
        _layoutMaxWidth = maxWidth;
        return _layout;
    }

    protected override Size MeasureCore(Constraints constraints, MeasureContext context)
    {
        var layout = GetLayout(constraints);
        return constraints.Constrain(layout.Size);
    }

    protected override void DrawCore(DrawScope scope)
    {
        if (_layout == null)
            GetLayout(Constraints.Loose(_maxWidth, double.PositiveInfinity));

        if (_layout != null)
            scope.Text(_layout, Position, _style.Color);
    }
}

public enum Stretch
{
    None,
    Fill,
    Uniform,
    UniformToFill,
}

/// <summary>图片节点。Core 只持有 IImage，具体纹理由后端解释。</summary>
public sealed class ImageNode : Node
{
    public ImageNode(IImage image) : base(NodeKind.Image)
    {
        Image = image;
    }

    public IImage Image { get; set; }

    public Stretch Stretch { get; set; } = Stretch.Uniform;

    public Size? DesiredSize { get; set; }

    protected override Size MeasureCore(Constraints constraints, MeasureContext context) =>
        constraints.Constrain(DesiredSize ?? Image.Size);

    protected override void DrawCore(DrawScope scope) =>
        scope.Image(Image, Bounds);
}
