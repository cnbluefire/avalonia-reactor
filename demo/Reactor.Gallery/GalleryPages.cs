using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Gallery;

/// <summary>Gallery 页面（函数组件）：每页一类控件的交互样例 + 代码片段。</summary>
public static partial class GalleryPages
{
    static Element Txt(string value, double size = 13, Color? color = null, bool bold = false) =>
        new Text
        {
            Value = value,
            Style = TextStyle.Default with
            {
                FontSize = size,
                Weight = bold ? FontWeight.SemiBold : FontWeight.Normal,
                Color = color ?? ThemeAmbient.Peek.TextFillColorPrimary,
            },
        };

    static Element Muted(string value) =>
        Txt(value, 12, ThemeAmbient.Peek.TextFillColorSecondary);

    [Composable]
    public static Element Section_Render(
        RenderContext ctx, string? title, string? description, string code, Element content)
    {
        var theme = ThemeAmbient.Peek;
        var children = new List<Element>();
        if (!string.IsNullOrEmpty(title))
            children.Add(Txt(title, 15, bold: true));

        // 样例盒（对照 reactor Gallery）：边框 + 圆角 + 内边距的活样例区。
        children.Add(new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new ClipElement(radius: CornerRadius.All(8)))
                .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                .Then(new PaddingElement(new Thickness(24, 24, 24, 24))),
            Children = new Element[] { content },
        });
        if (!string.IsNullOrEmpty(description))
            children.Add(Muted(description));
        children.Add(new GalleryPages.CodeBlock(code));

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 8,
            Children = children,
        };
    }

    /// <summary>源码折叠块（对照 reactor Gallery 的 Source code 区）：标题行 + Copy + 展开行号代码。</summary>
    [Composable]
    public static Element CodeBlock_Render(RenderContext ctx, string code)
    {
        var (expanded, setExpanded) = ctx.UseState(true);
        var scroll = ctx.UseMemo(() => new ScrollState());
        var theme = ThemeAmbient.Current;
        var lines = code.Split('\n');

        var rows = new List<Element>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var lineNo = i + 1;
            var line = lines[i];
            rows.Add(new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 12,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Modifier = Modifier.Empty.Then(new SizeElement(28, null)),
                        Children = new Element[] { Muted(lineNo.ToString()) },
                    },
                    new Text
                    {
                        Value = line.Length == 0 ? " " : line,
                        Style = TextStyle.Default with
                        {
                            FontFamily = "Consolas",
                            FontSize = 12,
                            Color = theme.TextFillColorPrimary,
                        },
                    },
                },
            });
        }

        var children = new List<Element>
        {
            new Container
            {
                Layout = LayoutKind.Row,
                VerticalAlignment = VerticalAlignment.Center,
                Children = new Element[]
                {
                    Txt("Source code", 13, bold: true),
                    new Container { Layout = LayoutKind.Box, HorizontalAlignment = HorizontalAlignment.Stretch },
                    ctx.Button(ButtonVariant.Text, () => ctx.TrySetClipboardText(code), true, false, Txt("Copy", 12)),
                    ctx.IconButton(() => setExpanded(!expanded), true,
                        children: new Element[]
                        {
                            new Controls.Icon(expanded ? IconImages.ChevronDown8 : IconImages.ChevronRight8,
                                8, theme.TextFillColorSecondary, true),
                        }),
                },
            },
        };
        if (expanded)
        {
            children.Add(new Container
            {
                Layout = LayoutKind.Box,
                Modifier = Modifier.Empty
                    .Then(new ClipElement(radius: CornerRadius.All(4)))
                    .Then(new BorderElement(theme.CardStrokeColorDefault, 1))
                    .Then(new PaddingElement(new Thickness(12, 8, 12, 8))),
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = scroll,
                        Orientation = ScrollOrientation.Horizontal,
                        Children = new Element[]
                        {
                            new Container { Layout = LayoutKind.Column, Spacing = 2, Children = rows },
                        },
                    },
                },
            });
        }

        return new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 6,
            Children = children,
        };
    }

    static Element DemoRow(params Element[] children) =>
        new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = children,
        };


    static Element LazyRow(string text) =>
        new Container
        {
            Layout = LayoutKind.Box,
            Children = new Element[] { Txt(text) },
        }.Padding(8);


}
