using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using AvaloniaPoint = Avalonia.Point;
using AvaloniaSize = Avalonia.Size;
using CoreCornerRadius = Reactor.Core.CornerRadius;
using CoreRect = Reactor.Core.Rect;
using CoreSize = Reactor.Core.Size;
using CoreThickness = Reactor.Core.Thickness;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Core 的 <see cref="Clip"/> 映射到 <see cref="CompositionVisual.Clip"/>。
///
/// <see cref="Clip"/> 是“某个 layout 空间里的一个矩形，四角可以不同圆角”：
/// <list type="bullet">
/// <item><see cref="Clip.GetSpaceBounds"/> 给出这个空间在节点本地坐标里的矩形；</item>
/// <item>内缩 <see cref="Clip.Insets"/> 和 <see cref="Clip.Radius"/> 在该矩形上生效；</item>
/// <item>坐标是节点本地坐标，因为合成视觉自己的原点是节点左上角。</item>
/// </list>
/// 因此 <c>padding(8).clip()</c> 只裁内容区，<c>clip().padding(8)</c> 裁整个节点。
///
/// Avalonia 12.2.1 没有公开的几何 clip 属性：<c>CompositionVisual.Clip</c> 是 internal，
/// 类型是公开的 <see cref="IGeometryImpl"/>。这里按已批准的方案用 <see cref="UnsafeAccessor"/>
/// 读写该属性，并用公开的 <see cref="StreamGeometry"/> 构造路径。所有 internal 访问点都集中在
/// 本文件，版本升级时只需要改这里；缺失方法会在类型初始化时直接抛异常，不会静默放行。
/// </summary>
internal static class CompositionClipMapper
{
    /// <summary>
    /// 裁剪几何的身份令牌；仅用于测试缓存是否复用同一个对象，以及观察到几何边界。
    /// 返回 <see cref="object"/> 是因为 <see cref="IGeometryImpl"/> 的成员在 Avalonia 引用程序集里被剥成 internal，
    /// 测试侧需要用反射/动态访问；生产代码只把它交给 <c>set_Clip</c>。
    /// </summary>
    internal static object? GetClipIdentity(CompositionVisual visual) => GetClipCore(visual);

    /// <summary>
    /// 同步一个节点的裁剪。
    /// 没有 <see cref="Clip"/>、或裁剪恰好覆盖整个节点矩形且没有内缩/圆角时，清空显式几何，
    /// 交给 <see cref="CompositionVisual.ClipToBounds"/>（矩形快路径）。
    /// </summary>
    internal static void Apply(
        CompositionVisual visual,
        Clip? clip,
        CoreRect clipSpace,
        CoreSize nodeSize,
        CompositionClipCache cache)
    {
        if (clip is null || IsFullNodeBounds(clip, clipSpace, nodeSize))
        {
            cache.Clear();
            SetClipCore(visual, null);
            return;
        }

        SetClipCore(visual, cache.Get(clip, clipSpace));
    }

    private static bool IsFullNodeBounds(Clip clip, CoreRect space, CoreSize nodeSize) =>
        clip.Insets == CoreThickness.Zero &&
        clip.Radius == CoreCornerRadius.Zero &&
        space.X <= 0 &&
        space.Y <= 0 &&
        space.Right >= nodeSize.Width &&
        space.Bottom >= nodeSize.Height;

    internal static IGeometryImpl CreateGeometry(Clip clip, CoreRect space)
    {
        var left = space.X + clip.Insets.Left;
        var top = space.Y + clip.Insets.Top;
        var width = Math.Max(0, space.Width - clip.Insets.Left - clip.Insets.Right);
        var height = Math.Max(0, space.Height - clip.Insets.Top - clip.Insets.Bottom);

        var radius = NormalizeRadii(width, height, clip.Radius);

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.SetFillRule(FillRule.EvenOdd);
            BuildRoundedRect(context, left, top, width, height, radius);
        }

