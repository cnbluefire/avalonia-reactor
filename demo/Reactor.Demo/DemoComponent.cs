using System;
using System.Collections.Generic;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.Demo;

/// <summary>
/// 迁移自 <c>demo/Proto.Core</c> 的示例界面，但完全走新的声明层：
/// 组件只返回不可变 <see cref="Element"/>，布局/命中/绘制/合成都在 Core 与渲染后端里。
/// </summary>
public sealed class DemoComponent : Component
{
    private static readonly Color Page = Color.Hex(0x1E1E1E);
    private static readonly Color Card = Color.Hex(0x252526);
    private static readonly Color CardBorder = Color.Hex(0x3F3F46);
    private static readonly Color Foreground = Color.Hex(0xE8E8E8);
    private static readonly Color Dim = Color.Hex(0x9A9A9A);
    private static readonly Color Accent = Color.Hex(0x0078D4);
    private static readonly Color Button = Color.Hex(0x2D2D30);
    private static readonly Color Track = Color.Hex(0x3A3A3D);

    // 标题淡变的动画规格：共享同一实例（描述符相等性按引用，避免每次渲染重启动画）。
    private static readonly TweenSpec<float> FadeTween = new(600, easing: EasingFunctions.Linear);

    // 进/出过渡面板的动画规格：共享同一实例（同上）。
    private static readonly TweenSpec<float> PanelTween = new(350, easing: EasingFunctions.FastOutSlowIn);

