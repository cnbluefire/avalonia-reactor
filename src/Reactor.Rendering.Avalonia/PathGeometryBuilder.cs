using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Platform;
using Reactor.Core;
using AvaloniaPoint = Avalonia.Point;
using AvaloniaSize = Avalonia.Size;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Core 路径数据（<see cref="PathNode"/> 序列）翻译成 Avalonia <see cref="StreamGeometry"/>。
/// 相对命令在此换算为绝对坐标，并维护当前点/子路径起点与平滑反射控制点状态；
/// 椭圆弧直通端点参数化 <c>ArcTo</c>（已实测四种标志组合均正确），
/// 半径退化为 0 时按 SVG 规范降级为直线。
/// </summary>
internal static class PathGeometryBuilder
{
    public static StreamGeometry Build(IReadOnlyList<PathNode> pathData, FillRule fillRule)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.SetFillRule(fillRule);

            var current = (X: 0d, Y: 0d);
            var subpathStart = (X: 0d, Y: 0d);
            var figureOpen = false;
            (double X, double Y)? curveControl = null;
            (double X, double Y)? quadControl = null;

            AvaloniaPoint P((double X, double Y) p) => new(p.X, p.Y);

            void EnsureFigure()
            {
                if (figureOpen)
                    return;

                ctx.BeginFigure(P(current), isFilled: true);
                subpathStart = current;
                figureOpen = true;
            }

            void MoveTo((double X, double Y) point)
            {
                if (figureOpen)
                    ctx.EndFigure(isClosed: false);

                current = point;
                subpathStart = point;
                ctx.BeginFigure(P(point), isFilled: true);
                figureOpen = true;
                curveControl = null;
                quadControl = null;
            }

            (double X, double Y) Reflect((double X, double Y) control) =>
                (2 * current.X - control.X, 2 * current.Y - control.Y);

