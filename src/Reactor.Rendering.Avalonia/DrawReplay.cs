using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Reactor.Core;
using AvaloniaPoint = Avalonia.Point;
using AvaloniaSize = Avalonia.Size;
using AvaloniaMatrix = Avalonia.Matrix;
using AvaloniaRect = Avalonia.Rect;
using AvaloniaCornerRadius = Avalonia.CornerRadius;
using AvaloniaRoundedRect = Avalonia.RoundedRect;
using CoreColor = Reactor.Core.Color;
using CoreCornerRadius = Reactor.Core.CornerRadius;
using CoreRect = Reactor.Core.Rect;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Core 的 DrawList 重放成 Avalonia 的 DrawingContext 调用。
/// 它只翻译原语，不做布局、不做命中；DrawText 直接复用已整形好的 FormattedText。
/// </summary>
public sealed class DrawReplay
{
    private readonly Dictionary<uint, ImmutableSolidColorBrush> _brushes = new();

    public void Replay(DrawingContext context, DrawList list)
    {
        if (context is null)
            throw new ArgumentNullException(nameof(context));

        if (list is null)
            throw new ArgumentNullException(nameof(list));

        var pushed = new Stack<DrawingContext.PushedState>();
        try
        {
            foreach (var op in list.Ops)
            {
                switch (op)
                {
                    case FillRoundedRectOp fill:
                        context.DrawRectangle(
                            Brush(fill.Color),
                            null,
                            ToRoundedRect(fill.Rect, fill.Radius));
                        break;

                    case FillLinearGradientOp gradient:
                        context.DrawRectangle(
                            GradientBrush(gradient),
                            null,
                            ToRoundedRect(gradient.Rect, gradient.Radius));
                        break;

                    case StrokeRoundedRectOp stroke:
                        context.DrawRectangle(
                            null,
                            new Pen(Brush(stroke.Color), stroke.Width),
                            ToRoundedRect(stroke.Rect, stroke.Radius));
                        break;

                    case StrokeArcOp arc:
                        DrawArc(context, arc);
                        break;

                    case DrawTextOp text:
                        DrawText(context, text);
                        break;

                    case DrawImageOp image:
                        if (image.Image is not AvaloniaImage avaloniaImage)
                            throw new NotSupportedException(
                                "DrawImageOp requires an AvaloniaImage created by Reactor.Rendering.Avalonia.");

                        context.DrawImage(avaloniaImage.Source, ToAvalonia(image.Rect));
                        break;

                    case DrawPathOp path:
                        if (path.Path is AvaloniaPath avaloniaPath)
                        {
                            context.DrawGeometry(Brush(path.Color), null, avaloniaPath.Geometry);
                            break;
                        }

                        if (path.Path is RectPath rectPath)
                        {
                            context.DrawGeometry(Brush(path.Color), null, ToGeometry(rectPath));
                            break;
                        }

                        throw new NotSupportedException(
                            "DrawPathOp requires the path to be created by Reactor.Rendering.Avalonia " +
                            "or a Core RectPath (for text selection).");

                    case FillPathOp fillPath:
                        context.DrawGeometry(
                            Brush(fillPath.Color),
                            null,
                            PathGeometryBuilder.Build(fillPath.PathData, ToFillRule(fillPath.FillType)));
                        break;

                    case StrokePathOp strokePath:
                        var pen = new Pen(Brush(strokePath.Color), strokePath.Width)
                        {
                            LineCap = strokePath.Cap switch
                            {
                                StrokeLineCap.Round => PenLineCap.Round,
                                StrokeLineCap.Square => PenLineCap.Square,
                                _ => PenLineCap.Flat,
                            },
                            LineJoin = strokePath.Join switch
                            {
                                StrokeLineJoin.Round => PenLineJoin.Round,
                                StrokeLineJoin.Bevel => PenLineJoin.Bevel,
                                _ => PenLineJoin.Miter,
                            },
                            MiterLimit = strokePath.MiterLimit,
                        };
                        context.DrawGeometry(
                            null,
                            pen,
                            PathGeometryBuilder.Build(strokePath.PathData, FillRule.NonZero));
                        break;

                    case PushPathClipOp pathClip:
                        pushed.Push(context.PushGeometryClip(
                            PathGeometryBuilder.Build(pathClip.PathData, ToFillRule(pathClip.FillType))));
                        break;

                    case PushClipOp clip:
                        pushed.Push(context.PushClip(ToRoundedRect(clip.Rect, clip.Radius)));
                        break;

                    case PushTransformOp transform:
                        pushed.Push(context.PushTransform(ToAvalonia(transform.Transform)));
                        break;

                    case PopOp:
                        if (pushed.Count == 0)
                            throw new InvalidOperationException("Pop without matching Push.");

                        pushed.Pop().Dispose();
                        break;

                    default:
                        throw new NotSupportedException($"Unknown draw op: {op.GetType().Name}");
                }
            }
        }
        finally
        {
            // 即使中途抛异常，也要把未配对的 push 释放掉，避免污染调用方的上下文。
            while (pushed.Count > 0)
                pushed.Pop().Dispose();
        }
    }

