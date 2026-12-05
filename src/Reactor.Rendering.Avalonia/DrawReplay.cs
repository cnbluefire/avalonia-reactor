using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Reactor.Core;
using AvaloniaPoint = Avalonia.Point;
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

                    case StrokeRoundedRectOp stroke:
                        context.DrawRectangle(
                            null,
                            new Pen(Brush(stroke.Color), stroke.Width),
                            ToRoundedRect(stroke.Rect, stroke.Radius));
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
                        if (path.Path is not AvaloniaPath avaloniaPath)
                            throw new NotSupportedException(
                                "DrawPathOp requires an AvaloniaPath created by Reactor.Rendering.Avalonia.");

                        context.DrawGeometry(Brush(path.Color), null, avaloniaPath.Geometry);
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

    private static void DrawText(DrawingContext context, DrawTextOp op)
    {
        if (op.Layout is not AvaloniaTextLayout layout)
            throw new NotSupportedException(
                "DrawTextOp requires an AvaloniaTextLayout created by AvaloniaTextShaper.");

        // 常见情况下绘制颜色等于整形时的颜色，直接复用内嵌画刷，避免每帧重设。
        if (!layout.Color.Equals(op.Color))
            layout.FormattedText.SetForegroundBrush(new ImmutableSolidColorBrush(ToAvalonia(op.Color)));

        context.DrawText(layout.FormattedText, ToAvalonia(op.Origin));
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

    private static AvaloniaRoundedRect ToRoundedRect(CoreRect rect, CoreCornerRadius radius) =>
        new(
            ToAvalonia(rect),
            new AvaloniaCornerRadius(
                radius.TopLeft,
                radius.TopRight,
                radius.BottomRight,
                radius.BottomLeft));

    private static AvaloniaRect ToAvalonia(CoreRect rect) =>
        new(rect.X, rect.Y, rect.Width, rect.Height);

    private static AvaloniaPoint ToAvalonia(Point point) =>
        new(point.X, point.Y);

    private static AvaloniaMatrix ToAvalonia(Matrix3x2 matrix) =>
        new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32);

    private static global::Avalonia.Media.Color ToAvalonia(CoreColor color) =>
        new(color.A, color.R, color.G, color.B);
}
