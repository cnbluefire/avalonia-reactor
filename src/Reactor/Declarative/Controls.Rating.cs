using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>评分控件（函数组件）：星形行 + 指针悬停预览/点击设分 + 方向键调整。</summary>
public static partial class Controls
{
    private sealed class RatingSlot
    {
        public required InteractionState Interaction { get; init; }
        public float Value { get; set; }
        public bool Enabled { get; set; } = true;
        public int StarCount { get; set; } = 5;
        public double StarSize { get; set; } = 24;
        public double Spacing { get; set; } = 4;
        public Action<float>? OnValueChange { get; set; }
        public Node? Host { get; set; }
        public float Hover { get; set; } = -1;
        public bool Dragging { get; set; }

        public double TotalWidth => StarCount * StarSize + (StarCount - 1) * Spacing;

        static float ClampValue(float v, int count) => Math.Clamp(v, 0, count);

        float IndexFromX(double x)
        {
            var step = StarSize + Spacing;
            var idx = (int)Math.Floor(x / step) + 1;
            return Math.Clamp(idx, 1, StarCount);
        }

        public void OnPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0 || !Enabled)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    Dragging = true;
                    Hover = IndexFromX(change.Position.X);
                    OnValueChange?.Invoke(Hover);
                    change.Consume();
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Move:
                    if (Dragging)
                    {
                        var next = IndexFromX(change.Position.X);
                        if (next != Hover)
                        {
                            Hover = next;
                            OnValueChange?.Invoke(next);
                            Host?.InvalidateDraw();
                        }
                        change.Consume();
                    }
                    break;
                case PointerEventType.Release:
                case PointerEventType.Cancel:
                    Dragging = false;
                    Hover = -1;
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Enter:
                    Hover = IndexFromX(change.Position.X);
                    Host?.InvalidateDraw();
                    break;
                case PointerEventType.Exit:
                    if (!Dragging)
                    {
                        Hover = -1;
                        Host?.InvalidateDraw();
                    }
                    break;
            }
        }

        public bool OnKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            var delta = keyEvent.Key switch
            {
                Key.Right or Key.Up => 1f,
                Key.Left or Key.Down => -1f,
                _ => 0f,
            };
            if (delta == 0)
                return false;

            OnValueChange?.Invoke(ClampValue(Value + delta, StarCount));
            return true;
        }

        public void Draw(DrawScope scope)
        {
            Host = scope.Node;
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            var shown = Hover >= 0 ? Hover : Value;
            for (var i = 0; i < StarCount; i++)
            {
                var center = new Point(
                    bounds.X + i * (StarSize + Spacing) + StarSize / 2,
                    bounds.Y + bounds.Height / 2);
                var filled = i + 1 <= shown;
                scope.FillGlyph(
                    StarPath,
                    center,
                    filled ? theme.AccentFillColorDefault : theme.TextFillColorTertiary,
                    StarSize / 24.0);
            }
        }

        // 单位星形轮廓（中心原点、外径 12）：20 个交替顶点多边形。
        static PathNode[] BuildStar()
        {
            var nodes = new PathNode[21];
            for (var i = 0; i < 10; i++)
            {
                var radius = i % 2 == 0 ? 12.0 : 5.2;
                var angle = -Math.PI / 2 + i * Math.PI / 5;
                var x = radius * Math.Cos(angle);
                var y = radius * Math.Sin(angle);
                nodes[i] = i == 0 ? new PathNode.MoveTo(x, y) : new PathNode.LineTo(x, y);
            }
            nodes[10] = PathNode.Close.Instance;
            Array.Resize(ref nodes, 11);
            return nodes;
        }

        static readonly PathNode[] StarPath = BuildStar();
    }

    [Composable]
    public static Element RatingControl_Render(
        RenderContext ctx, float value, Action<float>? onValueChange = null,
        bool enabled = true, int starCount = 5, double starSize = 24, double spacing = 4)
    {
        var interaction = ctx.UseInteraction();
        var slot = ctx.UseMemo(() => new RatingSlot { Interaction = interaction });
        slot.Value = value;
        slot.Enabled = enabled;
        slot.StarCount = starCount;
        slot.StarSize = starSize;
        slot.Spacing = spacing;
        slot.OnValueChange = onValueChange;

        var semantics = new SemanticsConfiguration();
        semantics.Set(SemanticsProperties.Role, SemanticsRole.Slider);

        return new Container
        {
            Layout = LayoutKind.Box,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.Draw))
                .Then(new PointerHandlerElement(slot.OnPointer))
                .Then(new FocusableElement(existingNode: interaction.Focusable))
                .Then(new KeyHandlerElement(slot.OnKey))
                .Then(new SemanticsElement(semantics))
                .Then(new SizeElement(slot.TotalWidth, starSize)),
        };
    }
}
