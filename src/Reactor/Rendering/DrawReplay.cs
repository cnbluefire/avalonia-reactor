using System;
using System.Collections.Generic;
using System.Linq;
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
using CoreBrush = Reactor.Core.Brush;
using CoreCornerRadius = Reactor.Core.CornerRadius;
using CoreRect = Reactor.Core.Rect;
using AvaloniaLinearGradientBrush = Avalonia.Media.LinearGradientBrush;
using AvaloniaRadialGradientBrush = Avalonia.Media.RadialGradientBrush;
using AvaloniaConicGradientBrush = Avalonia.Media.ConicGradientBrush;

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
                            ToAvaloniaBrush(fill.Fill, ToAvalonia(fill.Rect)),
                            null,
                            ToRoundedRect(fill.Rect, fill.Radius));
                        break;

                    case StrokeRoundedRectOp stroke:
                        context.DrawRectangle(
                            null,
                            new Pen(ToAvaloniaBrush(stroke.Stroke, ToAvalonia(stroke.Rect)), stroke.Width),
                            ToRoundedRect(stroke.Rect, stroke.Radius));
                        break;

                    case ShadowRoundedRectOp shadow:
                        // 真模糊盒阴影：无填充只投影（Skia 高斯模糊，多层规格叠加）。
                        context.DrawRectangle(
                            null, null,
                            ToRoundedRect(shadow.Rect, shadow.Radius),
                            ToAvaloniaShadows(shadow.Shadows));
                        break;

                    case StrokeArcOp arc:
                        DrawArc(context, arc);
                        break;

                    case DrawTextOp text:
                        DrawText(context, text);
                        break;

                    case DrawImageOp image:
                        if (image.Image is not AvaloniaImage avaloniaImage)
                        {
                            // 非本层图片降级跳过（不毒化整帧快照）。
                            Diag.Visual.LogThrottled(DiagLevel.Warn, "drawreplay-image", 5000, "drawreplay skipped non-AvaloniaImage DrawImageOp");
                            break;
                        }

                        context.DrawImage(avaloniaImage.Source, ToAvalonia(image.Rect));
                        break;

                    case DrawPathOp path:
                        if (path.Path is AvaloniaPath avaloniaPath)
                        {
                            context.DrawGeometry(
                                ToAvaloniaBrush(path.Fill, avaloniaPath.Geometry.Bounds),
                                null,
                                avaloniaPath.Geometry);
                            break;
                        }

                        if (path.Path is RectPath rectPath)
                        {
                            var rectGeometry = ToGeometry(rectPath);
                            context.DrawGeometry(
                                ToAvaloniaBrush(path.Fill, rectGeometry.Bounds),
                                null,
                                rectGeometry);
                            break;
                        }

                        // 未知路径类型降级跳过（不毒化整帧快照）。
                        Diag.Visual.LogThrottled(DiagLevel.Warn, "drawreplay-path", 5000, "drawreplay skipped unknown path type DrawPathOp");
                        break;

                    case FillPathOp fillPath:
                        var fillGeometry = PathGeometryBuilder.Build(fillPath.PathData, ToFillRule(fillPath.FillType));
                        context.DrawGeometry(
                            ToAvaloniaBrush(fillPath.Fill, fillGeometry.Bounds),
                            null,
                            fillGeometry);
                        break;

                    case StrokePathOp strokePath:
                        var strokeGeometry = PathGeometryBuilder.Build(strokePath.PathData, FillRule.NonZero);
                        var pen = new Pen(ToAvaloniaBrush(strokePath.Stroke, strokeGeometry.Bounds), strokePath.Width)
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
                        context.DrawGeometry(null, pen, strokeGeometry);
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

        var center = ToAvalonia(arc.Center);
        var arcBounds = new AvaloniaRect(
            center.X - arc.Radius, center.Y - arc.Radius, arc.Radius * 2, arc.Radius * 2);
        var pen = new Pen(ToAvaloniaBrush(arc.Stroke, arcBounds), arc.Width);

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
            // 纯色复用内嵌画刷路径；渐变走 DrawToBrush 的新鲜整形回放。
            if (op.Brush is SolidColor solid)
                layout.DrawTo(context, ToAvalonia(op.Origin), solid.Color);
            else
                layout.DrawToBrush(context, ToAvalonia(op.Origin), op.Brush, (b, bounds) => ToAvaloniaBrush(b, bounds));
            return;
        }

        // 多段文本等 Core 侧布局只认 ITextDrawingContext；
        // 用一个薄适配器把它转回 DrawingContext，避免 Core 认识 Avalonia 类型。
        op.Layout.Draw(
            new TextDrawingContext(context, (b, bounds) => ToAvaloniaBrush(b, bounds)),
            op.Origin,
            op.Brush);
    }

    /// <summary>
    /// 把 <see cref="DrawingContext"/> 暴露成 Core 的 <see cref="ITextDrawingContext"/>。
    /// 只有 Avalonia 后端产生的单段布局能真正画到画布上；
    /// 其他实现会明确报错，而不是静默跳过。
    /// </summary>
    private sealed class TextDrawingContext : ITextDrawingContext
    {
        private readonly DrawingContext _context;
        private readonly Func<CoreBrush, AvaloniaRect, IBrush>? _resolveBrush;

        public TextDrawingContext(DrawingContext context, Func<CoreBrush, AvaloniaRect, IBrush>? resolveBrush = null)
        {
            _context = context;
            _resolveBrush = resolveBrush;
        }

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

        public void DrawTextLayout(ITextLayout layout, Point origin, CoreBrush brush)
        {
            if (brush is SolidColor solid)
            {
                DrawTextLayout(layout, origin, solid.Color);
                return;
            }

            if (layout is not AvaloniaTextLayout avaloniaLayout)
            {
                throw new NotSupportedException(
                    "渐变画刷绘制需要 AvaloniaTextLayout；" +
                    $"收到 {layout.GetType().Name}。");
            }

            if (_resolveBrush is null)
                throw new NotSupportedException("渐变画刷绘制缺少画刷解析器（TextDrawingContext 未注入 resolveBrush）。");

            avaloniaLayout.DrawToBrush(
                _context,
                new AvaloniaPoint(origin.X, origin.Y),
                brush,
                _resolveBrush);
        }
    }

    private ImmutableSolidColorBrush SolidBrush(CoreColor color)
    {
        var key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;

        if (!_brushes.TryGetValue(key, out var brush))
        {
            brush = new ImmutableSolidColorBrush(ToAvalonia(color));
            _brushes[key] = brush;
        }

        return brush;
    }

    private readonly Dictionary<(CoreBrush Brush, double Width, double Height), IBrush> _gradientBrushes = new();

    /// <summary>
    /// Core 画刷 → Avalonia 画刷。渐变坐标按被填形状 bounds 解析（哨兵值规则见 Core <see cref="Brush"/>），
    /// 再换算为相对分数构造渐变画刷；结果按 (画刷, bounds 尺寸) 缓存。
    /// TileMode.Decal 在 Avalonia 没有对应值，近似为 Pad（已在 Plan 记录）。
    /// 扫掠对齐：Compose 自 3 点钟起扫；Avalonia Conic 的 Angle 自正上方起计，
    /// 取 90 使起点转到 3 点钟（像素测试覆盖朝向）。
    /// </summary>
    private IBrush ToAvaloniaBrush(CoreBrush brush, AvaloniaRect bounds)
    {
        switch (brush)
        {
            case SolidColor solid:
                return SolidBrush(solid.Color);
            case global::Reactor.Core.LinearGradientBrush linear:
                return CachedGradient(brush, bounds, () => new AvaloniaLinearGradientBrush
                {
                    StartPoint = RelativePointResolve(linear.Start, bounds, center: false),
                    EndPoint = RelativePointResolve(linear.End, bounds, center: false),
                    SpreadMethod = Spread(linear.TileMode),
                    GradientStops = MakeStops(linear.Colors, linear.Stops),
                });
            case global::Reactor.Core.RadialGradientBrush radial:
                return CachedGradient(brush, bounds, () =>
                {
                    var radiusPx = double.IsPositiveInfinity(radial.Radius)
                        ? Math.Min(bounds.Width, bounds.Height) / 2
                        : radial.Radius;
                    var center = RelativePointResolve(radial.Center, bounds, center: true);
                    return new AvaloniaRadialGradientBrush
                    {
                        Center = center,
                        GradientOrigin = center,
                        RadiusX = new global::Avalonia.RelativeScalar(
                            bounds.Width == 0 ? 0 : radiusPx / bounds.Width, global::Avalonia.RelativeUnit.Relative),
                        RadiusY = new global::Avalonia.RelativeScalar(
                            bounds.Height == 0 ? 0 : radiusPx / bounds.Height, global::Avalonia.RelativeUnit.Relative),
                        SpreadMethod = Spread(radial.TileMode),
                        GradientStops = MakeStops(radial.Colors, radial.Stops),
                    };
                });
            case global::Reactor.Core.SweepGradientBrush sweep:
                return CachedGradient(brush, bounds, () => new AvaloniaConicGradientBrush
                {
                    Center = RelativePointResolve(sweep.Center, bounds, center: true),
                    Angle = 90,
                    SpreadMethod = GradientSpreadMethod.Pad,
                    GradientStops = MakeStops(sweep.Colors, sweep.Stops),
                });
            default:
                throw new NotSupportedException($"Unknown brush type: {brush.GetType().Name}");
        }
    }

    private IBrush CachedGradient(CoreBrush brush, AvaloniaRect bounds, Func<IBrush> create)
    {
        var key = (brush, bounds.Width, bounds.Height);
        if (!_gradientBrushes.TryGetValue(key, out var result))
        {
            result = create();
            _gradientBrushes[key] = result;
        }

        return result;
    }

    static double ResolveComponent(double value, double extent, bool center) =>
        double.IsNaN(value)
            ? (center ? extent / 2 : 0)
            : double.IsPositiveInfinity(value) ? extent
            : double.IsNegativeInfinity(value) ? 0
            : value;

    static global::Avalonia.RelativePoint RelativePointResolve(Point point, AvaloniaRect bounds, bool center) =>
        new(
            bounds.Width == 0 ? 0 : ResolveComponent(point.X, bounds.Width, center) / bounds.Width,
            bounds.Height == 0 ? 0 : ResolveComponent(point.Y, bounds.Height, center) / bounds.Height,
            global::Avalonia.RelativeUnit.Relative);

    static GradientSpreadMethod Spread(global::Reactor.Core.TileMode tileMode) => tileMode switch
    {
        global::Reactor.Core.TileMode.Repeated => GradientSpreadMethod.Repeat,
        global::Reactor.Core.TileMode.Mirror => GradientSpreadMethod.Reflect,
        _ => GradientSpreadMethod.Pad,
    };

    GradientStops MakeStops(IReadOnlyList<CoreColor> colors, IReadOnlyList<double>? stops)
    {
        var result = new GradientStops();
        for (var i = 0; i < colors.Count; i++)
        {
            var offset = stops is not null ? stops[i] : colors.Count == 1 ? 0 : i / (double)(colors.Count - 1);
            result.Add(new GradientStop(ToAvalonia(colors[i]), offset));
        }

        return result;
    }

    static BoxShadows ToAvaloniaShadows(IReadOnlyList<BoxShadowSpec> shadows)
    {
        if (shadows.Count == 0)
            return default;

        var converted = new global::Avalonia.Media.BoxShadow[shadows.Count];
        for (var i = 0; i < shadows.Count; i++)
        {
            var s = shadows[i];
            converted[i] = new global::Avalonia.Media.BoxShadow
            {
                OffsetX = s.OffsetX,
                OffsetY = s.OffsetY,
                Blur = s.Blur,
                Spread = s.Spread,
                Color = ToAvalonia(s.Color),
                IsInset = s.IsInset,
            };
        }

        return new BoxShadows(converted[0], converted.Skip(1).ToArray());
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
