using System;
using System.Collections.Generic;
using System.Linq;

namespace Reactor.Core;

public enum HorizontalAlignment
{
    /// <summary>绝对左对齐，RTL 下仍是左。</summary>
    Left,

    /// <summary>逻辑起点，RTL 下镜像到右。</summary>
    Start,

    Center,

    /// <summary>绝对右对齐，RTL 下仍是右。</summary>
    Right,

    /// <summary>逻辑终点，RTL 下镜像到左。</summary>
    End,

    Stretch,
}

public enum VerticalAlignment
{
    Top,
    Start,
    Center,
    Bottom,
    End,
    Stretch,
}

/// <summary>什么都不排的叶子策略。没有子节点，尺寸为 0。</summary>
public sealed class LeafMeasurePolicy : MeasurePolicy
{
    public static readonly LeafMeasurePolicy Instance = new();

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        // Compose 的 Layout 默认把空内容约束到 constraints.constrain(Size.Zero)：
        // tight 约束下叶子会撑满，loose 约束下才是 0。
        var size = constraints.Constrain(Size.Zero);
        return scope.Layout(size.Width, size.Height, _ => { });
    }
}

/// <summary>父容器读取子项放置数据的统一入口：自身对齐（Align 修饰器，按轴合并、首个非空胜出）
/// 与主轴权重（Weight 修饰器优先，其次 Spacer 元素默认权重）。</summary>
internal static class LayoutParentData
{
    public static (HorizontalAlignment? Horizontal, VerticalAlignment? Vertical) AlignOf(Measurable measurable)
    {
        HorizontalAlignment? horizontal = null;
        VerticalAlignment? vertical = null;
        if (measurable is Node node)
        {
            foreach (var align in node.Modifiers.FindAll<AlignPlacement>())
            {
                horizontal ??= align.Horizontal;
                vertical ??= align.Vertical;
                if (horizontal is not null && vertical is not null)
                    break;
            }
        }

        return (horizontal, vertical);
    }

    public static (float Weight, bool Fill) WeightOf(Measurable measurable)
    {
        if (measurable is Node node && node.Modifiers.Find<WeightPlacement>() is { Weight: > 0 } weighted)
            return (weighted.Weight, weighted.Fill);
        if (measurable is SpacerNode spacer && spacer.Weight > 0)
            return (spacer.Weight, true);
        return (0, true);
    }
}

/// <summary>纵向排列（Compose Column 语义）：无权重子项先按递减剩余主轴量测，
/// 加权子项在量测期按剩余比例分配（主轴无限时权重忽略）；交叉轴按子项自身对齐或内容对齐摆放。</summary>
public sealed class ColumnLayout : MeasurePolicy
{
    public ColumnLayout(double spacing = 0)
    {
        Spacing = spacing;
    }

    public double Spacing { get; set; }

    public HorizontalAlignment HorizontalContentAlignment { get; set; } = HorizontalAlignment.Left;

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var count = measurables.Count;
        var placeables = new Placeable[count];
        var weights = new float[count];
        var fills = new bool[count];
        var aligns = new (HorizontalAlignment? Horizontal, VerticalAlignment? Vertical)[count];
        var totalWeight = 0f;
        for (var i = 0; i < count; i++)
        {
            (weights[i], fills[i]) = LayoutParentData.WeightOf(measurables[i]);
            aligns[i] = LayoutParentData.AlignOf(measurables[i]);
            totalWeight += weights[i];
        }

        // Compose 口径：加权分配只发生在量测期且主轴有界时；无限主轴（滚动内容）权重忽略、按期望量测。
        var mainInfinite = double.IsInfinity(constraints.MaxHeight);
        var weightedActive = !mainInfinite && totalWeight > 0;

        var fixedHeight = 0.0;
        var width = 0.0;
        for (var i = 0; i < count; i++)
        {
            if (weightedActive && weights[i] > 0)
                continue;
            var remaining = mainInfinite
                ? double.PositiveInfinity
                : Math.Max(0, constraints.MaxHeight - (fixedHeight + Spacing * i));
            var placeable = scope.Measure(measurables[i], Constraints.Loose(constraints.MaxWidth, remaining));
            placeables[i] = placeable;
            fixedHeight += placeable.Height;
            width = Math.Max(width, placeable.Width);
        }

        if (weightedActive)
        {
            var gaps = count > 0 ? Spacing * (count - 1) : 0;
            var remaining = Math.Max(0, constraints.MaxHeight - (fixedHeight + gaps));
            for (var i = 0; i < count; i++)
            {
                if (weights[i] <= 0)
                    continue;
                var allocation = remaining * weights[i] / totalWeight;
                var childConstraints = fills[i]
                    ? new Constraints(0, constraints.MaxWidth, allocation, allocation)
                    : Constraints.Loose(constraints.MaxWidth, allocation);
                var placeable = scope.Measure(measurables[i], childConstraints);
                placeables[i] = placeable;
                width = Math.Max(width, placeable.Width);
            }
        }

        var height = 0.0;
        for (var i = 0; i < count; i++)
        {
            height += placeables[i].Height;
            if (i > 0)
                height += Spacing;
        }

        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            // 排列期拉伸再分配：父槽大于量测期望时，多出主轴空间按 Fill 权重比例补给加权子项
            // （Compose 无排列拉伸阶段，此为本框架 WinUI 排列契约下的对应补位，如选择头被拉宽后箭头贴右）。
            var totalFillWeight = 0f;
            for (var i = 0; i < count; i++)
            {
                if (fills[i] && weights[i] > 0)
                    totalFillWeight += weights[i];
            }

            var leftover = Math.Max(0, s.ParentHeight - height);
            var y = 0.0;
            for (var i = 0; i < count; i++)
            {
                var placeable = placeables[i];
                var effectiveHorizontal = aligns[i].Horizontal ?? HorizontalContentAlignment;
                var arrangedWidth = effectiveHorizontal == HorizontalAlignment.Stretch
                    ? s.ParentWidth
                    : placeable.Width;
                var arrangedHeight = placeable.Height +
                    (totalFillWeight > 0 && fills[i] && weights[i] > 0
                        ? leftover * weights[i] / totalFillWeight
                        : 0);
                var arrangedSize = new Size(arrangedWidth, arrangedHeight);
                var x = HorizontalOffset(s.ParentWidth, arrangedWidth, effectiveHorizontal);
                if (effectiveHorizontal is HorizontalAlignment.Start or HorizontalAlignment.End)
                    s.ArrangeRelative(placeable, x, y, arrangedSize);
                else
                    s.Arrange(placeable, x, y, arrangedSize);
                y += arrangedHeight;
                if (i < count - 1)
                    y += Spacing;
            }
        });
    }


    internal static double HorizontalOffset(double parentWidth, double childWidth, HorizontalAlignment alignment) =>
        alignment switch
        {
            HorizontalAlignment.Center => (parentWidth - childWidth) / 2,
            HorizontalAlignment.Right or HorizontalAlignment.End => parentWidth - childWidth,
            _ => 0,
        };
}

/// <summary>横向排列。Compose Row 的简化版：间距 + 垂直对齐；支持 RTL 镜像。</summary>
public sealed class RowLayout : MeasurePolicy
{
    public RowLayout(double spacing = 0)
    {
        Spacing = spacing;
    }

    public double Spacing { get; set; }

    public VerticalAlignment VerticalContentAlignment { get; set; } = VerticalAlignment.Top;

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var count = measurables.Count;
        var placeables = new Placeable[count];
        var weights = new float[count];
        var fills = new bool[count];
        var aligns = new (HorizontalAlignment? Horizontal, VerticalAlignment? Vertical)[count];
        var totalWeight = 0f;
        for (var i = 0; i < count; i++)
        {
            (weights[i], fills[i]) = LayoutParentData.WeightOf(measurables[i]);
            aligns[i] = LayoutParentData.AlignOf(measurables[i]);
            totalWeight += weights[i];
        }

        // Compose 口径：加权分配只发生在量测期且主轴有界时；无限主轴（滚动内容）权重忽略、按期望量测。
        var mainInfinite = double.IsInfinity(constraints.MaxWidth);
        var weightedActive = !mainInfinite && totalWeight > 0;

