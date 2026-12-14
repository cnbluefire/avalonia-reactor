using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Reactor.Core;

/// <summary>矢量图树中的节点基类（组或路径）。</summary>
public abstract class VectorNode
{
    protected VectorNode(string name) => Name = name ?? string.Empty;

    /// <summary>节点名称（对应 SVG 的 id 或 VectorDrawable 的 name）。</summary>
    public string Name { get; }
}

/// <summary>
/// 矢量组（对应 Compose 的 <c>VectorGroup</c> / VectorDrawable 的 <c>&lt;group&gt;</c>）：
/// 变换按"缩放、旋转、平移"顺序作用（旋转/缩放绕枢轴点），可整组设透明与路径裁剪。
/// </summary>
public sealed class VectorGroup : VectorNode
{
    public VectorGroup(
        string name = "",
        double rotation = 0,
        double pivotX = 0,
        double pivotY = 0,
        double scaleX = 1,
        double scaleY = 1,
        double translationX = 0,
        double translationY = 0,
        double alpha = 1,
        IReadOnlyList<PathNode>? clipPathData = null,
        IReadOnlyList<VectorNode>? children = null)
        : base(name)
    {
        Rotation = rotation;
        PivotX = pivotX;
        PivotY = pivotY;
        ScaleX = scaleX;
        ScaleY = scaleY;
        TranslationX = translationX;
        TranslationY = translationY;
        Alpha = alpha;
        ClipPathData = clipPathData is { Count: > 0 } ? clipPathData.ToArray() : null;
        Children = children is { Count: > 0 } ? children.ToArray() : Array.Empty<VectorNode>();
    }

    /// <summary>旋转角（度，顺时针为正）。</summary>
    public double Rotation { get; }

    /// <summary>旋转/缩放的枢轴 X。</summary>
    public double PivotX { get; }

    /// <summary>旋转/缩放的枢轴 Y。</summary>
    public double PivotY { get; }

    public double ScaleX { get; }

    public double ScaleY { get; }

    public double TranslationX { get; }

    public double TranslationY { get; }

    /// <summary>整组透明（0..1，越界钳制；与子级透明相乘）。</summary>
    public double Alpha { get; }

    /// <summary>裁剪路径（可空）。</summary>
    public IReadOnlyList<PathNode>? ClipPathData { get; }

    public IReadOnlyList<VectorNode> Children { get; }
}

/// <summary>
/// 一条矢量路径（对应 Compose 的 <c>VectorPath</c>）：路径数据 + 填充/描边画刷与属性。
/// </summary>
public sealed class VectorPath : VectorNode
{
    public VectorPath(
        IReadOnlyList<PathNode> pathData,
        string name = "",
        PathFillType pathFillType = PathFillType.NonZero,
        Brush? fill = null,
        double fillAlpha = 1,
        Brush? stroke = null,
        double strokeAlpha = 1,
        double strokeLineWidth = 0,
        StrokeLineCap strokeLineCap = StrokeLineCap.Butt,
        StrokeLineJoin strokeLineJoin = StrokeLineJoin.Miter,
        double strokeLineMiter = 4)
        : base(name)
    {
        ArgumentNullException.ThrowIfNull(pathData);
        PathData = pathData.Count == 0 ? Array.Empty<PathNode>() : pathData.ToArray();
        FillType = pathFillType;
        Fill = fill;
        FillAlpha = fillAlpha;
        Stroke = stroke;
        StrokeAlpha = strokeAlpha;
        StrokeLineWidth = strokeLineWidth;
        StrokeLineCap = strokeLineCap;
        StrokeLineJoin = strokeLineJoin;
        StrokeLineMiter = strokeLineMiter;
    }

    public IReadOnlyList<PathNode> PathData { get; }

    public PathFillType FillType { get; }

    /// <summary>填充画刷（为空不填充）。</summary>
    public Brush? Fill { get; }

    public double FillAlpha { get; }

    /// <summary>描边画刷（为空不描边）。</summary>
    public Brush? Stroke { get; }

    public double StrokeAlpha { get; }

    /// <summary>描边宽（viewport 单位；≤0 不描边）。</summary>
    public double StrokeLineWidth { get; }

    public StrokeLineCap StrokeLineCap { get; }

    public StrokeLineJoin StrokeLineJoin { get; }

    public double StrokeLineMiter { get; }
}