    public override Element Render()
    {
        var (clicks, setClicks) = UseState(0);

        // 过渡面板是否显示（条件元素：消失走离场保留，期间播淡出+下滑，播完才真正移除）。
        var (showPanel, setShowPanel) = UseState(false);

        // 进度值离散写入：填充靠左轴心缩放，变化由组合层动画补间（见 Progress）。
        // 性能对比条：同一目标（点击奇偶切换 0/1）走布局宽度动画，量测其逐帧布局文本成本。
        var layoutProgress = AnimateValueAsState(
            clicks % 2 == 1 ? 1f : 0f,
            new TweenSpec<float>(durationMillis: 600, easing: EasingFunctions.Linear),
            TwoWayConverters.Float);

        var click = ButtonElement("点我 +1", () => setClicks(clicks + 1));
        var reset = ButtonElement("重置", () => setClicks(0));
        var togglePanel = ButtonElement(
            showPanel ? "隐藏面板" : "显示面板",
            () => setShowPanel(!showPanel));

        var cardChildren = new List<Element>
        {
            Text($"点击：{clicks} 次", 15, Foreground),
            Text("组合缩放（不走布局）", 11, Dim),
            Progress(Math.Clamp(clicks, 0, 10) / 10.0),
            Text("布局、命中测试、绘制指令都在 Reactor.Core；Avalonia 只负责合成。", 12, Dim),
        };
        if (showPanel)
            cardChildren.Add(TransitionPanel());

        var card = new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 12,
            Modifier = Clip(12).Then(Background(Card)).Then(Border(CardBorder, 1)).Then(Pad(20)),
            Children = cardChildren,
        };

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = FillMax().Then(Background(Page)).Then(Pad(28)),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Column,
                    Spacing = 16,
                    Children = new Element[]
                    {
                        new TextElement
                        {
                            Text = "Reactor on Avalonia",
                            Style = TextStyle.Default with
                            {
                                FontSize = 26,
                                Weight = FontWeight.Bold,
                                Color = Foreground,
                            },
                            // 组合层演示：透明度由点击奇偶决定，变化由组合动画在服务端插值。
                            Modifier = new GraphicsLayerElement(
                                opacity: clicks % 2 == 0 ? 1 : 0.35,
                                animation: FadeTween),
                        },
                        Text("自研布局 + 自研命中测试 + 自研绘制指令，Avalonia 只负责渲染管线", 13, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Row,
                            Spacing = 12,
                            Children = new Element[] { click, reset, togglePanel },
                        },
                        card,
                        new ContainerElement
                        {
                            Layout = LayoutKind.Column,
                            Spacing = 8,
                            Children = new Element[]
                            {
                                Text("性能对比（点 +1 观察三条运动）：", 12, Dim),
                                Text("布局宽度 · 纯色块（逐帧布局）", 11, Dim),
                                LayoutWidthBar(layoutProgress.Value),
                                Text("布局宽度 · 文本（逐帧布局+文本重排）", 11, Dim),
                                TextWidthBar(layoutProgress.Value),
                            },
                        },
                        Text("滚动列表（拖动内容）：", 12, Dim),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Modifier = new SizeElement(320, 120).Then(Clip(8)).Then(Background(Card)),
                            Children = new Element[]
                            {
                                new ScrollElement
                                {
                                    State = _scrollState,
                                    Children = new Element[]
                                    {
                                        new ContainerElement
                                        {
                                            Layout = LayoutKind.Column,
                                            Spacing = 6,
                                            Children = ScrollRows(),
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            },
        };
    }

    private static Element ButtonElement(string label, Action onClick) =>
        new ContainerElement
        {
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = new ClickableElement(onClick)
                .Then(Clip(6))
                .Then(Background(Button))
                .Then(Pad(14)),
            Children = new Element[] { Text(label, 14, Foreground) },
        };

    // 进度填充动画规格：共享同一实例（描述符相等性按引用）。
    private static readonly TweenSpec<float> ProgressTween = new(300, easing: EasingFunctions.Linear);

    // 滚动状态须长期持有（组件实例字段），元素每次渲染引用同一份。
    private readonly ScrollState _scrollState = new();

    private static Element Progress(double value)
    {
        const double width = 220;
        const double height = 8;

        // 填充不参与布局：固定全宽矩形，靠左轴心缩放表达进度，由组合层动画补间（布局零变化）。
        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new SizeElement(width, height).Then(Clip(height / 2)).Then(Background(Track)),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = new SizeElement(width, height)
                        .Then(new GraphicsLayerElement(
                            transform: System.Numerics.Matrix3x2.CreateScale((float)Math.Max(Math.Clamp(value, 0, 1), 0.001), 1f),
                            transformOrigin: new TransformOrigin(0, 0.5),
                            animation: ProgressTween))
                        .Then(Background(Accent)),
                },
            },
        };
    }

    // 性能测试条（色块）：宽度逐帧变化走布局管线（量测/排列/绘制每帧重做），与组合缩放条对比。
    private static Element LayoutWidthBar(float value)
    {
        const double width = 220;
        const double height = 8;

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new SizeElement(width, height).Then(Clip(height / 2)).Then(Background(Track)),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = new SizeElement(Math.Clamp(value, 0f, 1f) * width, height).Then(Background(Accent)),
                },
            },
        };
    }

    // 性能测试条（文本）：宽度逐帧变化迫使文本在新宽度下重新整形/断行，量测文本布局成本。
    private static Element TextWidthBar(float value)
    {
        const double width = 220;
        const double height = 20;

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new SizeElement(width, height).Then(Clip(4)).Then(Background(Button)),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    Modifier = new SizeElement(Math.Clamp(value, 0f, 1f) * width, height),
                    Children = new Element[]
                    {
                        new TextElement
                        {
                            Text = "性能测试文本 ABCDEFGHIJ 0123456789",
                            Style = TextStyle.Default with
                            {
                                FontSize = 12,
                                Color = Foreground,
                                Wrapping = TextWrapping.WrapWithOverflow,
                            },
                        },
                    },
                },
            },
        };
    }

    // 进/出过渡面板：固定 Key 让它在离场保留期间能被同一身份复活；淡入 + 从下方上滑（对称）。
    private static Element TransitionPanel() =>
        new ContainerElement
        {
            Key = ElementKey.From("transition-panel"),
            Layout = LayoutKind.Box,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Modifier = new SizeElement(220, 38)
                .Then(new TransitionElement(
                    Transition.Fade + Transition.Slide(TransitionEdge.Bottom, 24),
                    PanelTween))
                .Then(Clip(6))
                .Then(Background(Accent)),
            Children = new Element[] { Text("过渡面板（淡入 + 上滑）", 13, Foreground) },
        };

    private static Element[] ScrollRows()
    {
        var rows = new Element[10];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = Text($"滚动行 {i + 1}：拖动我试试", 13, Foreground);

        return rows;
    }

    private static Element Text(string value, double size, Color color, bool bold = false) =>
        new TextElement
        {
            Text = value,
            Style = TextStyle.Default with
            {
                FontSize = size,
                Weight = bold ? FontWeight.Bold : FontWeight.Normal,
                Color = color,
            },
        };

    private static Modifier FillMax() => new FillMaxElement();

    private static Modifier Pad(double all) => new PaddingElement(Thickness.All(all));

    private static Modifier Background(Color color) => new BackgroundElement(color);

    private static Modifier Border(Color color, double width) => new BorderElement(color, width);

    private static Modifier Clip(double radius) => new ClipElement(radius: CornerRadius.All(radius));
}
