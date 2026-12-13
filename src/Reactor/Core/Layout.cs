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

/// <summary>纵向排列。Compose Column 的简化版：间距 + 水平对齐；权重后续再加。</summary>
public sealed class ColumnLayout : MeasurePolicy
{
    public ColumnLayout(double spacing = 0)
    {
        Spacing = spacing;
    }

    public double Spacing { get; set; }

    public HorizontalAlignment HorizontalAlignment { get; set; } = HorizontalAlignment.Left;

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
            var placeable = scope.Measure(
                measurables[i],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
            placeables[i] = placeable;
            width = Math.Max(width, placeable.Width);
            height += placeable.Height;
            if (i > 0)
                height += Spacing;
        }

        // 期望尺寸 = 子项期望汇总（最宽子项宽 × 累计高），由约束钳制（含 MinWidth）；
        // 拉伸在排列时按最终宽给槽（WinUI 契约：量测不重测子项，排列定宽）。
        var size = constraints.Constrain(new Size(width, height));

        // 纵向拉伸分配（与 RowLayout 横向对偶）：策略为 BoxLayout 纵向拉伸的子项
        // 平分量测期望之外的剩余高——否则拉伸子项（如窗格滚动区）按内容高排列，
        // 其后页脚等兄弟被顶在中途、底部留白（NavView 窗格底部空挡根因）。
        var isStretchChild = new bool[placeables.Length];
        var stretchCount = 0;
        for (var i = 0; i < placeables.Length; i++)
        {
            isStretchChild[i] = placeables[i] is Node { MeasurePolicy: BoxLayout { VerticalAlignment: VerticalAlignment.Stretch } };
            if (isStretchChild[i])
                stretchCount++;
        }

