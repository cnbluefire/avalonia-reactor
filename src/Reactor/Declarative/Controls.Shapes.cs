using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>基础几何形状（函数组件）：矩形/椭圆/线/折线/多边形/路径，绘制走通用路径原语，无专属节点。</summary>
public static partial class Controls
{
    static PathNode[] EllipsePath(Rect bounds)
    {
        const double kappa = 0.5522848;
        var cx = bounds.X + bounds.Width / 2;
        var cy = bounds.Y + bounds.Height / 2;
        var rx = bounds.Width / 2;
        var ry = bounds.Height / 2;
        return new PathNode[]
        {
            new PathNode.MoveTo(cx - rx, cy),
            new PathNode.QuadTo(cx - rx, cy - ry * kappa, cx, cy - ry),
            new PathNode.QuadTo(cx + rx * kappa, cy - ry, cx + rx, cy),
            new PathNode.QuadTo(cx + rx, cy + ry * kappa, cx, cy + ry),
            new PathNode.QuadTo(cx - rx * kappa, cy + ry, cx - rx, cy),
            PathNode.Close.Instance,
        };
    }

    static PathNode[] PolyPath(IReadOnlyList<Point> points, bool close)
    {
        var nodes = new System.Collections.Generic.List<PathNode>(points.Count + 1);
        for (var i = 0; i < points.Count; i++)
            nodes.Add(i == 0
                ? new PathNode.MoveTo(points[i].X, points[i].Y)
                : new PathNode.LineTo(points[i].X, points[i].Y));
        if (close)
            nodes.Add(PathNode.Close.Instance);
        return nodes.ToArray();
    }

    static (double Width, double Height) PointsSize(IReadOnlyList<Point> points)
    {
        var w = 1.0;
        var h = 1.0;
        foreach (var p in points)
        {
            w = Math.Max(w, p.X);
            h = Math.Max(h, p.Y);
        }
        return (w, h);
    }

    [Composable]
    public static Element Rectangle_Render(
        RenderContext ctx, double width = 100, double height = 100,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1, double cornerRadius = 0)
    {
        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var bounds = scope.SpaceBounds;
                    var radius = CornerRadius.All(cornerRadius);
                    if (fill is { } f)
                        scope.Fill(bounds, radius, f);
                    if (stroke is { } s)
                        scope.Stroke(bounds, radius, s, strokeWidth);
                }))
                .Then(new SizeElement(width, height)),
        };
    }

    [Composable]
    public static Element Ellipse_Render(
        RenderContext ctx, double width = 100, double height = 100,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1)
    {
        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var path = EllipsePath(scope.SpaceBounds);
                    if (fill is { } f)
                        scope.FillPath(path, f);
                    if (stroke is { } s)
                        scope.StrokePath(path, s, strokeWidth);
                }))
                .Then(new SizeElement(width, height)),
        };
    }

    [Composable]
    public static Element Line_Render(
        RenderContext ctx, Point start, Point end,
        Color? stroke = null, double strokeWidth = 1)
    {
        var (w, h) = PointsSize(new[] { start, end });
        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var theme = ThemeAmbient.Current;
                    var path = PolyPath(new[] { start, end }, close: false);
                    scope.StrokePath(path, stroke ?? theme.TextFillColorPrimary, strokeWidth);
                }))
                .Then(new SizeElement(w, h)),
        };
    }

    [Composable]
    public static Element Polyline_Render(
        RenderContext ctx, IReadOnlyList<Point> points,
        Color? stroke = null, double strokeWidth = 1)
    {
        var (w, h) = PointsSize(points);
        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var theme = ThemeAmbient.Current;
                    scope.StrokePath(PolyPath(points, close: false), stroke ?? theme.TextFillColorPrimary, strokeWidth);
                }))
                .Then(new SizeElement(w, h)),
        };
    }

    [Composable]
    public static Element Polygon_Render(
        RenderContext ctx, IReadOnlyList<Point> points,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1)
    {
        var (w, h) = PointsSize(points);
        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(null, scope =>
                {
                    var path = PolyPath(points, close: true);
                    if (fill is { } f)
                        scope.FillPath(path, f);
                    if (stroke is { } s)
                        scope.StrokePath(path, s, strokeWidth);
                }))
                .Then(new SizeElement(w, h)),
        };
    }

    private sealed class ShapePathSlot
    {
        public string? DataText { get; set; }
        public System.Collections.Generic.IReadOnlyList<PathNode>? Data { get; set; }
    }

    [Composable]
    public static Element Path_Render(
        RenderContext ctx, string data, double width, double height,
        Color? fill = null, Color? stroke = null, double strokeWidth = 1)
    {
        var slot = ctx.UseMemo(() => new ShapePathSlot());
        if (!string.Equals(slot.DataText, data, StringComparison.Ordinal))
        {
            slot.DataText = data;
            slot.Data = PathParser.Parse(data);
        }

        var pathData = slot.Data!;
        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, scope =>
                {
                    if (fill is { } f)
                        scope.FillPath(pathData, f);
                    if (stroke is { } s)
                        scope.StrokePath(pathData, s, strokeWidth);
                }))
                .Then(new SizeElement(width, height)),
        };
    }
}