        var fixedWidth = 0.0;
        var height = 0.0;
        for (var i = 0; i < count; i++)
        {
            if (weightedActive && weights[i] > 0)
                continue;
            var remaining = mainInfinite
                ? double.PositiveInfinity
                : Math.Max(0, constraints.MaxWidth - (fixedWidth + Spacing * i));
            var placeable = scope.Measure(measurables[i], Constraints.Loose(remaining, constraints.MaxHeight));
            placeables[i] = placeable;
            fixedWidth += placeable.Width;
            height = Math.Max(height, placeable.Height);
        }

        if (weightedActive)
        {
            var gaps = count > 0 ? Spacing * (count - 1) : 0;
            var remaining = Math.Max(0, constraints.MaxWidth - (fixedWidth + gaps));
            for (var i = 0; i < count; i++)
            {
                if (weights[i] <= 0)
                    continue;
                var allocation = remaining * weights[i] / totalWeight;
                var childConstraints = fills[i]
                    ? new Constraints(allocation, allocation, 0, constraints.MaxHeight)
                    : Constraints.Loose(allocation, constraints.MaxHeight);
                var placeable = scope.Measure(measurables[i], childConstraints);
                placeables[i] = placeable;
                height = Math.Max(height, placeable.Height);
            }
        }

        var width = 0.0;
        for (var i = 0; i < count; i++)
        {
            width += placeables[i].Width;
            if (i > 0)
                width += Spacing;
        }

        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            // 排列期拉伸再分配（与 Column 对偶）：多出主轴空间按 Fill 权重比例补给加权子项。
            var totalFillWeight = 0f;
            for (var i = 0; i < count; i++)
            {
                if (fills[i] && weights[i] > 0)
                    totalFillWeight += weights[i];
            }

            var leftover = Math.Max(0, s.ParentWidth - width);
            var x = 0.0;
            for (var i = 0; i < count; i++)
            {
                var placeable = placeables[i];
                var effectiveVertical = aligns[i].Vertical ?? VerticalContentAlignment;
                var arrangedHeight = effectiveVertical == VerticalAlignment.Stretch
                    ? s.ParentHeight
                    : placeable.Height;
                var arrangedWidth = placeable.Width +
                    (totalFillWeight > 0 && fills[i] && weights[i] > 0
                        ? leftover * weights[i] / totalFillWeight
                        : 0);
                var y = VerticalOffset(s.ParentHeight, arrangedHeight, effectiveVertical);
                s.ArrangeRelative(placeable, x, y, new Size(arrangedWidth, arrangedHeight));
                x += arrangedWidth;
                if (i < count - 1)
                    x += Spacing;
            }
        });
    }

    internal static double VerticalOffset(double parentHeight, double childHeight, VerticalAlignment alignment) =>
        alignment switch
        {
            VerticalAlignment.Center => (parentHeight - childHeight) / 2,
            VerticalAlignment.Bottom or VerticalAlignment.End => parentHeight - childHeight,
            _ => 0,
        };
}

/// <summary>叠放。Compose Box 的简化版：默认不传递 min 约束；支持对齐和 Stretch。</summary>
public sealed class BoxLayout : MeasurePolicy
{
    public HorizontalAlignment HorizontalContentAlignment { get; set; } = HorizontalAlignment.Left;

    public VerticalAlignment VerticalContentAlignment { get; set; } = VerticalAlignment.Top;

    /// <summary>Compose Box 的 propagateMinConstraints。默认 false。</summary>
    public bool PropagateMinConstraints { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var aligns = new (HorizontalAlignment? Horizontal, VerticalAlignment? Vertical)[measurables.Count];
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
            aligns[i] = LayoutParentData.AlignOf(measurables[i]);
            var childConstraints = new Constraints(
                PropagateMinConstraints ? constraints.MinWidth : 0,
                constraints.MaxWidth,
                PropagateMinConstraints ? constraints.MinHeight : 0,
                constraints.MaxHeight);

            // Stretch 不在量测期强制子项尺寸（那是排列期槽位的事）；量测只取期望尺寸。
            var placeable = scope.Measure(measurables[i], childConstraints);
            placeables[i] = placeable;
            width = Math.Max(width, placeable.Width);
            height = Math.Max(height, placeable.Height);
        }

        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            for (var i = 0; i < placeables.Length; i++)
            {
                var placeable = placeables[i];
                // 每子项自身对齐优先，缺失轴回退内容对齐（均匀写法兼容、逐子项定角可用）。
                var effectiveHorizontal = aligns[i].Horizontal ?? HorizontalContentAlignment;
                var effectiveVertical = aligns[i].Vertical ?? VerticalContentAlignment;
                var arrangedWidth = effectiveHorizontal == HorizontalAlignment.Stretch
                    ? s.ParentWidth
                    : placeable.Width;
                var arrangedHeight = effectiveVertical == VerticalAlignment.Stretch
                    ? s.ParentHeight
                    : placeable.Height;
                var x = ColumnLayout.HorizontalOffset(s.ParentWidth, arrangedWidth, effectiveHorizontal);
                var y = RowLayout.VerticalOffset(s.ParentHeight, arrangedHeight, effectiveVertical);
                var arrangedSize = new Size(arrangedWidth, arrangedHeight);

                if (effectiveHorizontal is HorizontalAlignment.Start or HorizontalAlignment.End)
                    s.ArrangeRelative(placeable, x, y, arrangedSize);
                else
                    s.Arrange(placeable, x, y, arrangedSize);
            }
        });
    }

}

/// <summary>固定宽高策略包装器。未指定的维度沿用内容尺寸。</summary>
public sealed class FixedSize : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public FixedSize(double? width, double? height, MeasurePolicy? inner = null)
    {
        Width = width;
        Height = height;
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public double? Width { get; set; }

    public double? Height { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var childConstraints = new Constraints(
            Width ?? constraints.MinWidth,
            Width ?? constraints.MaxWidth,
            Height ?? constraints.MinHeight,
            Height ?? constraints.MaxHeight);

        var content = _inner.Measure(scope, measurables, childConstraints);
        var size = constraints.Constrain(new Size(
            Width ?? content.Width,
            Height ?? content.Height));

        // 固定维度内层按固定尺寸排列（槽再大也不拉长），未定维度跟随最终尺寸。
        return scope.Layout(size.Width, size.Height, s =>
            content.ArrangeChildren(
                new Size(Width ?? s.ParentWidth, Height ?? s.ParentHeight), s));
    }
}

/// <summary>尽量填满父容器给出的最大空间。</summary>
public sealed class FillMax : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public FillMax(MeasurePolicy? inner = null)
    {
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var width = double.IsInfinity(constraints.MaxWidth) ? constraints.MinWidth : constraints.MaxWidth;
        var height = double.IsInfinity(constraints.MaxHeight) ? constraints.MinHeight : constraints.MaxHeight;

        var content = _inner.Measure(scope, measurables, Constraints.Tight(width, height));
        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
            content.ArrangeChildren(new Size(s.ParentWidth, s.ParentHeight), s));
    }
}

/// <summary>只给子树加一个摆放偏移，不改变测量结果。</summary>
public sealed class Offset : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public Offset(Point offset, MeasurePolicy? inner = null)
    {
        Value = offset;
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public Point Value { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var content = _inner.Measure(scope, measurables, constraints);
        return scope.Layout(
            content.Width,
            content.Height,
            s => content.ArrangeChildren(
                new Size(s.ParentWidth, s.ParentHeight),
                s.WithOffset(Value.X, Value.Y)));
    }
}

/// <summary>网格轨道种类：自动（按内容期望）、固定像素、星形（按剩余空间权重分配）。</summary>
public enum GridTrackKind
{
    Auto,
    Pixel,
    Star,
}

/// <summary>网格单条轨道定义（对齐 Avalonia 的 ColumnDefinition/RowDefinition：尺寸 + Min/Max 钳制）。
/// 默认 Min=0、Max=正无穷；Pixel 轨道的基准值为 <see cref="Value"/>（按 Min/Max 钳制生效）。</summary>
public readonly struct GridTrack : IEquatable<GridTrack>
{
    public GridTrack(GridTrackKind kind, double value)
    {
        Kind = kind;
        Value = value;
        Min = 0;
        Max = double.PositiveInfinity;
    }

    public GridTrackKind Kind { get; }
    public double Value { get; }
    public double Min { get; init; }
    public double Max { get; init; }

    public static GridTrack Auto => new(GridTrackKind.Auto, 0);

    public static GridTrack Pixel(double value) => new(GridTrackKind.Pixel, value);

    public static GridTrack Star(double weight = 1) => new(GridTrackKind.Star, weight);

    public bool Equals(GridTrack other) =>
        Kind == other.Kind && Value.Equals(other.Value) && Min.Equals(other.Min) && Max.Equals(other.Max);

    public override bool Equals(object? obj) => obj is GridTrack other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Kind, Value, Min, Max);

    public static bool operator ==(GridTrack left, GridTrack right) => left.Equals(right);

    public static bool operator !=(GridTrack left, GridTrack right) => !left.Equals(right);
}

