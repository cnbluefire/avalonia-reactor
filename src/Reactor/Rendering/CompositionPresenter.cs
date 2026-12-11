using System.Numerics;
using Avalonia.Media;
using Reactor.Core;
using AvaloniaVisual = global::Avalonia.Visual;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Core 的 VisualProperties（整体透明度、整体变换、缓存策略）写到 Avalonia 的 Visual 上。
/// Avalonia 会把这些属性转成底层的 CompositionVisual，因此 Core 不需要认识 CompositionVisual。
/// </summary>
public static class CompositionPresenter
{
    public static void Present(AvaloniaVisual visual, VisualProperties props)
    {
        visual.Opacity = props.Opacity;
        // 旧 Visual 路径用 Avalonia 自己的 RelativePoint 表达枢轴：旋转非零时用旋转枢轴，否则用缩放枢轴；
        // 新 CompositionVisual 路径在 CompositionNodeVisual 里把双枢轴烘进矩阵。
        var pivot = props.Rotation != 0 ? props.RotationPivot : props.ScalePivot;
        visual.RenderTransformOrigin = new global::Avalonia.RelativePoint(
            pivot.X,
            pivot.Y,
            global::Avalonia.RelativeUnit.Relative);
        var matrix = Matrix3x2.CreateScale((float)props.ScaleX, (float)props.ScaleY)
            * Matrix3x2.CreateRotation((float)props.Rotation)
            * Matrix3x2.CreateTranslation((float)props.TranslationX, (float)props.TranslationY);
        visual.RenderTransform = matrix.IsIdentity
            ? null
            : new MatrixTransform(ToAvalonia(matrix));

        RasterCacheBinder.Bind(visual, props.CachePolicy);
    }

    internal static global::Avalonia.Matrix ToAvalonia(Matrix3x2 matrix) =>
        new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32);
}
