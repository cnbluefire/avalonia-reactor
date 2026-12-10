using System.Numerics;
using Avalonia.Media;
using Reactor.Core;
using AvaloniaVisual = global::Avalonia.Visual;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Core 的 GraphicsLayer（整体透明度、整体变换、缓存策略）写到 Avalonia 的 Visual 上。
/// Avalonia 会把这些属性转成底层的 CompositionVisual，因此 Core 不需要认识 CompositionVisual。
/// </summary>
public static class CompositionPresenter
{
    public static void Present(AvaloniaVisual visual, GraphicsLayer layer)
    {
        visual.Opacity = layer.Opacity;
        // 旧 Visual 路径用 Avalonia 自己的 RelativePoint 表达枢轴；
        // 新 CompositionVisual 路径在 CompositionNodeVisual 里把枢轴烘进矩阵。
        visual.RenderTransformOrigin = new global::Avalonia.RelativePoint(
            layer.TransformOrigin.PivotFractionX,
            layer.TransformOrigin.PivotFractionY,
            global::Avalonia.RelativeUnit.Relative);
        visual.RenderTransform = layer.Transform.IsIdentity
            ? null
            : new MatrixTransform(ToAvalonia(layer.Transform));

        RasterCacheBinder.Bind(visual, layer.CachePolicy);
    }

    internal static global::Avalonia.Matrix ToAvalonia(Matrix3x2 matrix) =>
        new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32);
}