/// <summary>
/// 网格策略：算法逐方法移植 Avalonia 的 Grid（源自 WPF/WinUI 的 Grid 布局），含定义校验、
/// 格分组量测（Px/Auto→Star+Auto→Star 列→其余四组按序）、跨轨道期望回分、星号 max-discrepancy 解析
/// 与排列期最终尺寸解析。两处明确偏差：不实现 SharedSizeScope（WinUI 亦无）、不实现布局舍入；
/// 子项放置经 <see cref="GridCellPlacement"/> 修饰器附加，超界钳制、无附加子项落 (0,0) 格。
/// 轨道为空时补单条默认星轨道（1*）；量测约束无限的轴上星号按 Auto 对待（sizeToContent）。
/// </summary>
public sealed class GridLayout : MeasurePolicy
{
    public GridLayout(
        IReadOnlyList<GridTrack>? rows = null,
        IReadOnlyList<GridTrack>? columns = null,
        double rowSpacing = 0, double columnSpacing = 0)
    {
        Rows = rows ?? Array.Empty<GridTrack>();
        Columns = columns ?? Array.Empty<GridTrack>();
        RowSpacing = rowSpacing;
        ColumnSpacing = columnSpacing;
    }

    public IReadOnlyList<GridTrack> Rows { get; }
    public IReadOnlyList<GridTrack> Columns { get; }
    public double RowSpacing { get; set; }
    public double ColumnSpacing { get; set; }

    private const int LayoutLoopMaxCount = 5;

    [Flags]
    private enum LayoutTimeSizeType : byte
    {
        None = 0x00,
        Pixel = 0x01,
        Auto = 0x02,
        Star = 0x04,
    }

    private sealed class Def
    {
        public Def(GridTrack track) => Track = track;

        public GridTrack Track { get; }
        public LayoutTimeSizeType SizeType;
        public double MinSize;
        public double MeasureSize;
        public double SizeCache;
        public double FinalOffset;

        public GridTrackKind UserKind => Track.Kind;
        public double UserValue => Track.Value;
        public double UserMinSize => Track.Min;
        public double UserMaxSize => Track.Max;
        public bool IsStarUser => Track.Kind == GridTrackKind.Star;
        public bool IsAutoUser => Track.Kind == GridTrackKind.Auto;

        // DefinitionBase.PreferredSize（无 SharedSize 时）
        public double PreferredSize
        {
            get
            {
                var preferred = MinSize;
                if (SizeType != LayoutTimeSizeType.Auto && preferred < MeasureSize)
                    preferred = MeasureSize;
                return preferred;
            }
        }

        public double MinSizeForArrange => MinSize;
        public double RawMinSize => MinSize;

        public void UpdateMinSize(double value) => MinSize = Math.Max(MinSize, value);
        public void SetMinSize(double value) => MinSize = value;
    }

    private struct Cell
    {
        public int ColumnIndex;
        public int RowIndex;
        public int ColumnSpan;
        public int RowSpan;
        public LayoutTimeSizeType SizeTypeU;
        public LayoutTimeSizeType SizeTypeV;
        public int Next;

        public bool IsStarU => (SizeTypeU & LayoutTimeSizeType.Star) == LayoutTimeSizeType.Star;
        public bool IsAutoU => (SizeTypeU & LayoutTimeSizeType.Auto) == LayoutTimeSizeType.Auto;
        public bool IsStarV => (SizeTypeV & LayoutTimeSizeType.Star) == LayoutTimeSizeType.Star;
        public bool IsAutoV => (SizeTypeV & LayoutTimeSizeType.Auto) == LayoutTimeSizeType.Auto;
    }

    private static bool HasAll(LayoutTimeSizeType flags, LayoutTimeSizeType wanted) =>
        (flags & wanted) == wanted;

    private static LayoutTimeSizeType GetLengthTypeForRange(IReadOnlyList<Def> definitions, int start, int count)
    {
        var lengthType = LayoutTimeSizeType.None;
        var i = start + count - 1;
        do
        {
            lengthType |= definitions[i].SizeType;
        } while (--i >= start);

        return lengthType;
    }

    private static double GetMeasureSizeForRange(IReadOnlyList<Def> definitions, int start, int count, double spacing)
    {
        double measureSize = -spacing;
        var i = start + count - 1;
        do
        {
            measureSize += spacing +
                (definitions[i].SizeType == LayoutTimeSizeType.Auto ? definitions[i].MinSize : definitions[i].MeasureSize);
        } while (--i >= start);

        return measureSize;
    }

    private static double GetFinalSizeForRange(IReadOnlyList<Def> definitions, int start, int count, double spacing)
    {
        double size = -spacing;
        var i = start + count - 1;
        do
        {
            size += spacing + definitions[i].SizeCache;
        } while (--i >= start);

        return size;
    }

    private static double CalculateDesiredSize(IReadOnlyList<Def> definitions)
    {
        double desired = 0;
        for (var i = 0; i < definitions.Count; i++)
            desired += definitions[i].MinSize;
        return desired;
    }

    private static Def[] ValidateStructure(IReadOnlyList<GridTrack> tracks)
    {
        if (tracks.Count == 0)
            return new[] { new Def(GridTrack.Star(1)) };
        var defs = new Def[tracks.Count];
        for (var i = 0; i < tracks.Count; i++)
            defs[i] = new Def(tracks[i]);
        return defs;
    }

    private static void ValidateDefinitionsLayout(Def[] definitions, bool treatStarAsAuto)
    {
        foreach (var def in definitions)
        {
            def.SetMinSize(0);
            double userMinSize = def.UserMinSize;
            double userMaxSize = def.UserMaxSize;
            double userSize;

            switch (def.UserKind)
            {
                case GridTrackKind.Pixel:
                    def.SizeType = LayoutTimeSizeType.Pixel;
                    userSize = def.UserValue;
                    userMinSize = Math.Max(userMinSize, Math.Min(userSize, userMaxSize));
                    break;
                case GridTrackKind.Auto:
                    def.SizeType = LayoutTimeSizeType.Auto;
                    userSize = double.PositiveInfinity;
                    break;
                case GridTrackKind.Star:
                    def.SizeType = treatStarAsAuto ? LayoutTimeSizeType.Auto : LayoutTimeSizeType.Star;
                    userSize = double.PositiveInfinity;
                    break;
                default:
                    def.SizeType = LayoutTimeSizeType.None;
                    userSize = 0;
                    break;
            }

            def.UpdateMinSize(userMinSize);
            def.MeasureSize = Math.Max(userMinSize, Math.Min(userSize, userMaxSize));
        }
    }

    private sealed class GridMeasureState
    {
        public required MeasureScope Scope;
        public required IReadOnlyList<Measurable> Measurables;
        public required Def[] DefsU;
        public required Def[] DefsV;
        public required Cell[] Cells;
        public required Placeable[] Placeables;
        public required double[] DesiredWidths;
        public required double[] DesiredHeights;
        public double ColumnSpacing;
        public double RowSpacing;

