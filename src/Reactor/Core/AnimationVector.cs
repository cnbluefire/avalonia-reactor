using System;

namespace Reactor.Core;

/// <summary>
/// 动画内部的定长数值向量。对应 Compose 的 <c>AnimationVector</c>。
///
/// 动画不直接对任意值做插值，而是先把值转成一个浮点向量，在向量上做加减/缩放，
/// 再转回原类型。这样 <c>TweenSpec&lt;float&gt;</c>、<c>TweenSpec&lt;Point&gt;</c>
/// 共用同一套时间曲线；向量最多 4 维，和 Compose 的 1D~4D 对齐。
/// </summary>
public abstract class AnimationVector : IEquatable<AnimationVector>
{
    /// <summary>分量个数；决定 <see cref="AnimationVector1D"/> 等具体类型。</summary>
    public abstract int Size { get; }

    /// <summary>按分量下标读取。越界抛 <see cref="ArgumentOutOfRangeException"/>。</summary>
    public abstract float this[int index] { get; }

    /// <summary>同维度的零向量。速度归零和动画起点会用到。</summary>
    public abstract AnimationVector NewVector();

    /// <summary>同维度、同分量的副本。</summary>
    public abstract AnimationVector Copy();

    /// <summary>逐分量相加。</summary>
    public abstract AnimationVector Plus(AnimationVector other);

    /// <summary>逐分量相减。</summary>
    public abstract AnimationVector Minus(AnimationVector other);

    /// <summary>逐分量乘以一个标量。</summary>
    public abstract AnimationVector Scale(float factor);

    public abstract bool Equals(AnimationVector? other);

    public abstract override bool Equals(object? obj);

    public abstract override int GetHashCode();

    /// <summary>检查参与运算的向量维度一致；不同维度直接拒绝，避免静默截断。</summary>
    protected static void EnsureSameSize(AnimationVector self, AnimationVector other)
    {
        if (other.Size != self.Size)
        {
            throw new ArgumentException(
                $"向量维度不一致：{self.Size} 与 {other.Size}。",
                nameof(other));
        }
    }

    /// <summary>统一下标检查。</summary>
    protected static void CheckIndex(int index, int size)
    {
        if ((uint)index >= (uint)size)
            throw new ArgumentOutOfRangeException(nameof(index));
    }
}

/// <summary>一维向量。对应 Compose 的 <c>AnimationVector1D</c>。</summary>
public sealed class AnimationVector1D : AnimationVector
{
    public AnimationVector1D(float value) => Value = value;

    public float Value { get; }

    public override int Size => 1;

    public override float this[int index]
    {
        get
        {
            CheckIndex(index, 1);
            return Value;
        }
    }

    public override AnimationVector NewVector() => new AnimationVector1D(0);

    public override AnimationVector Copy() => new AnimationVector1D(Value);

    public override AnimationVector Plus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        return new AnimationVector1D(Value + ((AnimationVector1D)other).Value);
    }

    public override AnimationVector Minus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        return new AnimationVector1D(Value - ((AnimationVector1D)other).Value);
    }

    public override AnimationVector Scale(float factor) => new AnimationVector1D(Value * factor);

    public override bool Equals(AnimationVector? other) =>
        other is AnimationVector1D v && v.Value.Equals(Value);

    public override bool Equals(object? obj) => Equals(obj as AnimationVector);

    public override int GetHashCode() => Value.GetHashCode();

    public override string ToString() => $"AnimationVector1D({Value:0.####})";
}

/// <summary>二维向量。对应 Compose 的 <c>AnimationVector2D</c>。</summary>
public sealed class AnimationVector2D : AnimationVector
{
    public AnimationVector2D(float x, float y)
    {
        X = x;
        Y = y;
    }

    public float X { get; }

    public float Y { get; }

    public override int Size => 2;

    public override float this[int index] => index switch
    {
        0 => X,
        1 => Y,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    public override AnimationVector NewVector() => new AnimationVector2D(0, 0);

    public override AnimationVector Copy() => new AnimationVector2D(X, Y);

    public override AnimationVector Plus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        var v = (AnimationVector2D)other;
        return new AnimationVector2D(X + v.X, Y + v.Y);
    }

    public override AnimationVector Minus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        var v = (AnimationVector2D)other;
        return new AnimationVector2D(X - v.X, Y - v.Y);
    }

    public override AnimationVector Scale(float factor) => new AnimationVector2D(X * factor, Y * factor);

    public override bool Equals(AnimationVector? other) =>
        other is AnimationVector2D v && v.X.Equals(X) && v.Y.Equals(Y);

    public override bool Equals(object? obj) => Equals(obj as AnimationVector);

    public override int GetHashCode() => HashCode.Combine(X, Y);

    public override string ToString() => $"AnimationVector2D({X:0.####}, {Y:0.####})";
}

