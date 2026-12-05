using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;

namespace Reactor.Core;

public delegate void DrawNext(DrawScope scope);

/// <summary>测量阶段传给节点和布局策略的上下文。</summary>
public sealed class MeasureContext
{
    public ITextShaper? TextShaper { get; init; }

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
/// </summary>
public abstract class ModifierNode
{
    public virtual void Draw(DrawScope scope, DrawNext next) => next(scope);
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

    public T? Find<T>() where T : class
    {
        foreach (var modifier in _items)
        {
            if (modifier is T match)
                return match;
        }

        return null;
    }

    public IEnumerable<T> FindAll<T>() where T : class
    {
        foreach (var modifier in _items)
        {
            if (modifier is T match)
                yield return match;
        }
    }

    public IEnumerator<ModifierNode> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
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

    /// <summary>
    /// 命中用的本地裁剪矩形。Compose 的层裁剪在本地坐标里做，
    /// 所以这里从 (0,0) 起算，而不是用绝对 Bounds。
    /// </summary>
    public Rect GetLocalClipRect(Node node) =>
        new Rect(0, 0, node.Size.Width, node.Size.Height).Deflate(Insets);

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
