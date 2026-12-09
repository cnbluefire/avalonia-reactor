using System;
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

    public override Element Render()
    {
        var (clicks, setClicks) = UseState(0);

        // 进度由点击次数声明式驱动：目标值变化时自动补间，动画停下后零帧请求。
        var progress = AnimateValueAsState(
            Math.Clamp(clicks, 0, 10) / 10f,
            new TweenSpec<float>(durationMillis: 300, easing: EasingFunctions.Linear),
            TwoWayConverters.Float);

        var click = ButtonElement("点我 +1", () => setClicks(clicks + 1));
        var reset = ButtonElement("重置", () => setClicks(0));

        var card = new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 12,
            Modifier = Clip(12).Then(Background(Card)).Then(Border(CardBorder, 1)).Then(Pad(20)),
            Children = new Element[]
            {
                Text($"点击：{clicks} 次", 15, Foreground),
                Progress(progress.Value),
                Text("布局、命中测试、绘制指令都在 Reactor.Core；Avalonia 只负责合成。", 12, Dim),
            },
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
                            Children = new Element[] { click, reset },
                        },
                        card,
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

    private static Element Progress(double value)
    {
        const double width = 220;
        const double height = 8;
        var fill = Math.Clamp(value, 0, 1) * width;

        return new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new SizeElement(width, height).Then(Clip(height / 2)).Then(Background(Track)),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.None,
                    Modifier = new SizeElement(fill, height).Then(Background(Accent)),
                },
            },
        };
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