    /// <summary>
    /// 弧线重放：整圆走椭圆几何，其余走端点参数化 ArcTo。
    /// 角度约定在 Core 侧定义（0°=3 点钟、顺时针为正，y 向下），标志映射：
    /// isLargeArc 取扫掠角绝对值是否超过 180°，方向取扫掠角的正负；
    /// ArcTo 的 Size 是半径 (rx, ry)，不是直径（误传直径会画出贴弦浅弧）。
    /// 隔离实验已确认 Avalonia/Skia 的端点→圆心转换在四种标志组合下均正确，
    /// 此前"选圆心不稳定"的结论来自一次未提交实验的调用方误用，已纠正。
    /// </summary>
    private void DrawArc(DrawingContext context, StrokeArcOp arc)
    {
        if (arc.Radius <= 0 || arc.SweepAngleDegrees == 0 || arc.Width <= 0)
            return;

        var pen = new Pen(Brush(arc.Color), arc.Width);
        var center = ToAvalonia(arc.Center);

        if (Math.Abs(arc.SweepAngleDegrees) >= 360)
        {
            context.DrawGeometry(
                null,
                pen,
                new EllipseGeometry(new AvaloniaRect(
                    center.X - arc.Radius, center.Y - arc.Radius,
                    arc.Radius * 2, arc.Radius * 2)));
            return;
        }

        static AvaloniaPoint OnCircle(AvaloniaPoint c, double radius, double degrees)
        {
            var radians = degrees * Math.PI / 180.0;
            return new AvaloniaPoint(
                c.X + radius * Math.Cos(radians),
                c.Y + radius * Math.Sin(radians));
        }

        var start = OnCircle(center, arc.Radius, arc.StartAngleDegrees);
        var end = OnCircle(center, arc.Radius, arc.StartAngleDegrees + arc.SweepAngleDegrees);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false);
            ctx.ArcTo(
                end,
                new AvaloniaSize(arc.Radius, arc.Radius),
                0,
                isLargeArc: Math.Abs(arc.SweepAngleDegrees) > 180,
                sweepDirection: arc.SweepAngleDegrees >= 0
                    ? SweepDirection.Clockwise
                    : SweepDirection.CounterClockwise);
            ctx.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private void DrawText(DrawingContext context, DrawTextOp op)
    {
        if (op.Layout is AvaloniaTextLayout layout)
        {
            // 纯文本在颜色变化时复用内嵌画刷；带 span 的文本颜色已烘进 run。
            layout.DrawTo(context, ToAvalonia(op.Origin), op.Color);
            return;
        }

        // 多段文本等 Core 侧布局只认 ITextDrawingContext；
        // 用一个薄适配器把它转回 DrawingContext，避免 Core 认识 Avalonia 类型。
        op.Layout.Draw(new TextDrawingContext(context), op.Origin, op.Color);
    }

