using System;
using Reactor.Core;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>页面切换回归：同身份槽换生成型页面类型后，旧页控件在切回时须完整重挂（Gallery 实机切页后控件消失）。</summary>
public sealed class PageSwitchReproTests
{
    static TextNode? FindText(Node root, string value)
    {
        if (root is TextNode text && text.Text == value)
            return text;

        foreach (var child in root.Children)
        {
            var found = FindText(child, value);
            if (found is not null)
                return found;
        }

        return null;
    }

    static void Layout(Node root)
    {
        root.Measure(Constraints.Loose(600, 600), new MeasureContext());
        root.Place(Point.Zero, new PlacementContext());
    }

    [Fact]
    public void Switch_Back_Restores_First_Page_Controls()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new SwitchHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        Assert.NotNull(FindText(root, "点我按钮"));

        SwitchHost.SetPage!(true);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "乙页内容"));
        Assert.Null(FindText(root, "点我按钮"));

        SwitchHost.SetPage!(false);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "点我按钮"));
        Assert.Null(FindText(root, "乙页内容"));

        SwitchHost.SetPage!(true);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "乙页按钮"));

        SwitchHost.SetPage!(false);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "点我按钮"));
    }

    [Fact]
    public void Switch_Back_Restores_Toggle_And_Repeat_Buttons()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new SwitchHost2(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);
        Assert.NotNull(FindText(root, "连发按钮"));

        SwitchHost2.SetPage!(true);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "分隔下"));

        SwitchHost2.SetPage!(false);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "开关按钮"));
        Assert.NotNull(FindText(root, "连发按钮"));

        var toggle = Assert.IsType<TextNode>(FindText(root, "开关按钮"));
        // ToggleButton 不得被拉满整行（RepeatButton 在场时行内分享宽度）。
        Assert.True(toggle.Parent!.ArrangedSize.Width < 400,
            $"toggle parent width={toggle.Parent!.ArrangedSize.Width}");
    }

    private sealed record SwitchHost2 : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<bool>? SetPage;

        public override Element? Render(RenderContext ctx)
        {
            var (pageB, setPageB) = ctx.UseState(false);
            SetPage = setPageB;
            return new Container
            {
                Layout = LayoutKind.Box,
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = new ScrollState(),
                        Children = new Element[]
                        {
                            pageB ? new PageB2() : new PageA2(),
                        },
                    },
                },
            };
        }
    }

    private sealed record PageA2 : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new Text { Value = "甲页" },
                    new Container
                    {
                        Layout = LayoutKind.Row,
                        Children = new Element[]
                        {
                            ctx.ToggleButton(false, _ => { }, children: new Element[]
                            {
                                new Text { Value = "开关按钮" },
                            }),
                            ctx.RepeatButton(() => { }, children: new Element[]
                            {
                                new Text { Value = "连发按钮" },
                            }),
                        },
                    },
                },
            };
    }

    private sealed record PageB2 : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new Text { Value = "乙页" },
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Children = new Element[]
                        {
                            new Text { Value = "分隔上" },
                            ctx.Divider(),
                            new Text { Value = "分隔下" },
                        },
                    },
                },
            };
    }

    [Fact]
    public void Switch_With_Focused_RepeatButton_Restores_After_Structural_Page()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new SwitchHost3(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);

        var owner = new FocusOwner(root);
        var repeatLabel = FindText(root, "连发按钮")!;
        var focusable = FindFocusableUp(repeatLabel);
        Assert.NotNull(focusable);
        Assert.True(focusable!.RequestFocus());

        SwitchHost3.SetPage!(true);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "分隔下"));

        SwitchHost3.SetPage!(false);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "开关按钮"));
        Assert.NotNull(FindText(root, "连发按钮"));

        var toggle = FindText(root, "开关按钮")!;
        Assert.True(toggle.Parent!.ArrangedSize.Width < 400,
            $"toggle parent width={toggle.Parent!.ArrangedSize.Width}");
    }

    static Focusable? FindFocusableUp(Node node)
    {
        for (Node? current = node; current is not null; current = current.Parent)
        {
            if (current.Modifiers.Find<Focusable>() is { } focusable)
                return focusable;
        }

        return null;
    }

    private sealed record SwitchHost3 : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<bool>? SetPage;

        public override Element? Render(RenderContext ctx)
        {
            var (pageB, setPageB) = ctx.UseState(false);
            SetPage = setPageB;
            return new Container
            {
                Layout = LayoutKind.Box,
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = new ScrollState(),
                        Children = new Element[]
                        {
                            pageB ? new PageB3() : new PageA3(),
                        },
                    },
                },
            };
        }
    }

    private sealed record PageA3 : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new Text { Value = "甲页" },
                    new SectionHost("开关组",
                        new Container
                        {
                            Layout = LayoutKind.Row,
                            Children = new Element[]
                            {
                                ctx.ToggleButton(false, _ => { }, children: new Element[]
                                {
                                    new Text { Value = "开关按钮" },
                                }),
                                ctx.RepeatButton(() => { }, children: new Element[]
                                {
                                    new Text { Value = "连发按钮" },
                                }),
                            },
                        }),
                },
            };
    }

    private sealed record PageB3 : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new Text { Value = "乙页" },
                    new SectionHost("分隔组",
                        new Container
                        {
                            Layout = LayoutKind.Column,
                            Children = new Element[]
                            {
                                new Text { Value = "分隔上" },
                                ctx.Divider(),
                                new Text { Value = "分隔下" },
                            },
                        }),
                },
            };
    }

    /// <summary>脏帧重组回归：嵌套子帧先变脏（自身状态写）、同一趟内祖先切页使该槽位被结构元素复用时，
    /// 旧子帧不得再往已被顶替的包装节点里渲染（ComposeDirtyFrames 快照里的过期记录须跳过）。</summary>
    [Fact]
    public void Dirty_Child_Frame_DoesNot_Render_Into_Repurposed_Structural_Slot()
    {
        var scheduler = new ManualRecomposerScheduler();
        using var engine = new ComponentEngine(new DirtySwitchHost(), new FixedTextShaper(), scheduler: scheduler);
        engine.Mount();
        var root = engine.Root!;
        Layout(root);
        Assert.NotNull(FindText(root, "子控件0"));

        // 子帧先变脏（自身状态推进），再同趟切页（祖先先渲染、槽位被结构元素接管）。
        DirtyChild.SetCount!(1);
        DirtySwitchHost.SetPage!(true);
        scheduler.RunFrame();
        Layout(root);

        // 结构页完好：只应有分隔文本，旧子控件内容不得被写回该槽。
        Assert.NotNull(FindText(root, "分隔下"));
        Assert.Null(FindText(root, "子控件1"));

        // 切回后子控件以初始状态完整恢复（旧槽位状态不残留串扰）。
        DirtySwitchHost.SetPage!(false);
        scheduler.RunFrame();
        Layout(root);
        Assert.NotNull(FindText(root, "子控件0"));
        Assert.Null(FindText(root, "子控件1"));
    }

    private sealed record DirtySwitchHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<bool>? SetPage;

        public override Element? Render(RenderContext ctx)
        {
            var (pageB, setPageB) = ctx.UseState(false);
            SetPage = setPageB;
            return new Container
            {
                Layout = LayoutKind.Box,
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = new ScrollState(),
                        Children = new Element[]
                        {
                            pageB ? new DirtyPageB() : new DirtyPageA(),
                        },
                    },
                },
            };
        }
    }

    private sealed record DirtyPageA : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new Text { Value = "甲页" },
                    new DirtyChild(),
                },
            };
    }

    private sealed record DirtyPageB : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new Text { Value = "乙页" },
                    new Container
                    {
                        Layout = LayoutKind.Column,
                        Children = new Element[]
                        {
                            new Text { Value = "分隔上" },
                            ctx.Divider(),
                            new Text { Value = "分隔下" },
                        },
                    },
                },
            };
    }

    private sealed record DirtyChild : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<int>? SetCount;

        public override Element? Render(RenderContext ctx)
        {
            var (count, setCount) = ctx.UseState(0);
            SetCount = setCount;
            return new Text { Value = $"子控件{count}" };
        }
    }

    private sealed record SwitchHost : Element, IComposableElement, IHasDelegatesElement
    {
        public static Action<bool>? SetPage;

        public override Element? Render(RenderContext ctx)
        {
            var (pageB, setPageB) = ctx.UseState(false);
            SetPage = setPageB;
            return new Container
            {
                Layout = LayoutKind.Box,
                Children = new Element[]
                {
                    new Scroll
                    {
                        State = new ScrollState(),
                        Children = new Element[]
                        {
                            pageB ? new PageB() : new PageA(),
                        },
                    },
                },
            };
        }
    }

    private sealed record PageA : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new SectionHost("甲页标题",
                        ctx.Button(ButtonVariant.Filled, () => { }, true, false,
                            new Text { Value = "点我按钮" })),
                },
            };
    }

    private sealed record PageB : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx)
        {
            var lazyState = ctx.UseMemo(() => new LazyListState());
            return new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new SectionHost("乙页标题",
                        ctx.Button(ButtonVariant.Filled, () => { }, true, false,
                            new Text { Value = "乙页按钮" })),
                    new Text { Value = "乙页内容" },
                    new LazyList
                    {
                        State = lazyState,
                        ItemCount = () => 100,
                        ItemFactory = i => new Text { Value = $"行{i}" },
                    },
                },
            };
        }
    }

    private sealed record SectionHost(string Title, Element Content) : Element, IComposableElement, IHasDelegatesElement
    {
        public override Element? Render(RenderContext ctx) =>
            new Container
            {
                Layout = LayoutKind.Column,
                Children = new Element[]
                {
                    new Text { Value = Title },
                    Content,
                },
            };
    }
}
