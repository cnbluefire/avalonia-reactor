using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>均匀网格（函数组件，对应 WinUI <c>UniformGrid</c>）：等分行列的网格容器（GridLayout 等分轨道组装）。</summary>
public static partial class Controls
{
    [Composable]
    public static Element UniformGrid_Render(
        RenderContext ctx, IReadOnlyList<Element> children,
        int columns = 0, int rows = 0, double spacing = 0,
        double? width = null, double? height = null)
    {
        _ = ctx;
        var count = children.Count;
        var cols = columns > 0 ? columns
            : count > 0 ? (int)Math.Ceiling(Math.Sqrt(count))
            : 1;
        var rowCount = rows > 0 ? rows
            : count > 0 ? (int)Math.Ceiling(count / (double)cols)
            : 1;

        var colTracks = new GridTrack[cols];
        for (var c = 0; c < cols; c++)
            colTracks[c] = GridTrack.Star(1);
        var rowTracks = new GridTrack[rowCount];
        for (var r = 0; r < rowCount; r++)
            rowTracks[r] = GridTrack.Star(1);

        var cells = new List<Element>(count);
        for (var i = 0; i < count; i++)
        {
            var row = i / cols;
            var col = i % cols;
            cells.Add(new Container
            {
                Layout = LayoutKind.Box,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Modifier = new GridCellElement(row: row, column: col),
                Children = new Element[] { children[i] },
            });
        }

        Modifier modifier = Modifier.Empty;
        if (width is not null || height is not null)
            modifier = modifier.Then(new SizeElement(width, height));

        return new Container
        {
            Layout = LayoutKind.Grid,
            GridColumns = colTracks,
            GridRows = rowTracks,
            Spacing = spacing,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Modifier = modifier,
            Children = cells,
        };
    }
}