/// <summary>三维向量。对应 Compose 的 <c>AnimationVector3D</c>。</summary>
public sealed class AnimationVector3D : AnimationVector
{
    public AnimationVector3D(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public float X { get; }

    public float Y { get; }

    public float Z { get; }

    public override int Size => 3;

    public override float this[int index] => index switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    public override AnimationVector NewVector() => new AnimationVector3D(0, 0, 0);

    public override AnimationVector Copy() => new AnimationVector3D(X, Y, Z);

    public override AnimationVector Plus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        var v = (AnimationVector3D)other;
        return new AnimationVector3D(X + v.X, Y + v.Y, Z + v.Z);
    }

    public override AnimationVector Minus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        var v = (AnimationVector3D)other;
        return new AnimationVector3D(X - v.X, Y - v.Y, Z - v.Z);
    }

    public override AnimationVector Scale(float factor) =>
        new AnimationVector3D(X * factor, Y * factor, Z * factor);

    public override bool Equals(AnimationVector? other) =>
        other is AnimationVector3D v && v.X.Equals(X) && v.Y.Equals(Y) && v.Z.Equals(Z);

    public override bool Equals(object? obj) => Equals(obj as AnimationVector);

    public override int GetHashCode() => HashCode.Combine(X, Y, Z);

    public override string ToString() => $"AnimationVector3D({X:0.####}, {Y:0.####}, {Z:0.####})";
}

/// <summary>四维向量。对应 Compose 的 <c>AnimationVector4D</c>。</summary>
public sealed class AnimationVector4D : AnimationVector
{
    public AnimationVector4D(float x, float y, float z, float w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }

    public float X { get; }

    public float Y { get; }

    public float Z { get; }

    public float W { get; }

    public override int Size => 4;

    public override float this[int index] => index switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        3 => W,
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    public override AnimationVector NewVector() => new AnimationVector4D(0, 0, 0, 0);

    public override AnimationVector Copy() => new AnimationVector4D(X, Y, Z, W);

    public override AnimationVector Plus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        var v = (AnimationVector4D)other;
        return new AnimationVector4D(X + v.X, Y + v.Y, Z + v.Z, W + v.W);
    }

    public override AnimationVector Minus(AnimationVector other)
    {
        EnsureSameSize(this, other);
        var v = (AnimationVector4D)other;
        return new AnimationVector4D(X - v.X, Y - v.Y, Z - v.Z, W - v.W);
    }

    public override AnimationVector Scale(float factor) =>
        new AnimationVector4D(X * factor, Y * factor, Z * factor, W * factor);

    public override bool Equals(AnimationVector? other) =>
        other is AnimationVector4D v &&
        v.X.Equals(X) && v.Y.Equals(Y) && v.Z.Equals(Z) && v.W.Equals(W);

    public override bool Equals(object? obj) => Equals(obj as AnimationVector);

    public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);

    public override string ToString() =>
        $"AnimationVector4D({X:0.####}, {Y:0.####}, {Z:0.####}, {W:0.####})";
}

/// <summary>
/// 双向转换器：在动画目标类型 <typeparamref name="T"/> 和向量 <typeparamref name="V"/> 之间往返。
/// 对应 Compose 的 <c>TwoWayConverter</c>。
///
/// 转换必须满足“同一值往返后不变”，否则动画结束时会跳变。
/// </summary>
public sealed class TwoWayConverter<T, V> where V : AnimationVector
{
    public TwoWayConverter(Func<T, V> convertToVector, Func<V, T> convertFromVector)
    {
        ConvertToVector = convertToVector ?? throw new ArgumentNullException(nameof(convertToVector));
        ConvertFromVector = convertFromVector ?? throw new ArgumentNullException(nameof(convertFromVector));
    }

    public Func<T, V> ConvertToVector { get; }

    public Func<V, T> ConvertFromVector { get; }
}

/// <summary>
/// 常用 <see cref="TwoWayConverter{T,V}"/>。对应 Compose 的 <c>VectorConverters</c>。
/// 动画向量是 <see cref="float"/>，所以 <see cref="double"/> 转换会有精度收窄；
/// 布局尺寸/偏移的动画精度足够。
/// </summary>
public static class TwoWayConverters
{
    public static TwoWayConverter<float, AnimationVector1D> Float { get; } =
        new(value => new AnimationVector1D(value), vector => vector.Value);

    public static TwoWayConverter<double, AnimationVector1D> Double { get; } =
        new(value => new AnimationVector1D((float)value), vector => vector.Value);

    public static TwoWayConverter<Point, AnimationVector2D> Point { get; } =
        new(value => new AnimationVector2D((float)value.X, (float)value.Y),
            vector => new Point(vector.X, vector.Y));

    public static TwoWayConverter<Size, AnimationVector2D> Size { get; } =
        new(value => new AnimationVector2D((float)value.Width, (float)value.Height),
            vector => new Size(vector.X, vector.Y));
}
