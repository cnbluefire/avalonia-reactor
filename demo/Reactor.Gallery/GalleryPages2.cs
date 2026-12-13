using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>Gallery 页面后半：对话框与浮层、布局与媒体、菜单、导航、状态。</summary>
public static partial class GalleryPages
{

    static Element GridCellBox(string label, int row, int column)
    {
        var theme = ThemeAmbient.Peek;
        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new GridCellElement(row, column))
                .Then(new BackgroundElement(theme.SubtleFillColorSecondary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = new Element[] { Txt(label) },
        };
    }

    static Element FlexCellBox(string label, double grow)
    {
        var theme = ThemeAmbient.Peek;
        return new Container
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = Modifier.Empty
                .Then(new FlexItemElement(grow: grow))
                .Then(new BackgroundElement(theme.SubtleFillColorSecondary))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1)),
            Children = new Element[] { Txt(label) },
        };
    }




}
