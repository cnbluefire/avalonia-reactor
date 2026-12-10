using System;
using System.Numerics;
using Avalonia.Rendering.Composition;
using AvaloniaVector = Avalonia.Vector;
using AvaloniaVector3D = Avalonia.Vector3D;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 把 Core 的 <see cref="Matrix3x2"/> 映射到 <see cref="CompositionVisual"/> 的公开变换属性。
///
/// CompositionVisual 没有公开的任意 2D 仿射矩阵入口，只有 Translation / Scale /
/// RotationAngle / AnchorPoint / CenterPoint。带切变（skew）的矩阵无法用这些属性无损表达，
/// 所以这里明确抛 <see cref="NotSupportedException"/>，而不是悄悄丢掉切变。
/// </summary>
internal static class CompositionTransformMapper
{
    private const double Epsilon = 1e-9;

    /// <summary>把矩阵分解为平移/缩放/角度（无锚点语义，锚点固定为原点）。切变与零缩放同 <see cref="Apply"/> 的限制。</summary>
    public static (AvaloniaVector3D Translation, AvaloniaVector3D Scale, float RotationAngle) Decompose(Matrix3x2 matrix)
    {
        var scaleX = Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12);
        if (scaleX < Epsilon)
        {
            throw new NotSupportedException(
                "CompositionVisual 无法表达 X 方向缩放到 0 的矩阵。请把这种变换保留在 DrawList 里。");
        }

        var rotation = Math.Atan2(matrix.M12, matrix.M11);
        var determinant = matrix.M11 * matrix.M22 - matrix.M12 * matrix.M21;
        var scaleY = determinant / scaleX;

        // 第二列相对第一列的垂直分量。纯平移/缩放/旋转为 0；不为 0 就是切变。
        var skew = matrix.M11 * matrix.M21 + matrix.M12 * matrix.M22;
        if (Math.Abs(skew) > Epsilon)
        {
            throw new NotSupportedException(
                "CompositionVisual 的公开属性无法表达切变（skew）。请把这种变换保留在 DrawList 里。");
        }

        return (
            new AvaloniaVector3D(matrix.M31, matrix.M32, 0),
            new AvaloniaVector3D(scaleX, scaleY, 1),
            (float)rotation);
    }

    public static void Apply(Matrix3x2 matrix, CompositionVisual visual)
    {
        if (matrix.IsIdentity)
        {
            Reset(visual);
            return;
        }

        var (translation, scale, rotation) = Decompose(matrix);

        visual.AnchorPoint = new AvaloniaVector(0, 0);
        visual.CenterPoint = default;
        visual.Translation = translation;
        visual.Scale = scale;
        visual.RotationAngle = rotation;
    }

    public static void Reset(CompositionVisual visual)
    {
        // 故意不清 CenterPoint：枢轴归动画所有者（经 CompositionRef 启动的服务端旋转在挂载时设好），
        // 同步只写自己拥有的变换属性；走矩阵分解的 Apply 路径需要清枢轴时在那里显式清（清零）。
        visual.AnchorPoint = new AvaloniaVector(0, 0);
        visual.Translation = default;
        visual.Scale = new AvaloniaVector3D(1, 1, 1);
        visual.RotationAngle = 0;
    }
}