/// <summary>
/// 矢量图（对应 Compose 的 <c>ImageVector</c>）：由 viewport 定义虚拟画布（路径坐标系），
/// 由固有尺寸定义未指定大小时的自然尺寸，根组承载全部路径与分组变换。
/// 不可变，可跨帧复用引用以触发身份比较优化。
/// </summary>
public sealed class VectorImage
{
    public VectorImage(
        string name,
        double defaultWidth,
        double defaultHeight,
        double viewportWidth,
        double viewportHeight,
        VectorGroup root,
        Color? tintColor = null)
    {
        if (viewportWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportWidth), "Viewport width must be positive.");
        if (viewportHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportHeight), "Viewport height must be positive.");

        Name = name ?? string.Empty;
        DefaultWidth = defaultWidth;
        DefaultHeight = defaultHeight;
        ViewportWidth = viewportWidth;
        ViewportHeight = viewportHeight;
        Root = root ?? throw new ArgumentNullException(nameof(root));
        TintColor = tintColor;
    }

    public string Name { get; }

    /// <summary>固有宽度（未指定尺寸时的自然尺寸）。</summary>
    public double DefaultWidth { get; }

    /// <summary>固有高度。</summary>
    public double DefaultHeight { get; }

    /// <summary>viewport 宽（路径坐标系）。</summary>
    public double ViewportWidth { get; }

    /// <summary>viewport 高。</summary>
    public double ViewportHeight { get; }

    public VectorGroup Root { get; }

    /// <summary>整体染色（节点，未设 Tint 时用此处）：每条路径填充/描边色被替换为它，透明度不变。</summary>
    public Color? TintColor { get; }

    internal void DrawTo(DrawScope scope, Rect dest, Color? tint)
    {
        if (dest.Width <= 0 || dest.Height <= 0)
            return;

        var scale = Matrix3x2.CreateScale(
                (float)(dest.Width / ViewportWidth), (float)(dest.Height / ViewportHeight))
            * Matrix3x2.CreateTranslation((float)dest.X, (float)dest.Y);
        scope.PushTransform(scale);
        try
        {
            DrawGroup(scope, Root, 1, tint ?? TintColor);
        }
        finally
        {
            scope.Pop();
        }
    }

    static void DrawGroup(DrawScope scope, VectorGroup group, double inheritedAlpha, Color? tint)
    {
        var pushed = 0;
        var alpha = inheritedAlpha * Clamp01(group.Alpha);

        if (group.Rotation != 0 || group.ScaleX != 1 || group.ScaleY != 1 ||
            group.TranslationX != 0 || group.TranslationY != 0)
        {
            scope.PushTransform(GroupMatrix(group));
            pushed++;
        }

        if (group.ClipPathData is { Count: > 0 } clip)
        {
            scope.PushPathClip(clip);
            pushed++;
        }

        foreach (var child in group.Children)
        {
            switch (child)
            {
                case VectorGroup subgroup:
                    DrawGroup(scope, subgroup, alpha, tint);
                    break;
                case VectorPath path:
                    DrawPath(scope, path, alpha, tint);
                    break;
            }
        }

        for (var i = 0; i < pushed; i++)
            scope.Pop();
    }

    static void DrawPath(DrawScope scope, VectorPath path, double alpha, Color? tint)
    {
        // tint 只重着色路径已声明的填充/描边，绝不凭空发明填充或描边
        // （此前 tint 存在即描边宽 1 全字形描边一圈，图标整体粗一圈）。
        if (path.Fill is { } definedFill)
        {
            var fillBrush = tint is { } tintFill ? Brush.Solid(tintFill) : definedFill;
            var a = alpha * Clamp01(path.FillAlpha);
            if (a > 0)
                scope.FillPath(path.PathData, Scaled(fillBrush, a), path.FillType);
        }

        if (path.Stroke is { } definedStroke && path.StrokeLineWidth > 0)
        {
            var strokeBrush = tint is { } tintStroke ? Brush.Solid(tintStroke) : definedStroke;
            var a = alpha * Clamp01(path.StrokeAlpha);
            if (a > 0)
            {
                scope.StrokePath(
                    path.PathData, Scaled(strokeBrush, a), path.StrokeLineWidth,
                    path.StrokeLineCap, path.StrokeLineJoin, path.StrokeLineMiter);
            }
        }
    }

    /// <summary>透明度为 1 时原样用画刷（避免无谓复制），其余经 <see cref="Brush.WithAlpha"/> 连乘。</summary>
    static Brush Scaled(Brush brush, double alpha) => alpha >= 1 ? brush : brush.WithAlpha(alpha);

    /// <summary>
    /// 组变换矩阵（行向量约定：作用顺序为平移负枢轴 → 缩放 → 旋转 → 平移枢轴 → 平移偏移）。
    /// </summary>
    static Matrix3x2 GroupMatrix(VectorGroup group) =>
        Matrix3x2.CreateTranslation((float)-group.PivotX, (float)-group.PivotY)
        * Matrix3x2.CreateScale((float)group.ScaleX, (float)group.ScaleY)
        * Matrix3x2.CreateRotation((float)(group.Rotation * Math.PI / 180))
        * Matrix3x2.CreateTranslation((float)group.PivotX, (float)group.PivotY)
        * Matrix3x2.CreateTranslation((float)group.TranslationX, (float)group.TranslationY);

    static double Clamp01(double value) => Math.Clamp(value, 0, 1);
}