        return GetPlatformImplCore(geometry)
            ?? throw new NotSupportedException("StreamGeometry 没有产生可用的 IGeometryImpl。");
    }

    /// <summary>
    /// 把四角半径约束到矩形内，避免相邻圆角互相穿插。
    /// 先限制单角不超过半宽/半高，再按相邻两角之和不超过边长的比例整体缩小；
    /// 这与 Compose 的 RoundedRect 不一致时的视觉结果一致：圆角不会翻转。
    /// </summary>
    private static CoreCornerRadius NormalizeRadii(double width, double height, CoreCornerRadius radius)
    {
        if (width <= 0 || height <= 0)
            return CoreCornerRadius.Zero;

        var limit = Math.Min(width, height) / 2;
        var topLeft = Clamp(radius.TopLeft, limit);
        var topRight = Clamp(radius.TopRight, limit);
        var bottomRight = Clamp(radius.BottomRight, limit);
        var bottomLeft = Clamp(radius.BottomLeft, limit);

        var scale = 1.0;
        scale = Fit(scale, topLeft + topRight, width);
        scale = Fit(scale, bottomLeft + bottomRight, width);
        scale = Fit(scale, topLeft + bottomLeft, height);
        scale = Fit(scale, topRight + bottomRight, height);

        if (scale >= 1)
            return new CoreCornerRadius(topLeft, topRight, bottomRight, bottomLeft);

        return new CoreCornerRadius(
            topLeft * scale,
            topRight * scale,
            bottomRight * scale,
            bottomLeft * scale);
    }

    private static double Clamp(double value, double limit) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, limit) : 0;

    private static double Fit(double current, double sum, double side) =>
        sum > side && sum > 0 ? Math.Min(current, side / sum) : current;

    private static void BuildRoundedRect(
        StreamGeometryContext context,
        double left,
        double top,
        double width,
        double height,
        CoreCornerRadius radius)
    {
        var right = left + width;
        var bottom = top + height;
        var topLeft = radius.TopLeft;
        var topRight = radius.TopRight;
        var bottomRight = radius.BottomRight;
        var bottomLeft = radius.BottomLeft;

        if (width <= 0 || height <= 0)
        {
            // 空裁剪：保留一个退化图形，确保 FillContains 对任何点都为 false。
            context.BeginFigure(new AvaloniaPoint(left, top), true);
            context.LineTo(new AvaloniaPoint(left, top), false);
            context.EndFigure(true);
            return;
        }

        context.BeginFigure(new AvaloniaPoint(left + topLeft, top), true);

        context.LineTo(new AvaloniaPoint(right - topRight, top), false);
        if (topRight > 0)
        {
            context.ArcTo(
                new AvaloniaPoint(right, top + topRight),
                new AvaloniaSize(topRight, topRight),
                0,
                false,
                SweepDirection.Clockwise,
                false);
        }

        context.LineTo(new AvaloniaPoint(right, bottom - bottomRight), false);
        if (bottomRight > 0)
        {
            context.ArcTo(
                new AvaloniaPoint(right - bottomRight, bottom),
                new AvaloniaSize(bottomRight, bottomRight),
                0,
                false,
                SweepDirection.Clockwise,
                false);
        }

        context.LineTo(new AvaloniaPoint(left + bottomLeft, bottom), false);
        if (bottomLeft > 0)
        {
            context.ArcTo(
                new AvaloniaPoint(left, bottom - bottomLeft),
                new AvaloniaSize(bottomLeft, bottomLeft),
                0,
                false,
                SweepDirection.Clockwise,
                false);
        }

        context.LineTo(new AvaloniaPoint(left, top + topLeft), false);
        if (topLeft > 0)
        {
            context.ArcTo(
                new AvaloniaPoint(left + topLeft, top),
                new AvaloniaSize(topLeft, topLeft),
                0,
                false,
                SweepDirection.Clockwise,
                false);
        }

        context.EndFigure(true);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Clip")]
    private static extern IGeometryImpl? GetClipCore(CompositionVisual visual);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Clip")]
    private static extern void SetClipCore(CompositionVisual visual, IGeometryImpl? clip);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_PlatformImpl")]
    private static extern IGeometryImpl? GetPlatformImplCore(Geometry geometry);
}

/// <summary>
/// 单个节点视觉的裁剪缓存。裁剪几何只由“空间矩形 + 内缩 + 圆角”决定；
/// 这三者不变时复用同一个 <see cref="IGeometryImpl"/>，避免每帧重建路径。
/// </summary>
internal sealed class CompositionClipCache
{
    private bool _hasState;
    private CoreRect _space;
    private CoreThickness _insets;
    private CoreCornerRadius _radius;
    private IGeometryImpl? _geometry;

    public IGeometryImpl? Get(Clip clip, CoreRect space)
    {
        if (_hasState &&
            _space == space &&
            _insets == clip.Insets &&
            _radius == clip.Radius)
        {
            return _geometry;
        }

        _hasState = true;
        _space = space;
        _insets = clip.Insets;
        _radius = clip.Radius;
        _geometry = CompositionClipMapper.CreateGeometry(clip, space);
        return _geometry;
    }

    public void Clear()
    {
        _hasState = false;
        _geometry = null;
    }
}