        public void MeasureCell(int cellIndex, bool forceInfinityV)
        {
            var cell = Cells[cellIndex];
            double cellMeasureWidth;
            double cellMeasureHeight;

            if (cell.IsAutoU && !cell.IsStarU)
                cellMeasureWidth = double.PositiveInfinity;
            else
                cellMeasureWidth = GetMeasureSizeForRange(DefsU, cell.ColumnIndex, cell.ColumnSpan, ColumnSpacing);

            if (forceInfinityV)
                cellMeasureHeight = double.PositiveInfinity;
            else if (cell.IsAutoV && !cell.IsStarV)
                cellMeasureHeight = double.PositiveInfinity;
            else
                cellMeasureHeight = GetMeasureSizeForRange(DefsV, cell.RowIndex, cell.RowSpan, RowSpacing);

            var placeable = Scope.Measure(
                Measurables[cellIndex],
                Constraints.Loose(cellMeasureWidth, cellMeasureHeight));
            Placeables[cellIndex] = placeable;
            // 与 Avalonia 的 DesiredSize 口径一致：量测结果钳到本次格约束内再登记/摆放。
            DesiredWidths[cellIndex] = double.IsInfinity(cellMeasureWidth)
                ? placeable.Width
                : Math.Min(placeable.Width, cellMeasureWidth);
            DesiredHeights[cellIndex] = double.IsInfinity(cellMeasureHeight)
                ? placeable.Height
                : Math.Min(placeable.Height, cellMeasureHeight);
        }

        public void MeasureCellsGroup(int head, bool ignoreDesiredSizeU, bool forceInfinityV, out bool hasDesiredSizeUChanged)
        {
            hasDesiredSizeUChanged = false;
            if (head < 0)
                return;

            Dictionary<(int Start, int Count, bool U), double>? spanStore = null;
            var ignoreDesiredSizeV = forceInfinityV;

            var i = head;
            do
            {
                double oldWidth = DesiredWidths[i];
                MeasureCell(i, forceInfinityV);

                if (Math.Abs(DesiredWidths[i] - oldWidth) > 1e-9)
                    hasDesiredSizeUChanged = true;

                if (!ignoreDesiredSizeU)
                {
                    if (Cells[i].ColumnSpan == 1)
                    {
                        DefsU[Cells[i].ColumnIndex].UpdateMinSize(
                            Math.Min(DesiredWidths[i], DefsU[Cells[i].ColumnIndex].UserMaxSize));
                    }
                    else
                    {
                        spanStore ??= new Dictionary<(int, int, bool), double>();
                        var key = (Cells[i].ColumnIndex, Cells[i].ColumnSpan, true);
                        if (!spanStore.TryGetValue(key, out var existing) || DesiredWidths[i] > existing)
                            spanStore[key] = DesiredWidths[i];
                    }
                }

                if (!ignoreDesiredSizeV)
                {
                    if (Cells[i].RowSpan == 1)
                    {
                        DefsV[Cells[i].RowIndex].UpdateMinSize(
                            Math.Min(DesiredHeights[i], DefsV[Cells[i].RowIndex].UserMaxSize));
                    }
                    else
                    {
                        spanStore ??= new Dictionary<(int, int, bool), double>();
                        var key = (Cells[i].RowIndex, Cells[i].RowSpan, false);
                        if (!spanStore.TryGetValue(key, out var existing) || DesiredHeights[i] > existing)
                            spanStore[key] = DesiredHeights[i];
                    }
                }

                i = Cells[i].Next;
            } while (i >= 0);

            if (spanStore is not null)
            {
                foreach (var ((start, count, u), desiredSize) in spanStore)
                {
                    EnsureMinSizeInDefinitionRange(
                        u ? DefsU : DefsV, start, count, u ? ColumnSpacing : RowSpacing, desiredSize);
                }
            }
        }

        public void MeasureCellsGroup(int head, bool ignoreDesiredSizeU, bool forceInfinityV) =>
            MeasureCellsGroup(head, ignoreDesiredSizeU, forceInfinityV, out _);

        private static void EnsureMinSizeInDefinitionRange(
            Def[] definitions, int start, int count, double spacing, double desiredSize)
        {
            double requestedSize = Math.Max(desiredSize - spacing * (count - 1), 0.0);
            if (requestedSize == 0)
                return;

            var tempDefinitions = new Def[count];
            int end = start + count;
            var autoDefinitionsCount = 0;
            double rangeMinSize = 0;
            double rangePreferredSize = 0;
            double rangeMaxSize = 0;
            double maxMaxSize = 0;

            for (var i = start; i < end; i++)
            {
                double minSize = definitions[i].MinSize;
                double preferredSize = definitions[i].PreferredSize;
                double maxSize = Math.Max(definitions[i].UserMaxSize, minSize);

                rangeMinSize += minSize;
                rangePreferredSize += preferredSize;
                rangeMaxSize += maxSize;
                definitions[i].SizeCache = maxSize;
                if (maxMaxSize < maxSize)
                    maxMaxSize = maxSize;
                if (definitions[i].IsAutoUser)
                    autoDefinitionsCount++;
                tempDefinitions[i - start] = definitions[i];
            }

            if (requestedSize > rangeMinSize)
            {
                if (requestedSize <= rangePreferredSize)
                {
                    double sizeToDistribute;
                    int i;
                    Array.Sort(tempDefinitions, 0, count, Comparer<Def>.Create(SpanPreferredOrder));
                    for (i = 0, sizeToDistribute = requestedSize; i < autoDefinitionsCount; i++)
                        sizeToDistribute -= tempDefinitions[i].MinSize;

                    for (; i < count; i++)
                    {
                        var def = tempDefinitions[i];
                        double newMinSize = Math.Min(sizeToDistribute / (count - i), def.PreferredSize);
                        if (newMinSize > def.MinSize)
                            def.UpdateMinSize(newMinSize);
                        sizeToDistribute -= newMinSize;
                    }
                }
                else if (requestedSize <= rangeMaxSize)
                {
                    double sizeToDistribute;
                    int i;
                    Array.Sort(tempDefinitions, 0, count, Comparer<Def>.Create(SpanMaxOrder));
                    for (i = 0, sizeToDistribute = requestedSize - rangePreferredSize; i < count - autoDefinitionsCount; i++)
                    {
                        var def = tempDefinitions[i];
                        double preferredSize = def.PreferredSize;
                        double newMinSize = preferredSize + sizeToDistribute / (count - autoDefinitionsCount - i);
                        def.UpdateMinSize(Math.Min(newMinSize, def.SizeCache));
                        sizeToDistribute -= def.MinSize - preferredSize;
                    }

                    for (; i < count; i++)
                    {
                        var def = tempDefinitions[i];
                        double preferredSize = def.MinSize;
                        double newMinSize = preferredSize + sizeToDistribute / (count - i);
                        def.UpdateMinSize(Math.Min(newMinSize, def.SizeCache));
                        sizeToDistribute -= def.MinSize - preferredSize;
                    }
                }
                else
                {
                    double equalSize = requestedSize / count;
                    if (equalSize < maxMaxSize && !AreClose(equalSize, maxMaxSize))
                    {
                        double totalRemainingSize = maxMaxSize * count - rangeMaxSize;
                        double sizeToDistribute = requestedSize - rangeMaxSize;
                        for (var i = 0; i < count; i++)
                        {
                            var def = tempDefinitions[i];
                            double deltaSize = (maxMaxSize - def.SizeCache) * sizeToDistribute / totalRemainingSize;
                            def.UpdateMinSize(def.SizeCache + deltaSize);
                        }
                    }
                    else
                    {
                        for (var i = 0; i < count; i++)
                            tempDefinitions[i].UpdateMinSize(equalSize);
                    }
                }
            }
        }

        private static bool AreClose(double a, double b) => Math.Abs(a - b) < 1e-6;

        private static int SpanPreferredOrder(Def x, Def y)
        {
            if (x.IsAutoUser)
                return y.IsAutoUser ? x.MinSize.CompareTo(y.MinSize) : -1;
            return y.IsAutoUser ? 1 : x.PreferredSize.CompareTo(y.PreferredSize);
        }

        private static int SpanMaxOrder(Def x, Def y)
        {
            if (x.IsAutoUser)
                return y.IsAutoUser ? x.SizeCache.CompareTo(y.SizeCache) : 1;
            return y.IsAutoUser ? -1 : x.SizeCache.CompareTo(y.SizeCache);
        }
    }

    private static double StarWeight(Def def, double scale) =>
        scale < 0
            ? (double.IsPositiveInfinity(def.UserValue) ? 1.0 : 0.0)
            : def.UserValue * scale;

    private static bool? Choose(double minRatio, double maxRatio, double proportion)
    {
        if (minRatio < proportion)
        {
            if (maxRatio > proportion)
            {
                double minPower = Math.Floor(Math.Log(minRatio, 2.0));
                double maxPower = Math.Floor(Math.Log(maxRatio, 2.0));
                double f = Math.Pow(2.0, Math.Floor((minPower + maxPower) / 2.0));
                if ((proportion / f) * (proportion / f) > (minRatio / f) * (maxRatio / f))
                    return true;
                return false;
            }

            return true;
        }

        if (maxRatio > proportion)
            return false;

        return null;
    }