/// <summary>
/// 矢量图构建器（对应 Compose 的 <c>ImageVector.Builder</c>）：单次使用，
/// 以分组栈拼装组树后 <see cref="Build"/> 成不可变 <see cref="VectorImage"/>。
/// </summary>
public sealed class VectorImageBuilder
{
    private readonly List<GroupBuilder> _stack = new();
    private readonly string _name;
    private readonly double _defaultWidth;
    private readonly double _defaultHeight;
    private readonly double _viewportWidth;
    private readonly double _viewportHeight;
    private readonly Color? _tintColor;
    private bool _consumed;

    public VectorImageBuilder(
        string name = "",
        double defaultWidth = 24,
        double defaultHeight = 24,
        double viewportWidth = 24,
        double viewportHeight = 24,
        Color? tintColor = null)
    {
        _name = name;
        _defaultWidth = defaultWidth;
        _defaultHeight = defaultHeight;
        _viewportWidth = viewportWidth;
        _viewportHeight = viewportHeight;
        _tintColor = tintColor;
        _stack.Add(new GroupBuilder());
    }

    /// <summary>在当前组添加一条路径（路径数据对象）。</summary>
    public VectorImageBuilder AddPath(
        IReadOnlyList<PathNode> pathData,
        string name = "",
        PathFillType pathFillType = PathFillType.NonZero,
        Brush? fill = null,
        double fillAlpha = 1,
        Brush? stroke = null,
        double strokeAlpha = 1,
        double strokeLineWidth = 0,
        StrokeLineCap strokeLineCap = StrokeLineCap.Butt,
        StrokeLineJoin strokeLineJoin = StrokeLineJoin.Miter,
        double strokeLineMiter = 4)
    {
        EnsureNotConsumed();
        Current.Children.Add(new VectorPath(
            pathData, name, pathFillType, fill, fillAlpha,
            stroke, strokeAlpha, strokeLineWidth, strokeLineCap, strokeLineJoin, strokeLineMiter));
        return this;
    }

    /// <summary>在当前组添加一条路径（SVG 路径字符串，内部经 <see cref="PathParser"/> 解析）。</summary>
    public VectorImageBuilder AddPath(
        string pathData,
        string name = "",
        PathFillType pathFillType = PathFillType.NonZero,
        Brush? fill = null,
        double fillAlpha = 1,
        Brush? stroke = null,
        double strokeAlpha = 1,
        double strokeLineWidth = 0,
        StrokeLineCap strokeLineCap = StrokeLineCap.Butt,
        StrokeLineJoin strokeLineJoin = StrokeLineJoin.Miter,
        double strokeLineMiter = 4) =>
        AddPath(
            PathParser.Parse(pathData), name, pathFillType, fill, fillAlpha,
            stroke, strokeAlpha, strokeLineWidth, strokeLineCap, strokeLineJoin, strokeLineMiter);

    /// <summary>进入一个子组（后续添加归入该组，直到 <see cref="EndGroup"/>）。</summary>
    public VectorImageBuilder BeginGroup(
        string name = "",
        double rotation = 0,
        double pivotX = 0,
        double pivotY = 0,
        double scaleX = 1,
        double scaleY = 1,
        double translationX = 0,
        double translationY = 0,
        double alpha = 1,
        IReadOnlyList<PathNode>? clipPathData = null)
    {
        EnsureNotConsumed();
        _stack.Add(new GroupBuilder(name, rotation, pivotX, pivotY, scaleX, scaleY, translationX, translationY, alpha, clipPathData));
        return this;
    }

    /// <summary>结束当前子组并归入父组。</summary>
    public VectorImageBuilder EndGroup()
    {
        EnsureNotConsumed();
        if (_stack.Count <= 1)
            throw new InvalidOperationException("EndGroup without a matching BeginGroup.");

        var finished = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
        Current.Children.Add(finished);
        return this;
    }

    /// <summary>收尾：未关闭的组自动弹出，产出不可变矢量图。本构建器随即作废。</summary>
    public VectorImage Build()
    {
        EnsureNotConsumed();
        while (_stack.Count > 1)
            EndGroup();

        _consumed = true;
        return new VectorImage(
            _name, _defaultWidth, _defaultHeight, _viewportWidth, _viewportHeight,
            _stack[0].ToGroup(), _tintColor);
    }

    GroupBuilder Current => _stack[^1];

    void EnsureNotConsumed()
    {
        if (_consumed)
            throw new InvalidOperationException("VectorImageBuilder is single-use; create a new instance to build another VectorImage.");
    }