    /// <summary>
    /// 把 <see cref="DrawingContext"/> 暴露成 Core 的 <see cref="ITextDrawingContext"/>。
    /// 只有 Avalonia 后端产生的单段布局能真正画到画布上；
    /// 其他实现会明确报错，而不是静默跳过。
    /// </summary>
    private sealed class TextDrawingContext : ITextDrawingContext
    {
        private readonly DrawingContext _context;

        public TextDrawingContext(DrawingContext context) => _context = context;

        public void DrawTextLayout(ITextLayout layout, Point origin, CoreColor color)
        {
            if (layout is not AvaloniaTextLayout avaloniaLayout)
            {
                throw new NotSupportedException(
                    "ITextDrawingContext 需要 AvaloniaTextLayout 才能绘制；" +
                    $"收到 {layout.GetType().Name}。");
            }

            avaloniaLayout.DrawTo(
                _context,
                new AvaloniaPoint(origin.X, origin.Y),
                color);
        }
    }

    private ImmutableSolidColorBrush Brush(CoreColor color)
    {
        var key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;

        if (!_brushes.TryGetValue(key, out var brush))
        {
            brush = new ImmutableSolidColorBrush(ToAvalonia(color));
            _brushes[key] = brush;
        }

        return brush;
    }

    private readonly Dictionary<(uint From, uint To, Point Start, Point End), LinearGradientBrush> _gradientBrushes = new();

    private LinearGradientBrush GradientBrush(FillLinearGradientOp gradient)
    {
        static uint Pack(CoreColor c) =>
            ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

        var key = (Pack(gradient.From), Pack(gradient.To), gradient.Start, gradient.End);
        if (!_gradientBrushes.TryGetValue(key, out var brush))
        {
            brush = new LinearGradientBrush
            {
                StartPoint = new global::Avalonia.RelativePoint(gradient.Start.X, gradient.Start.Y, global::Avalonia.RelativeUnit.Relative),
                EndPoint = new global::Avalonia.RelativePoint(gradient.End.X, gradient.End.Y, global::Avalonia.RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new GradientStop(ToAvalonia(gradient.From), 0),
                    new GradientStop(ToAvalonia(gradient.To), 1),
                },
            };
            _gradientBrushes[key] = brush;
        }

        return brush;
    }

    private static AvaloniaRoundedRect ToRoundedRect(CoreRect rect, CoreCornerRadius radius) =>
        new(
            ToAvalonia(rect),
            new AvaloniaCornerRadius(
                radius.TopLeft,
                radius.TopRight,
                radius.BottomRight,
                radius.BottomLeft));

    /// <summary>
    /// 把 Core 生成的矩形选区路径翻译成 Avalonia 几何。多个矩形用 NonZero 填充规则，
    /// 相邻/重叠的选区不会因为偶数次覆盖而出现空洞。
    /// </summary>
    private static Geometry ToGeometry(RectPath path)
    {
        if (path.Rects.Count == 1)
            return new RectangleGeometry(ToAvalonia(path.Rects[0]));

        var group = new GeometryGroup { FillRule = FillRule.NonZero };

        foreach (var rect in path.Rects)
        {
            if (rect.Width > 0 && rect.Height > 0)
                group.Children.Add(new RectangleGeometry(ToAvalonia(rect)));
        }

        return group;
    }

    private static AvaloniaRect ToAvalonia(CoreRect rect) =>
        new(rect.X, rect.Y, rect.Width, rect.Height);

    private static AvaloniaPoint ToAvalonia(Point point) =>
        new(point.X, point.Y);

    private static AvaloniaMatrix ToAvalonia(Matrix3x2 matrix) =>
        new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32);

    private static global::Avalonia.Media.Color ToAvalonia(CoreColor color) =>
        new(color.A, color.R, color.G, color.B);

    private static FillRule ToFillRule(PathFillType fillType) =>
        fillType == PathFillType.EvenOdd ? FillRule.EvenOdd : FillRule.NonZero;
}