            foreach (var node in pathData)
            {
                switch (node)
                {
                    case PathNode.MoveTo move:
                        MoveTo((move.X, move.Y));
                        break;
                    case PathNode.RelativeMoveTo move:
                        MoveTo((current.X + move.Dx, current.Y + move.Dy));
                        break;

                    case PathNode.LineTo line:
                        EnsureFigure();
                        ctx.LineTo(P((line.X, line.Y)));
                        current = (line.X, line.Y);
                        curveControl = null;
                        quadControl = null;
                        break;
                    case PathNode.RelativeLineTo line:
                        EnsureFigure();
                        current = (current.X + line.Dx, current.Y + line.Dy);
                        ctx.LineTo(P(current));
                        curveControl = null;
                        quadControl = null;
                        break;
                    case PathNode.HorizontalTo line:
                        EnsureFigure();
                        current = (line.X, current.Y);
                        ctx.LineTo(P(current));
                        curveControl = null;
                        quadControl = null;
                        break;
                    case PathNode.RelativeHorizontalTo line:
                        EnsureFigure();
                        current = (current.X + line.Dx, current.Y);
                        ctx.LineTo(P(current));
                        curveControl = null;
                        quadControl = null;
                        break;
                    case PathNode.VerticalTo line:
                        EnsureFigure();
                        current = (current.X, line.Y);
                        ctx.LineTo(P(current));
                        curveControl = null;
                        quadControl = null;
                        break;
                    case PathNode.RelativeVerticalTo line:
                        EnsureFigure();
                        current = (current.X, current.Y + line.Dy);
                        ctx.LineTo(P(current));
                        curveControl = null;
                        quadControl = null;
                        break;

                    case PathNode.CurveTo curve:
                        EnsureFigure();
                        ctx.CubicBezierTo(
                            P((curve.X1, curve.Y1)), P((curve.X2, curve.Y2)), P((curve.X3, curve.Y3)));
                        curveControl = (curve.X2, curve.Y2);
                        quadControl = null;
                        current = (curve.X3, curve.Y3);
                        break;
                    case PathNode.RelativeCurveTo curve:
                        EnsureFigure();
                        var relC2 = (current.X + curve.Dx2, current.Y + curve.Dy2);
                        ctx.CubicBezierTo(
                            P((current.X + curve.Dx1, current.Y + curve.Dy1)),
                            P(relC2),
                            P((current.X + curve.Dx3, current.Y + curve.Dy3)));
                        curveControl = relC2;
                        quadControl = null;
                        current = (current.X + curve.Dx3, current.Y + curve.Dy3);
                        break;
                    case PathNode.ReflectiveCurveTo curve:
                        EnsureFigure();
                        var c1 = curveControl is { } prevCurve ? Reflect(prevCurve) : current;
                        ctx.CubicBezierTo(P(c1), P((curve.X1, curve.Y1)), P((curve.X2, curve.Y2)));
                        curveControl = (curve.X1, curve.Y1);
                        quadControl = null;
                        current = (curve.X2, curve.Y2);
                        break;
                    case PathNode.RelativeReflectiveCurveTo curve:
                        EnsureFigure();
                        var rc1 = curveControl is { } prevRelCurve ? Reflect(prevRelCurve) : current;
                        var rc2 = (current.X + curve.Dx1, current.Y + curve.Dy1);
                        var rEnd = (current.X + curve.Dx2, current.Y + curve.Dy2);
                        ctx.CubicBezierTo(P(rc1), P(rc2), P(rEnd));
                        curveControl = rc2;
                        quadControl = null;
                        current = rEnd;
                        break;

                    case PathNode.QuadTo quad:
                        EnsureFigure();
                        ctx.QuadraticBezierTo(P((quad.X1, quad.Y1)), P((quad.X2, quad.Y2)));
                        quadControl = (quad.X1, quad.Y1);
                        curveControl = null;
                        current = (quad.X2, quad.Y2);
                        break;
                    case PathNode.RelativeQuadTo quad:
                        EnsureFigure();
                        var relQ1 = (current.X + quad.Dx1, current.Y + quad.Dy1);
                        ctx.QuadraticBezierTo(
                            P(relQ1), P((current.X + quad.Dx2, current.Y + quad.Dy2)));
                        quadControl = relQ1;
                        curveControl = null;
                        current = (current.X + quad.Dx2, current.Y + quad.Dy2);
                        break;
                    case PathNode.ReflectiveQuadTo quad:
                        EnsureFigure();
                        var qc = quadControl is { } prevQuad ? Reflect(prevQuad) : current;
                        ctx.QuadraticBezierTo(P(qc), P((quad.X, quad.Y)));
                        quadControl = qc;
                        curveControl = null;
                        current = (quad.X, quad.Y);
                        break;
                    case PathNode.RelativeReflectiveQuadTo quad:
                        EnsureFigure();
                        var rqc = quadControl is { } prevRelQuad ? Reflect(prevRelQuad) : current;
                        current = (current.X + quad.Dx, current.Y + quad.Dy);
                        ctx.QuadraticBezierTo(P(rqc), P(current));
                        quadControl = rqc;
                        curveControl = null;
                        break;

                    case PathNode.ArcTo arc:
                        EnsureFigure();
                        ArcTo(ctx, arc.HorizontalEllipseRadius, arc.VerticalEllipseRadius, arc.ThetaDegrees,
                            arc.IsMoreThanHalf, arc.IsPositiveArc, (arc.ArcStartX, arc.ArcStartY));
                        current = (arc.ArcStartX, arc.ArcStartY);
                        curveControl = null;
                        quadControl = null;
                        break;
                    case PathNode.RelativeArcTo arc:
                        EnsureFigure();
                        var relEnd = (current.X + arc.ArcStartDx, current.Y + arc.ArcStartDy);
                        ArcTo(ctx, arc.HorizontalEllipseRadius, arc.VerticalEllipseRadius, arc.ThetaDegrees,
                            arc.IsMoreThanHalf, arc.IsPositiveArc, relEnd);
                        current = relEnd;
                        curveControl = null;
                        quadControl = null;
                        break;

                    case PathNode.Close:
                        EnsureFigure();
                        ctx.EndFigure(isClosed: true);
                        figureOpen = false;
                        current = subpathStart;
                        curveControl = null;
                        quadControl = null;
                        break;
                }
            }

            if (figureOpen)
                ctx.EndFigure(isClosed: false);
        }

        return geometry;
    }

    static void ArcTo(
        IGeometryContext ctx,
        double rx, double ry, double rotationDegrees,
        bool isMoreThanHalf, bool isPositiveArc,
        (double X, double Y) end)
    {
        if (rx == 0 || ry == 0)
        {
            // SVG 规范：任一半径为 0 时弧退化为直线。
            ctx.LineTo(new AvaloniaPoint(end.X, end.Y));
            return;
        }

        ctx.ArcTo(
            new AvaloniaPoint(end.X, end.Y),
            new AvaloniaSize(rx, ry),
            rotationDegrees,
            isMoreThanHalf,
            isPositiveArc ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
    }
}