    sealed class GroupBuilder(
        string name = "",
        double rotation = 0,
        double pivotX = 0,
        double pivotY = 0,
        double scaleX = 1,
        double scaleY = 1,
        double translationX = 0,
        double translationY = 0,
        double alpha = 1,
        IReadOnlyList<PathNode>? clipPathData = null)
    {
        public string Name { get; } = name;
        public List<object> Children { get; } = new();

        public VectorGroup ToGroup()
        {
            var children = new List<VectorNode>(Children.Count);
            foreach (var child in Children)
            {
                children.Add(child switch
                {
                    VectorPath path => path,
                    GroupBuilder group => group.ToGroup(),
                    _ => throw new InvalidOperationException($"Unexpected builder child {child.GetType().Name}."),
                });
            }

            return new VectorGroup(
                Name, rotation, pivotX, pivotY, scaleX, scaleY,
                translationX, translationY, alpha, clipPathData, children);
        }
    }
}

/// <summary>
/// 矢量图节点（对应 Compose 的 <c>Icon</c> 背后 <c>rememberVectorPainter</c> 的用法）：
/// 固有尺寸取矢量图自然尺寸，Stretch 决定 viewport 在节点内的摆放，
/// Tint 非空时整体染色；布局/命中与绘制均归 Core，后端只回放路径指令。
/// </summary>
internal sealed class VectorImageNode : Node
{
    private VectorImage _image;
    private Stretch _stretch = Stretch.Uniform;
    private Color? _tintColor;
    private Size? _desiredSize;
    private readonly Semantics? _semantics;

    public VectorImageNode(VectorImage image, string? contentDescription = null) : base(NodeKind.Image)
    {
        _image = image ?? throw new ArgumentNullException(nameof(image));
        if (contentDescription is not null)
        {
            _semantics = new Semantics { Name = contentDescription };
            Modifiers.AddPinned(_semantics);
        }
    }

    public VectorImage Image
    {
        get => _image;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_image, value))
                return;

            _image = value;
            InvalidateMeasure();
        }
    }

    /// <summary>摆放方式（默认 Uniform 等比居中）。</summary>
    public Stretch Stretch
    {
        get => _stretch;
        set
        {
            if (_stretch == value)
                return;

            _stretch = value;
            InvalidateDraw();
        }
    }

    /// <summary>整体染色（为空时用矢量图自带的 TintColor）。</summary>
    public Color? TintColor
    {
        get => _tintColor;
        set
        {
            if (_tintColor == value)
                return;

            _tintColor = value;
            InvalidateDraw();
        }
    }

    /// <summary>期望尺寸（为空时用矢量图固有尺寸）。</summary>
    public Size? DesiredSize
    {
        get => _desiredSize;
        set
        {
            if (_desiredSize == value)
                return;

            _desiredSize = value;
            InvalidateMeasure();
        }
    }

    /// <summary>无障碍内容描述（声明层更新时同步到钉住的语义节点）。</summary>
    internal void SetContentDescription(string? description)
    {
        if (_semantics is not null)
            _semantics.Name = description;
    }

    /// <summary>viewport 在节点 bounds 内的目标矩形（自身居中；尺寸非正时原样返回）。</summary>
    internal Rect GetDestRect(Rect bounds)
    {
        var viewport = new Size(_image.ViewportWidth, _image.ViewportHeight);
        if (Stretch == Stretch.Fill || bounds.Width <= 0 || bounds.Height <= 0)
            return bounds;

        var scale = Stretch switch
        {
            Stretch.None => 1d,
            Stretch.UniformToFill => Math.Max(bounds.Width / viewport.Width, bounds.Height / viewport.Height),
            _ => Math.Min(bounds.Width / viewport.Width, bounds.Height / viewport.Height),
        };
        var width = viewport.Width * scale;
        var height = viewport.Height * scale;
        return new Rect(
            bounds.X + (bounds.Width - width) / 2,
            bounds.Y + (bounds.Height - height) / 2,
            width,
            height);
    }

    protected override MeasureResult MeasureCore(Constraints constraints, MeasureScope scope)
    {
        var size = constraints.Constrain(DesiredSize ?? new Size(_image.DefaultWidth, _image.DefaultHeight));
        return scope.Layout(size.Width, size.Height, _ => { });
    }

    protected override void DrawCore(DrawScope scope)
    {
        var bounds = scope.SpaceBounds;
        var dest = GetDestRect(bounds);
        if (Stretch == Stretch.UniformToFill && dest != bounds)
        {
            scope.PushClip(bounds, CornerRadius.Zero);
            scope.DrawVector(_image, dest, _tintColor);
            scope.Pop();
        }
        else
        {
            scope.DrawVector(_image, dest, _tintColor);
        }
    }
}