    private static void ResolveStar(Def[] definitions, double availableSize) =>
        ResolveStarMaxDiscrepancy(definitions, availableSize);

    private static void ResolveStarMaxDiscrepancy(Def[] definitions, double availableSize)
    {
        int defCount = definitions.Length;
        var tempDefinitions = new Def?[2 * defCount];
        int minCount = 0, maxCount = 0;
        double takenSize = 0;
        var totalStarWeight = 0.0;
        var starCount = 0;
        double scale = 1.0;

        double maxStar = 0.0;
        for (var i = 0; i < defCount; i++)
        {
            var def = definitions[i];
            if (def.SizeType == LayoutTimeSizeType.Star)
            {
                ++starCount;
                def.MeasureSize = 1.0;
                if (def.UserValue > maxStar)
                    maxStar = def.UserValue;
            }
        }

        if (double.IsPositiveInfinity(maxStar))
        {
            scale = -1.0;
        }
        else if (starCount > 0)
        {
            double power = Math.Floor(Math.Log(double.MaxValue / maxStar / starCount, 2.0));
            if (power < 0.0)
                scale = Math.Pow(2.0, power - 4.0);
        }

        for (bool runPhase2and3 = true; runPhase2and3;)
        {
            totalStarWeight = 0.0;
            takenSize = 0.0;
            minCount = maxCount = 0;

            for (var i = 0; i < defCount; i++)
            {
                var def = definitions[i];
                switch (def.SizeType)
                {
                    case LayoutTimeSizeType.Auto:
                        takenSize += def.MinSize;
                        break;
                    case LayoutTimeSizeType.Pixel:
                        takenSize += def.MeasureSize;
                        break;
                    case LayoutTimeSizeType.Star:
                        if (def.MeasureSize < 0.0)
                        {
                            takenSize += -def.MeasureSize;
                        }
                        else
                        {
                            double starWeight = StarWeight(def, scale);
                            totalStarWeight += starWeight;
                            if (def.MinSize > 0.0)
                            {
                                tempDefinitions[minCount++] = def;
                                def.MeasureSize = starWeight / def.MinSize;
                            }

                            double effectiveMaxSize = Math.Max(def.MinSize, def.UserMaxSize);
                            if (!double.IsPositiveInfinity(effectiveMaxSize))
                            {
                                tempDefinitions[defCount + maxCount++] = def;
                                def.SizeCache = starWeight / effectiveMaxSize;
                            }
                        }

                        break;
                }
            }

            int minCountPhase2 = minCount, maxCountPhase2 = maxCount;
            double takenStarWeight = 0.0;
            double remainingAvailableSize = availableSize - takenSize;
            double remainingStarWeight = totalStarWeight - takenStarWeight;
            Array.Sort(tempDefinitions, 0, minCount, Comparer<Def?>.Create((x, y) => y!.MeasureSize.CompareTo(x!.MeasureSize)));
            Array.Sort(tempDefinitions, defCount, maxCount, Comparer<Def?>.Create((x, y) => x!.SizeCache.CompareTo(y!.SizeCache)));

            while (minCount + maxCount > 0 && remainingAvailableSize > 0.0)
            {
                const double starFactor = 1.0 / 256.0;
                if (remainingStarWeight < totalStarWeight * starFactor)
                {
                    takenStarWeight = 0.0;
                    totalStarWeight = 0.0;
                    for (var i = 0; i < defCount; i++)
                    {
                        var def = definitions[i];
                        if (def.SizeType == LayoutTimeSizeType.Star && def.MeasureSize > 0.0)
                            totalStarWeight += StarWeight(def, scale);
                    }

                    remainingStarWeight = totalStarWeight - takenStarWeight;
                }

                double minRatio = minCount > 0 ? tempDefinitions[minCount - 1]!.MeasureSize : double.PositiveInfinity;
                double maxRatio = maxCount > 0 ? tempDefinitions[defCount + maxCount - 1]!.SizeCache : -1.0;
                double proportion = remainingStarWeight / remainingAvailableSize;
                bool? chooseMin = Choose(minRatio, maxRatio, proportion);
                if (!chooseMin.HasValue)
                    break;

                Def resolvedDef;
                double resolvedSize;
                if (chooseMin == true)
                {
                    resolvedDef = tempDefinitions[minCount - 1]!;
                    resolvedSize = resolvedDef.MinSize;
                    --minCount;
                }
                else
                {
                    resolvedDef = tempDefinitions[defCount + maxCount - 1]!;
                    resolvedSize = Math.Max(resolvedDef.MinSize, resolvedDef.UserMaxSize);
                    --maxCount;
                }

                takenSize += resolvedSize;
                resolvedDef.MeasureSize = -resolvedSize;
                takenStarWeight += StarWeight(resolvedDef, scale);
                --starCount;

                remainingAvailableSize = availableSize - takenSize;
                remainingStarWeight = totalStarWeight - takenStarWeight;

                while (minCount > 0 && tempDefinitions[minCount - 1]!.MeasureSize < 0.0)
                {
                    --minCount;
                    tempDefinitions[minCount] = null;
                }

                while (maxCount > 0 && tempDefinitions[defCount + maxCount - 1]!.MeasureSize < 0.0)
                {
                    --maxCount;
                    tempDefinitions[defCount + maxCount] = null;
                }
            }

            runPhase2and3 = false;
            if (starCount == 0 && takenSize < availableSize)
            {
                for (int i = minCount; i < minCountPhase2; i++)
                {
                    if (tempDefinitions[i] is { } def)
                    {
                        def.MeasureSize = 1.0;
                        ++starCount;
                        runPhase2and3 = true;
                    }
                }
            }

            if (takenSize > availableSize)
            {
                for (int i = maxCount; i < maxCountPhase2; i++)
                {
                    if (tempDefinitions[defCount + i] is { } def)
                    {
                        def.MeasureSize = 1.0;
                        ++starCount;
                        runPhase2and3 = true;
                    }
                }
            }
        }

        starCount = 0;
        for (var i = 0; i < defCount; i++)
        {
            var def = definitions[i];
            if (def.SizeType == LayoutTimeSizeType.Star)
            {
                if (def.MeasureSize < 0.0)
                {
                    def.MeasureSize = -def.MeasureSize;
                }
                else
                {
                    tempDefinitions[starCount++] = def;
                    def.MeasureSize = StarWeight(def, scale);
                }
            }
        }

        if (starCount > 0)
        {
            Array.Sort(tempDefinitions, 0, starCount, Comparer<Def?>.Create((x, y) => x!.MeasureSize.CompareTo(y!.MeasureSize)));

            totalStarWeight = 0.0;
            for (var i = 0; i < starCount; i++)
            {
                var def = tempDefinitions[i]!;
                totalStarWeight += def.MeasureSize;
                def.SizeCache = totalStarWeight;
            }

            for (int i = starCount - 1; i >= 0; --i)
            {
                var def = tempDefinitions[i]!;
                double resolvedSize = def.MeasureSize > 0.0
                    ? Math.Max(availableSize - takenSize, 0.0) * (def.MeasureSize / def.SizeCache)
                    : 0.0;
                resolvedSize = Math.Min(resolvedSize, def.UserMaxSize);
                resolvedSize = Math.Max(def.MinSize, resolvedSize);
                def.MeasureSize = resolvedSize;
                takenSize += resolvedSize;
            }
        }
    }