        return scope.Layout(size.Width, size.Height, s =>
        {
            var leftover = s.ParentHeight - height;
            var extraPerStretch = stretchCount > 0 && leftover > 0 ? leftover / stretchCount : 0;
            var y = 0.0;
            for (var i = 0; i < placeables.Length; i++)
            {
                var placeable = placeables[i];
                var arrangedHeight = placeable.Height + (isStretchChild[i] ? extraPerStretch : 0);
                if (HorizontalAlignment == HorizontalAlignment.Stretch)
                {
                    s.Arrange(placeable, 0, y, new Size(s.ParentWidth, arrangedHeight));
                }
                else
                {
                    var x = HorizontalOffset(s.ParentWidth, placeable.Width, HorizontalAlignment);
                    var arrangedSize = new Size(placeable.Width, arrangedHeight);
                    if (HorizontalAlignment is HorizontalAlignment.Start or HorizontalAlignment.End)
                        s.ArrangeRelative(placeable, x, y, arrangedSize);
                    else
                        s.Arrange(placeable, x, y, arrangedSize);
                }

                y += arrangedHeight;
                if (i < placeables.Length - 1)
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

    public VerticalAlignment VerticalAlignment { get; set; } = VerticalAlignment.Top;

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var width = 0.0;
        var height = 0.0;
        var consumed = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
            // 后继子项量测宽按剩余空间（Compose Row 口径）：逐子项满宽量测会让贪婪子项
            // （Scroll 报满宽）把后续兄弟挤出界、自身排列溢出父槽。
            var remainingWidth = double.IsInfinity(constraints.MaxWidth)
                ? double.PositiveInfinity
                : Math.Max(0, constraints.MaxWidth - consumed);
            var placeable = scope.Measure(
                measurables[i],
                Constraints.Loose(remainingWidth, constraints.MaxHeight));
            placeables[i] = placeable;
            width += placeable.Width;
            height = Math.Max(height, placeable.Height);
            if (i > 0)
                width += Spacing;
            consumed += placeable.Width + (i < measurables.Count - 1 ? Spacing : 0);
        }

        // 期望尺寸 = 子项期望汇总（累计宽 × 最高子项高），约束钳制；
        // 纵向拉伸与弹性间隔（Spacer)在排列时按最终尺寸分配（WinUI 契约）。
        var isStretchChild = new bool[placeables.Length];
        var stretchCount = 0;
        for (var i = 0; i < placeables.Length; i++)
        {
            isStretchChild[i] = placeables[i] is Node { MeasurePolicy: BoxLayout { HorizontalAlignment: HorizontalAlignment.Stretch } };
            if (isStretchChild[i])
                stretchCount++;
        }

        var desiredWidth = width;
        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
        {
            var leftover = s.ParentWidth - desiredWidth;
            var extraPerStretch = stretchCount > 0 && leftover > 0 ? leftover / stretchCount : 0;
            var x = 0.0;
            for (var i = 0; i < placeables.Length; i++)
            {
                var placeable = placeables[i];
                var arrangedWidth = placeable.Width + (isStretchChild[i] ? extraPerStretch : 0);
                var arrangedHeight = VerticalAlignment == VerticalAlignment.Stretch
                    ? s.ParentHeight
                    : placeable.Height;
                var y = VerticalAlignment == VerticalAlignment.Stretch
                    ? 0
                    : VerticalOffset(s.ParentHeight, placeable.Height, VerticalAlignment);
                s.ArrangeRelative(placeable, x, y, new Size(arrangedWidth, arrangedHeight));
                x += arrangedWidth;
                if (i < placeables.Length - 1)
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
    public HorizontalAlignment HorizontalAlignment { get; set; } = HorizontalAlignment.Left;

    public VerticalAlignment VerticalAlignment { get; set; } = VerticalAlignment.Top;

    /// <summary>Compose Box 的 propagateMinConstraints。默认 false。</summary>
    public bool PropagateMinConstraints { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var placeables = new Placeable[measurables.Count];
        var width = 0.0;
        var height = 0.0;

        for (var i = 0; i < measurables.Count; i++)
        {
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
            foreach (var placeable in placeables)
            {
                // 排列定尺寸：Stretch 轴取最终尺寸（WinUI 槽位语义），其余轴按期望尺寸对齐。
                var arrangedWidth = HorizontalAlignment == HorizontalAlignment.Stretch
                    ? s.ParentWidth
                    : placeable.Width;
                var arrangedHeight = VerticalAlignment == VerticalAlignment.Stretch
                    ? s.ParentHeight
                    : placeable.Height;
                var x = ColumnLayout.HorizontalOffset(s.ParentWidth, arrangedWidth, HorizontalAlignment);
                var y = RowLayout.VerticalOffset(s.ParentHeight, arrangedHeight, VerticalAlignment);
                var arrangedSize = new Size(arrangedWidth, arrangedHeight);

                if (HorizontalAlignment is HorizontalAlignment.Start or HorizontalAlignment.End)
                    s.ArrangeRelative(placeable, x, y, arrangedSize);
                else
                    s.Arrange(placeable, x, y, arrangedSize);
            }
        });
    }

}

/// <summary>
/// 内边距策略包装器。它把内层策略的约束减去四边，摆放时把整个内层结果偏移。
/// 这不是 modifier 链里的顺序语义；顺序语义要在后续的 LayoutModifierNode 里做。
/// </summary>
public sealed class Padding : MeasurePolicy
{
    private readonly MeasurePolicy _inner;

    public Padding(Thickness insets, MeasurePolicy? inner = null)
    {
        Insets = insets;
        _inner = inner ?? LeafMeasurePolicy.Instance;
    }

    public Thickness Insets { get; set; }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var contentConstraints = constraints.Deflate(Insets);
        var content = _inner.Measure(scope, measurables, contentConstraints);

        var width = content.Width + Insets.Horizontal;
        var height = content.Height + Insets.Vertical;
        var size = constraints.Constrain(new Size(width, height));

        return scope.Layout(size.Width, size.Height, s =>
            content.ArrangeChildren(
                new Size(
                    Math.Max(0, s.ParentWidth - Insets.Horizontal),
                    Math.Max(0, s.ParentHeight - Insets.Vertical)),
                s.WithOffset(Insets.Left, Insets.Top)));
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

/// <summary>网格单条轨道定义（对齐 WinUI RowDefinition/ColumnDefinition 的 Width/Height 三态）。</summary>
public readonly record struct GridTrack(GridTrackKind Kind, double Value)
{
    public static GridTrack Auto => new(GridTrackKind.Auto, 0);

    public static GridTrack Pixel(double value) => new(GridTrackKind.Pixel, value);

    public static GridTrack Star(double weight = 1) => new(GridTrackKind.Star, weight);
}

/// <summary>
/// 非虚拟网格策略（WinUI Grid 语义）：量测期 Auto 轨道按子项期望尺寸定、Star 在可用空间内按权重分；
/// 排列期以最终尺寸重算 Star 轨道并把子项放进单元格（Stretch 拉满、其余按对齐）。
/// 子项放置数据经 <see cref="GridCellPlacement"/> 修饰器附加；无附加时按行主序自动流。
/// </summary>
public sealed class GridLayout : MeasurePolicy
{
    public GridLayout(
        IReadOnlyList<GridTrack>? rows = null,
        IReadOnlyList<GridTrack>? columns = null,
        double spacing = 0)
    {
        Rows = rows ?? Array.Empty<GridTrack>();
        Columns = columns ?? Array.Empty<GridTrack>();
        Spacing = spacing;
    }

    public IReadOnlyList<GridTrack> Rows { get; }
    public IReadOnlyList<GridTrack> Columns { get; }
    public double Spacing { get; set; }

    private readonly record struct CellPlacement(int Row, int Column, int RowSpan, int ColumnSpan, HorizontalAlignment H, VerticalAlignment V);

    static CellPlacement ResolvePlacement(Measurable measurable, int index, int columnCount)
    {
        if (measurable is Node node && node.Modifiers.Find<GridCellPlacement>() is { } cell)
        {
            return new CellPlacement(
                Math.Max(0, cell.Row),
                Math.Max(0, cell.Column),
                Math.Max(1, cell.RowSpan),
                Math.Max(1, cell.ColumnSpan),
                cell.HorizontalAlignment,
                cell.VerticalAlignment);
        }

        var cols = Math.Max(1, columnCount);
        return new CellPlacement(index / cols, index % cols, 1, 1, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
    }

    static double[] ComputeTracks(
        IReadOnlyList<GridTrack> tracks,
        IReadOnlyList<double> desiredPerTrack,
        double available,
        double spacing)
    {
        var sizes = new double[tracks.Count];
        var used = spacing * Math.Max(0, tracks.Count - 1);
        var starWeight = 0.0;
        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            switch (track.Kind)
            {
                case GridTrackKind.Pixel:
                    sizes[i] = track.Value;
                    used += track.Value;
                    break;
                case GridTrackKind.Auto:
                    sizes[i] = desiredPerTrack[i];
                    used += sizes[i];
                    break;
                default:
                    starWeight += track.Value;
                    break;
            }
        }

        var starAvailable = double.IsInfinity(available)
            ? (double?)null
            : Math.Max(0, available - used);
        for (var i = 0; i < tracks.Count; i++)
        {
            if (tracks[i].Kind != GridTrackKind.Star)
                continue;
            sizes[i] = starAvailable is { } remaining && starWeight > 0
                ? remaining * tracks[i].Value / starWeight
                : desiredPerTrack[i];
        }

        return sizes;
    }

    static double[] TrackOffsets(IReadOnlyList<double> sizes, double spacing)
    {
        var offsets = new double[sizes.Count];
        var cursor = 0.0;
        for (var i = 0; i < sizes.Count; i++)
        {
            offsets[i] = cursor;
            cursor += sizes[i] + (i < sizes.Count - 1 ? spacing : 0);
        }

        return offsets;
    }

    public override MeasureResult Measure(
        MeasureScope scope,
        IReadOnlyList<Measurable> measurables,
        Constraints constraints)
    {
        var columnCount = Columns.Count > 0 ? Columns.Count : 1;
        var placements = new CellPlacement[measurables.Count];
        var placeables = new Placeable[measurables.Count];
        var rowCount = Rows.Count;
        var colCount = Columns.Count;

        for (var i = 0; i < measurables.Count; i++)
        {
            placements[i] = ResolvePlacement(measurables[i], i, columnCount);
            var p = placements[i];
            rowCount = Math.Max(rowCount, p.Row + p.RowSpan);
            colCount = Math.Max(colCount, p.Column + p.ColumnSpan);
            placeables[i] = scope.Measure(
                measurables[i],
                Constraints.Loose(constraints.MaxWidth, constraints.MaxHeight));
        }

        var rows = new GridTrack[rowCount];
        var cols = new GridTrack[colCount];
        for (var i = 0; i < rowCount; i++)
            rows[i] = i < Rows.Count ? Rows[i] : GridTrack.Auto;
        for (var i = 0; i < colCount; i++)
            cols[i] = i < Columns.Count ? Columns[i] : GridTrack.Auto;

        double[] DesiredPerTrack(bool rowsAxis)
        {
            var desired = new double[rowsAxis ? rowCount : colCount];
            for (var i = 0; i < measurables.Count; i++)
            {
                var p = placements[i];
                var start = rowsAxis ? p.Row : p.Column;
                var span = rowsAxis ? p.RowSpan : p.ColumnSpan;
                var contribution = (rowsAxis ? placeables[i].Height : placeables[i].Width) / Math.Max(1, span);
                for (var t = start; t < start + span && t < desired.Length; t++)
                    desired[t] = Math.Max(desired[t], contribution);
            }

            return desired;
        }

        var rowSizes = ComputeTracks(rows, DesiredPerTrack(true), constraints.MaxHeight, Spacing);
        var colSizes = ComputeTracks(cols, DesiredPerTrack(false), constraints.MaxWidth, Spacing);

        // 第二趟按格约束复量（WinUI Grid 语义）：子项须在其最终格宽/高下量测，
        // 否则整宽松约束量出的自然尺寸（换行文本单行宽）会在排列时溢出格外被裁。
        // 无界轴保持无限（Star 在无界轴按期望尺寸，回绕高度由复量结果再定 Auto/Star 行高）。
        for (var i = 0; i < measurables.Count; i++)
        {
            var p = placements[i];
            var cellW = 0.0;
            for (var c = p.Column; c < p.Column + p.ColumnSpan && c < colSizes.Length; c++)
                cellW += colSizes[c] + (c > p.Column ? Spacing : 0);
            var cellH = 0.0;
            for (var r = p.Row; r < p.Row + p.RowSpan && r < rowSizes.Length; r++)
                cellH += rowSizes[r] + (r > p.Row ? Spacing : 0);
            placeables[i] = scope.Measure(
                measurables[i],
                Constraints.Loose(
                    double.IsInfinity(constraints.MaxWidth) ? double.PositiveInfinity : cellW,
                    double.IsInfinity(constraints.MaxHeight) ? double.PositiveInfinity : cellH));
        }

        rowSizes = ComputeTracks(rows, DesiredPerTrack(true), constraints.MaxHeight, Spacing);
        colSizes = ComputeTracks(cols, DesiredPerTrack(false), constraints.MaxWidth, Spacing);
        var desiredWidth = colSizes.Sum() + Spacing * Math.Max(0, colCount - 1);
        var desiredHeight = rowSizes.Sum() + Spacing * Math.Max(0, rowCount - 1);
        var size = constraints.Constrain(new Size(desiredWidth, desiredHeight));

        return scope.Layout(size.Width, size.Height, s =>
        {
            var finalRows = ComputeTracks(rows, DesiredPerTrack(true), s.ParentHeight, Spacing);
            var finalCols = ComputeTracks(cols, DesiredPerTrack(false), s.ParentWidth, Spacing);
            var rowOffsets = TrackOffsets(finalRows, Spacing);
            var colOffsets = TrackOffsets(finalCols, Spacing);

            for (var i = 0; i < placeables.Length; i++)
            {
                var p = placements[i];
                var cellX = p.Column < colOffsets.Length ? colOffsets[p.Column] : 0;
                var cellY = p.Row < rowOffsets.Length ? rowOffsets[p.Row] : 0;
                var cellW = 0.0;
                for (var c = p.Column; c < p.Column + p.ColumnSpan && c < finalCols.Length; c++)
                    cellW += finalCols[c] + (c > p.Column ? Spacing : 0);
                var cellH = 0.0;
                for (var r = p.Row; r < p.Row + p.RowSpan && r < finalRows.Length; r++)
                    cellH += finalRows[r] + (r > p.Row ? Spacing : 0);

                var arrangedW = p.H == HorizontalAlignment.Stretch ? cellW : placeables[i].Width;
                var arrangedH = p.V == VerticalAlignment.Stretch ? cellH : placeables[i].Height;
                var x = cellX + ColumnLayout.HorizontalOffset(cellW, arrangedW, p.H);
                var y = cellY + RowLayout.VerticalOffset(cellH, arrangedH, p.V);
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