    private static void SetFinalSize(Def[] definitions, double finalSize, double spacing)
    {
        int defCount = definitions.Length;
        var definitionIndices = new int[2 * defCount];
        int minCount = 0, maxCount = 0;
        double takenSize = 0.0;
        var totalStarWeight = 0.0;
        var starCount = 0;
        double scale = 1.0;

        double maxStar = 0.0;
        for (var i = 0; i < defCount; i++)
        {
            var def = definitions[i];
            if (def.IsStarUser)
            {
                ++starCount;
                def.MeasureSize = 1.0;
                if (def.UserValue > maxStar)
                    maxStar = def.UserValue;
            }
        }

        if (double.IsPositiveInfinity(maxStar))
        {
            scale = -1.0;
        }
        else if (starCount > 0)
        {
            double power = Math.Floor(Math.Log(double.MaxValue / maxStar / starCount, 2.0));
            if (power < 0.0)
                scale = Math.Pow(2.0, power - 4.0);
        }

        for (bool runPhase2and3 = true; runPhase2and3;)
        {
            totalStarWeight = 0.0;
            takenSize = 0.0;
            minCount = maxCount = 0;

            for (var i = 0; i < defCount; i++)
            {
                var def = definitions[i];
                if (def.IsStarUser)
                {
                    if (def.MeasureSize < 0.0)
                    {
                        takenSize += -def.MeasureSize;
                    }
                    else
                    {
                        double starWeight = StarWeight(def, scale);
                        totalStarWeight += starWeight;

                        if (def.MinSizeForArrange > 0.0)
                        {
                            definitionIndices[minCount++] = i;
                            def.MeasureSize = starWeight / def.MinSizeForArrange;
                        }

                        double effectiveMaxSize = Math.Max(def.MinSizeForArrange, def.UserMaxSize);
                        if (!double.IsPositiveInfinity(effectiveMaxSize))
                        {
                            definitionIndices[defCount + maxCount++] = i;
                            def.SizeCache = starWeight / effectiveMaxSize;
                        }
                    }
                }
                else
                {
                    double userSize = def.UserKind switch
                    {
                        GridTrackKind.Pixel => def.UserValue,
                        GridTrackKind.Auto => def.MinSizeForArrange,
                        _ => 0,
                    };
                    double userMaxSize = def.UserMaxSize;
                    def.SizeCache = Math.Max(def.MinSizeForArrange, Math.Min(userSize, userMaxSize));
                    takenSize += def.SizeCache;
                }
            }

            int minCountPhase2 = minCount, maxCountPhase2 = maxCount;
            double takenStarWeight = 0.0;
            double remainingAvailableSize = finalSize - takenSize;
            double remainingStarWeight = totalStarWeight - takenStarWeight;
            Array.Sort(definitionIndices, 0, minCount, Comparer<int>.Create((x, y) =>
                definitions[y].MeasureSize.CompareTo(definitions[x].MeasureSize)));
            Array.Sort(definitionIndices, defCount, maxCount, Comparer<int>.Create((x, y) =>
                definitions[x].SizeCache.CompareTo(definitions[y].SizeCache)));

            while (minCount + maxCount > 0 && remainingAvailableSize > 0.0)
            {
                const double starFactor = 1.0 / 256.0;
                if (remainingStarWeight < totalStarWeight * starFactor)
                {
                    takenStarWeight = 0.0;
                    totalStarWeight = 0.0;
                    for (var i = 0; i < defCount; i++)
                    {
                        var def = definitions[i];
                        if (def.IsStarUser && def.MeasureSize > 0.0)
                            totalStarWeight += StarWeight(def, scale);
                    }

                    remainingStarWeight = totalStarWeight - takenStarWeight;
                }

                double minRatio = minCount > 0 ? definitions[definitionIndices[minCount - 1]].MeasureSize : double.PositiveInfinity;
                double maxRatio = maxCount > 0 ? definitions[definitionIndices[defCount + maxCount - 1]].SizeCache : -1.0;
                double proportion = remainingStarWeight / remainingAvailableSize;
                bool? chooseMin = Choose(minRatio, maxRatio, proportion);
                if (!chooseMin.HasValue)
                    break;

                int resolvedIndex;
                Def resolvedDef;
                double resolvedSize;
                if (chooseMin == true)
                {
                    resolvedIndex = definitionIndices[minCount - 1];
                    resolvedDef = definitions[resolvedIndex];
                    resolvedSize = resolvedDef.MinSizeForArrange;
                    --minCount;
                }
                else
                {
                    resolvedIndex = definitionIndices[defCount + maxCount - 1];
                    resolvedDef = definitions[resolvedIndex];
                    resolvedSize = Math.Max(resolvedDef.MinSizeForArrange, resolvedDef.UserMaxSize);
                    --maxCount;
                }

                takenSize += resolvedSize;
                resolvedDef.MeasureSize = -resolvedSize;
                takenStarWeight += StarWeight(resolvedDef, scale);
                --starCount;

                remainingAvailableSize = finalSize - takenSize;
                remainingStarWeight = totalStarWeight - takenStarWeight;

                while (minCount > 0 && definitions[definitionIndices[minCount - 1]].MeasureSize < 0.0)
                {
                    --minCount;
                    definitionIndices[minCount] = -1;
                }

                while (maxCount > 0 && definitions[definitionIndices[defCount + maxCount - 1]].MeasureSize < 0.0)
                {
                    --maxCount;
                    definitionIndices[defCount + maxCount] = -1;
                }
            }

            runPhase2and3 = false;
            if (starCount == 0 && takenSize < finalSize)
            {
                for (int i = minCount; i < minCountPhase2; i++)
                {
                    if (definitionIndices[i] >= 0)
                    {
                        definitions[definitionIndices[i]].MeasureSize = 1.0;
                        ++starCount;
                        runPhase2and3 = true;
                    }
                }
            }

            if (takenSize > finalSize)
            {
                for (int i = maxCount; i < maxCountPhase2; i++)
                {
                    if (definitionIndices[defCount + i] >= 0)
                    {
                        definitions[definitionIndices[defCount + i]].MeasureSize = 1.0;
                        ++starCount;
                        runPhase2and3 = true;
                    }
                }
            }
        }

        starCount = 0;
        for (var i = 0; i < defCount; i++)
        {
            var def = definitions[i];
            if (def.IsStarUser)
            {
                if (def.MeasureSize < 0.0)
                {
                    def.SizeCache = -def.MeasureSize;
                }
                else
                {
                    definitionIndices[starCount++] = i;
                    def.MeasureSize = StarWeight(def, scale);
                }
            }
        }

        if (starCount > 0)
        {
            Array.Sort(definitionIndices, 0, starCount, Comparer<int>.Create((x, y) =>
                definitions[x].MeasureSize.CompareTo(definitions[y].MeasureSize)));

            totalStarWeight = 0.0;
            for (var i = 0; i < starCount; i++)
            {
                var def = definitions[definitionIndices[i]];
                totalStarWeight += def.MeasureSize;
                def.SizeCache = totalStarWeight;
            }

            for (int i = starCount - 1; i >= 0; --i)
            {
                var def = definitions[definitionIndices[i]];
                double resolvedSize = def.MeasureSize > 0.0
                    ? Math.Max(finalSize - takenSize, 0.0) * (def.MeasureSize / def.SizeCache)
                    : 0.0;
                resolvedSize = Math.Min(resolvedSize, def.UserMaxSize);
                resolvedSize = Math.Max(def.MinSizeForArrange, resolvedSize);
                takenSize += resolvedSize;
                def.SizeCache = resolvedSize;
            }
        }

        // 布局舍入刻意省略（无舍入层）；最终偏移按累计尺寸+间距计算。
        double offset = 0.0;
        for (var i = 0; i < defCount; i++)
        {
            definitions[i].FinalOffset = offset;
            offset += definitions[i].SizeCache + spacing;
        }
    }

    private static double[] CacheMinSizes(Cell[] cells, int head, bool isRows, Def[] definitions)
    {
        var minSizes = new double[definitions.Length];
        Array.Fill(minSizes, -1.0);
        var i = head;
        do
        {
            if (isRows)
                minSizes[cells[i].RowIndex] = definitions[cells[i].RowIndex].RawMinSize;
            else
                minSizes[cells[i].ColumnIndex] = definitions[cells[i].ColumnIndex].RawMinSize;
            i = cells[i].Next;
        } while (i >= 0);

        return minSizes;
    }

    private static void ApplyCachedMinSizes(double[] minSizes, bool isRows, Def[] definitions)
    {
        for (var i = 0; i < minSizes.Length; i++)
        {
            if (minSizes[i] >= 0)
                definitions[i].SetMinSize(minSizes[i]);
        }
    }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var defsU = ValidateStructure(Columns);
        var defsV = ValidateStructure(Rows);
        var sizeToContentU = double.IsPositiveInfinity(constraints.MaxWidth);
        var sizeToContentV = double.IsPositiveInfinity(constraints.MaxHeight);
        ValidateDefinitionsLayout(defsU, sizeToContentU);
        ValidateDefinitionsLayout(defsV, sizeToContentV);

        var cells = new Cell[measurables.Count];
        var aligns = new (HorizontalAlignment? Horizontal, VerticalAlignment? Vertical)[measurables.Count];
        var hasStarCellsU = false;
        var hasStarCellsV = false;
        var hasGroup3CellsInAutoRows = false;
        var group1 = -1;
        var group2 = -1;
        var group3 = -1;
        var group4 = -1;

        for (var i = measurables.Count - 1; i >= 0; --i)
        {
            aligns[i] = LayoutParentData.AlignOf(measurables[i]);
            var cell = new Cell { Next = -1 };
            if (measurables[i] is Node node && node.Modifiers.Find<GridCellPlacement>() is { } placement)
            {
                cell.ColumnIndex = Math.Min(Math.Max(0, placement.Column), defsU.Length - 1);
                cell.RowIndex = Math.Min(Math.Max(0, placement.Row), defsV.Length - 1);
                cell.ColumnSpan = Math.Min(Math.Max(1, placement.ColumnSpan), defsU.Length - cell.ColumnIndex);
                cell.RowSpan = Math.Min(Math.Max(1, placement.RowSpan), defsV.Length - cell.RowIndex);
            }
            else
            {
                cell.ColumnIndex = 0;
                cell.RowIndex = 0;
                cell.ColumnSpan = 1;
                cell.RowSpan = 1;
            }

            cell.SizeTypeU = GetLengthTypeForRange(defsU, cell.ColumnIndex, cell.ColumnSpan);
            cell.SizeTypeV = GetLengthTypeForRange(defsV, cell.RowIndex, cell.RowSpan);

            hasStarCellsU |= cell.IsStarU;
            hasStarCellsV |= cell.IsStarV;

            if (!cell.IsStarV)
            {
                if (!cell.IsStarU)
                {
                    cell.Next = group1;
                    group1 = i;
                }
                else
                {
                    cell.Next = group3;
                    group3 = i;
                    hasGroup3CellsInAutoRows |= cell.IsAutoV;
                }
            }
            else
            {
                if (cell.IsAutoU && !cell.IsStarU)
                {
                    cell.Next = group2;
                    group2 = i;
                }
                else
                {
                    cell.Next = group4;
                    group4 = i;
                }
            }

            cells[i] = cell;
        }

        var state = new GridMeasureState
        {
            Scope = scope,
            Measurables = measurables,
            DefsU = defsU,
            DefsV = defsV,
            Cells = cells,
            Placeables = new Placeable[measurables.Count],
            DesiredWidths = new double[measurables.Count],
            DesiredHeights = new double[measurables.Count],
            ColumnSpacing = ColumnSpacing,
            RowSpacing = RowSpacing,
        };

        double combinedRowSpacing = RowSpacing * (defsV.Length - 1);
        double combinedColumnSpacing = ColumnSpacing * (defsU.Length - 1);
        var innerWidth = constraints.MaxWidth - combinedColumnSpacing;
        var innerHeight = constraints.MaxHeight - combinedRowSpacing;

        state.MeasureCellsGroup(group1, false, false);

        bool canResolveStarsV = !hasGroup3CellsInAutoRows;
        if (canResolveStarsV)
        {
            if (hasStarCellsV)
                ResolveStar(defsV, innerHeight);
            state.MeasureCellsGroup(group2, false, false);
            if (hasStarCellsU)
                ResolveStar(defsU, innerWidth);
            state.MeasureCellsGroup(group3, false, false);
        }
        else
        {
            bool canResolveStarsU = group2 < 0;
            if (canResolveStarsU)
            {
                if (hasStarCellsU)
                    ResolveStar(defsU, innerWidth);
                state.MeasureCellsGroup(group3, false, false);
                if (hasStarCellsV)
                    ResolveStar(defsV, innerHeight);
            }
            else
            {
                var hasDesiredSizeUChanged = false;
                var cnt = 0;
                double[] group2MinSizes = CacheMinSizes(cells, group2, false, defsU);
                double[] group3MinSizes = CacheMinSizes(cells, group3, true, defsV);

                state.MeasureCellsGroup(group2, false, true);

                do
                {
                    if (hasDesiredSizeUChanged)
                        ApplyCachedMinSizes(group3MinSizes, true, defsV);

                    if (hasStarCellsU)
                        ResolveStar(defsU, innerWidth);
                    state.MeasureCellsGroup(group3, false, false);

                    ApplyCachedMinSizes(group2MinSizes, false, defsU);

                    if (hasStarCellsV)
                        ResolveStar(defsV, innerHeight);
                    state.MeasureCellsGroup(group2, cnt == LayoutLoopMaxCount, false, out hasDesiredSizeUChanged);
                } while (hasDesiredSizeUChanged && ++cnt <= LayoutLoopMaxCount);
            }
        }

        state.MeasureCellsGroup(group4, false, false);

        var desiredWidth = CalculateDesiredSize(defsU) + ColumnSpacing * (defsU.Length - 1);
        var desiredHeight = CalculateDesiredSize(defsV) + RowSpacing * (defsV.Length - 1);
        var size = constraints.Constrain(new Size(desiredWidth, desiredHeight));
        var placeables = state.Placeables;
        var desiredWidths = state.DesiredWidths;
        var desiredHeights = state.DesiredHeights;

        return scope.Layout(size.Width, size.Height, s =>
        {
            SetFinalSize(defsU, s.ParentWidth - combinedColumnSpacing, ColumnSpacing);
            SetFinalSize(defsV, s.ParentHeight - combinedRowSpacing, RowSpacing);

            for (var i = 0; i < cells.Length; i++)
            {
                var cell = cells[i];
                var cellX = defsU[cell.ColumnIndex].FinalOffset;
                var cellY = defsV[cell.RowIndex].FinalOffset;
                var cellW = GetFinalSizeForRange(defsU, cell.ColumnIndex, cell.ColumnSpan, ColumnSpacing);
                var cellH = GetFinalSizeForRange(defsV, cell.RowIndex, cell.RowSpan, RowSpacing);

                var effectiveHorizontal = aligns[i].Horizontal ?? HorizontalAlignment.Stretch;
                var effectiveVertical = aligns[i].Vertical ?? VerticalAlignment.Stretch;
                var arrangedW = effectiveHorizontal == HorizontalAlignment.Stretch ? cellW : desiredWidths[i];
                var arrangedH = effectiveVertical == VerticalAlignment.Stretch ? cellH : desiredHeights[i];
                var x = cellX + ColumnLayout.HorizontalOffset(cellW, arrangedW, effectiveHorizontal);
                var y = cellY + RowLayout.VerticalOffset(cellH, arrangedH, effectiveVertical);
                s.Arrange(placeables[i], x, y, new Size(arrangedW, arrangedH));
            }
        });
    }
}

/// <summary>Flex 主轴方向。</summary>
public enum FlexDirection
{
    Row,
    Column,
}

/// <summary>Flex 子项交叉轴自对齐（align-self）；null 表示跟随容器 AlignItems。</summary>
public enum FlexAlignSelf
{
    Stretch,
    Start,
    Center,
    End,
}

/// <summary>Flex 主轴分布（justify-content）。</summary>
public enum FlexJustifyContent
{
    Start,
    Center,
    End,
    SpaceBetween,
}

/// <summary>
/// 简化 Flex 策略（对齐 MS Reactor Yoga 的常用子集）：量测期取子项期望（basis 可显式覆盖）并按可用主轴断行；
/// 排列期以最终主轴重分自由空间（Grow 增长、Shrink 按 basis 权重收缩钳非负），交叉轴按 AlignItems/AlignSelf 拉伸或对齐。
/// 不含反转方向与子项 margin（用外层 Padding 修饰替代）。
/// </summary>
public sealed class FlexLayout : MeasurePolicy
{
    private readonly record struct FlexChild(int Index, double BasisMain, double DesiredMain, double DesiredCross);

    public FlexLayout(
        FlexDirection direction = FlexDirection.Row,
        bool wrap = false,
        FlexJustifyContent justifyContent = FlexJustifyContent.Start,
        HorizontalAlignment alignItemsHorizontal = HorizontalAlignment.Stretch,
        VerticalAlignment alignItemsVertical = VerticalAlignment.Stretch)
    {
        Direction = direction;
        Wrap = wrap;
        JustifyContent = justifyContent;
        AlignItemsHorizontal = alignItemsHorizontal;
        AlignItemsVertical = alignItemsVertical;
    }

    public FlexDirection Direction { get; set; }
    public bool Wrap { get; set; }
    public FlexJustifyContent JustifyContent { get; set; }
    public HorizontalAlignment AlignItemsHorizontal { get; set; }
    public VerticalAlignment AlignItemsVertical { get; set; }

    private bool IsRow => Direction == FlexDirection.Row;

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var grows = new double[measurables.Count];
        var shrinks = new double[measurables.Count];
        var alignSelfs = new FlexAlignSelf?[measurables.Count];
        var mainAvailable = IsRow ? constraints.MaxWidth : constraints.MaxHeight;

        for (var i = 0; i < measurables.Count; i++)
        {
            placeables[i] = scope.Measure(
                measurables[i],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            if (measurables[i] is Node node && node.Modifiers.Find<FlexItemPlacement>() is { } flex)
            {
                grows[i] = Math.Max(0, flex.Grow);
                shrinks[i] = Math.Max(0, flex.Shrink);
                alignSelfs[i] = flex.AlignSelf;
            }
            else
            {
                shrinks[i] = 1;
            }
        }

        FlexChild ChildOf(int i) => new FlexChild(
            i,
            BasisOf(i),
            IsRow ? placeables[i].Width : placeables[i].Height,
            IsRow ? placeables[i].Height : placeables[i].Width);

        double BasisOf(int i)
        {
            if (measurables[i] is Node node && node.Modifiers.Find<FlexItemPlacement>() is { Basis: { } basis })
                return Math.Max(0, basis);
            return IsRow ? placeables[i].Width : placeables[i].Height;
        }

        // 按可用主轴断行（Wrap 时）；无限主轴单行。
        List<List<FlexChild>> BreakLines(double mainAvailableSize, Func<int, FlexChild> childOf)
        {
            var lines = new List<List<FlexChild>>();
            var current = new List<FlexChild>();
            var usedMain = 0.0;
            for (var i = 0; i < measurables.Count; i++)
            {
                var child = childOf(i);
                if (Wrap && current.Count > 0 && !double.IsInfinity(mainAvailableSize) &&
                    usedMain + child.BasisMain > mainAvailableSize)
                {
                    lines.Add(current);
                    current = new List<FlexChild>();
                    usedMain = 0;
                }

                current.Add(child);
                usedMain += child.BasisMain;
            }

            if (current.Count > 0)
                lines.Add(current);
            return lines;
        }

        var lines = BreakLines(mainAvailable, ChildOf);
        var desiredMain = 0.0;
        var desiredCross = 0.0;
        foreach (var line in lines)
        {
            desiredMain = Math.Max(desiredMain, line.Sum(c => c.BasisMain));
            desiredCross += line.Max(c => c.DesiredCross);
        }

        var desiredSize = IsRow ? new Size(desiredMain, desiredCross) : new Size(desiredCross, desiredMain);
        var size = constraints.Constrain(desiredSize);

        return scope.Layout(size.Width, size.Height, s =>
        {
            var finalMain = IsRow ? s.ParentWidth : s.ParentHeight;
            var finalCross = IsRow ? s.ParentHeight : s.ParentWidth;
            var arrangeLines = BreakLines(finalMain, ChildOf);
            // 单行且不换行时交叉轴占满最终交叉尺寸（CSS flexbox 单行规则）。
            var singleLineStretch = !Wrap && arrangeLines.Count == 1;

            var crossCursor = 0.0;
            foreach (var line in arrangeLines)
            {
                var lineCross = singleLineStretch ? finalCross : line.Max(c => c.DesiredCross);
                var sumBasis = line.Sum(c => c.BasisMain);
                var free = finalMain - sumBasis;
                var arrangedMain = new double[line.Count];
                var totalGrow = 0.0;
                var shrinkWeight = 0.0;
                foreach (var c in line)
                {
                    totalGrow += grows[c.Index];
                    shrinkWeight += shrinks[c.Index] * c.BasisMain;
                }

                for (var k = 0; k < line.Count; k++)
                {
                    var child = line[k];
                    var main = child.BasisMain;
                    if (free > 0 && totalGrow > 0)
                        main += free * grows[child.Index] / totalGrow;
                    else if (free < 0 && shrinkWeight > 0)
                        main += free * (shrinks[child.Index] * child.BasisMain) / shrinkWeight;
                    arrangedMain[k] = Math.Max(0, main);
                }

                var usedMain = arrangedMain.Sum();
                var leftover = Math.Max(0, finalMain - usedMain);
                var startOffset = JustifyContent switch
                {
                    FlexJustifyContent.Center => leftover / 2,
                    FlexJustifyContent.End => leftover,
                    _ => 0,
                };
                var gap = JustifyContent == FlexJustifyContent.SpaceBetween && line.Count > 1
                    ? leftover / (line.Count - 1)
                    : 0;

                var mainCursor = startOffset;
                for (var k = 0; k < line.Count; k++)
                {
                    var child = line[k];
                    var alignSelf = alignSelfs[child.Index];
                    var crossStretch = alignSelf switch
                    {
                        FlexAlignSelf.Stretch => true,
                        FlexAlignSelf.Start or FlexAlignSelf.Center or FlexAlignSelf.End => false,
                        _ => IsRow
                            ? AlignItemsVertical == VerticalAlignment.Stretch
                            : AlignItemsHorizontal == HorizontalAlignment.Stretch,
                    };
                    var arrangedCross = crossStretch ? lineCross : child.DesiredCross;
                    var crossOffset = alignSelf switch
                    {
                        FlexAlignSelf.Center => (lineCross - arrangedCross) / 2,
                        FlexAlignSelf.End => lineCross - arrangedCross,
                        FlexAlignSelf.Start or FlexAlignSelf.Stretch => 0,
                        _ => IsRow
                            ? AlignItemsVertical switch
                            {
                                VerticalAlignment.Center => (lineCross - arrangedCross) / 2,
                                VerticalAlignment.Bottom or VerticalAlignment.End => lineCross - arrangedCross,
                                _ => 0,
                            }
                            : AlignItemsHorizontal switch
                            {
                                HorizontalAlignment.Center => (lineCross - arrangedCross) / 2,
                                HorizontalAlignment.Right or HorizontalAlignment.End => lineCross - arrangedCross,
                                _ => 0,
                            },
                    };

                    if (IsRow)
                    {
                        s.Arrange(placeables[child.Index], mainCursor, crossCursor + crossOffset,
                            new Size(arrangedMain[k], arrangedCross));
                    }
                    else
                    {
                        s.Arrange(placeables[child.Index], crossCursor + crossOffset, mainCursor,
                            new Size(arrangedCross, arrangedMain[k]));
                    }

                    mainCursor += arrangedMain[k] + gap;
                }

                crossCursor += lineCross;
            }
        });
    }
}

/// <summary>
/// 绝对定位策略（WinUI Canvas 语义）：子项位置经 <see cref="CanvasPlacement"/> 修饰器附加
/// （Left/Top/Right/Bottom 按需，缺省按 0）；期望尺寸只由 Left/Top 侧子项贡献（同 WinUI Canvas）。
/// </summary>
public sealed class CanvasLayout : MeasurePolicy
{
    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var placements = new CanvasPlacement?[measurables.Count];
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
            var placeable = scope.Measure(
                measurables[i],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            placeables[i] = placeable;
            var placement = measurables[i] is Node node
                ? node.Modifiers.Find<CanvasPlacement>()
                : null;
            placements[i] = placement;
            if (placement?.Left is { } left)
                width = Math.Max(width, left + placeable.Width);
            if (placement?.Top is { } top)
                height = Math.Max(height, top + placeable.Height);
        }

        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            for (var i = 0; i < placeables.Length; i++)
            {
                var placeable = placeables[i];
                var placement = placements[i];
                var x = placement?.Left ?? (placement?.Right is { } right
                    ? s.ParentWidth - right - placeable.Width
                    : 0);
                var y = placement?.Top ?? (placement?.Bottom is { } bottom
                    ? s.ParentHeight - bottom - placeable.Height
                    : 0);
                s.Arrange(placeable, x, y, placeable.MeasuredSize);
            }
        });
    }
}
