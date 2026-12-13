using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>颜色选择器（函数组件，对应 WinUI <c>ColorPicker</c>）：饱和/明度光谱 + 色相条 + 预览 + 通道字段（Hex/R/G/B）。
/// Alpha 不编辑（保留输入的 A 值）。</summary>
public static partial class Controls
{
    private sealed class ColorPickerSlot
    {
        public Color Current;
        public bool Enabled = true;
        public Action<Color>? OnValueChange;
        public Node? Host;
        public bool DraggingSpectrum;
        public bool DraggingHue;
        public int TrackedId;
        public (double S, double V)? DragSv;
        public double? DragHue;

        public (double H, double S, double V) EffectiveHsv()
        {
            var (h, s, v) = ColorPickerHsv.FromRgb(Current);
            if (DragHue is { } dh)
                h = dh;
            if (DragSv is { } sv)
                (s, v) = sv;
            return (h, s, v);
        }

        void Commit(double h, double s, double v) =>
            OnValueChange?.Invoke(ColorPickerHsv.ToRgb(h, s, v, Current.A));

        public void OnSpectrumPointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (!Enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (change.IsConsumed)
                        break;
                    DraggingSpectrum = true;
                    TrackedId = (int)change.Id;
                    UpdateSpectrum(change.Position, size);
                    change.Consume();
                    break;
                case PointerEventType.Move:
                    if (DraggingSpectrum && change.Id == TrackedId)
                    {
                        UpdateSpectrum(change.Position, size);
                        change.Consume();
                    }
                    break;
                case PointerEventType.Release:
                    if (DraggingSpectrum && change.Id == TrackedId)
                    {
                        DraggingSpectrum = false;
                        DragSv = null;
                        Host?.InvalidateDraw();
                        change.Consume();
                    }
                    break;
                case PointerEventType.Cancel:
                    DraggingSpectrum = false;
                    DragSv = null;
                    Host?.InvalidateDraw();
                    break;
            }
        }

        void UpdateSpectrum(Point pos, Size size)
        {
            if (size.Width <= 0 || size.Height <= 0)
                return;

            var h = DragHue ?? ColorPickerHsv.FromRgb(Current).H;
            var s = Math.Clamp(pos.X / size.Width, 0, 1);
            var v = Math.Clamp(1 - pos.Y / size.Height, 0, 1);
            DragSv = (s, v);
            Commit(h, s, v);
            Host?.InvalidateDraw();
        }

        public void OnHuePointer(PointerEvent pointerEvent, PointerEventPass pass, Size size)
        {
            if (!Enabled || pass != PointerEventPass.Main || pointerEvent.Changes.Count == 0)
                return;

            var change = pointerEvent.Changes[0];
            switch (pointerEvent.Type)
            {
                case PointerEventType.Press:
                    if (change.IsConsumed)
                        break;
                    DraggingHue = true;
                    TrackedId = (int)change.Id;
                    UpdateHue(change.Position, size);
                    change.Consume();
                    break;
                case PointerEventType.Move:
                    if (DraggingHue && change.Id == TrackedId)
                    {
                        UpdateHue(change.Position, size);
                        change.Consume();
                    }
                    break;
                case PointerEventType.Release:
                    if (DraggingHue && change.Id == TrackedId)
                    {
                        DraggingHue = false;
                        DragHue = null;
                        Host?.InvalidateDraw();
                        change.Consume();
                    }
                    break;
                case PointerEventType.Cancel:
                    DraggingHue = false;
                    DragHue = null;
                    Host?.InvalidateDraw();
                    break;
            }
        }

        void UpdateHue(Point pos, Size size)
        {
            if (size.Width <= 0)
                return;

            var (_, s, v) = ColorPickerHsv.FromRgb(Current);
            if (DragSv is { } sv)
                (s, v) = sv;
            var h = Math.Clamp(pos.X / size.Width, 0, 1) * 360;
            DragHue = h;
            Commit(h, s, v);
            Host?.InvalidateDraw();
        }

        public void OnSpectrumCancelled()
        {
            DraggingSpectrum = false;
            DragSv = null;
            Host?.InvalidateDraw();
        }

        public void OnHueCancelled()
        {
            DraggingHue = false;
            DragHue = null;
            Host?.InvalidateDraw();
        }

        public bool OnSpectrumKey(KeyEvent keyEvent, KeyEventPass pass)
        {
            if (!Enabled || pass != KeyEventPass.Main || keyEvent.Type != KeyEventType.KeyDown)
                return false;

            var (h, s, v) = EffectiveHsv();
            var step = keyEvent.IsShiftPressed ? 0.1 : 0.02;
            switch (keyEvent.Key)
            {
                case Key.Left: s = Math.Max(0, s - step); break;
                case Key.Right: s = Math.Min(1, s + step); break;
                case Key.Up: v = Math.Min(1, v + step); break;
                case Key.Down: v = Math.Max(0, v - step); break;
                default: return false;
            }

            Commit(h, s, v);
            return true;
        }

        public void DrawSpectrum(DrawScope scope)
        {
            Host = scope.Node;
            var bounds = scope.SpaceBounds;
            var (h, s, v) = EffectiveHsv();
            var radius = CornerRadius.All(4);

            // Core 渐变端点为相对绘制区原点的像素偏移（非分数，见 DrawReplay.RelativePointResolve）。
            scope.Fill(bounds, radius, new LinearGradientBrush(
                new[]
                {
                    ColorPickerHsv.ToRgb(h, 0, 1, 255),
                    ColorPickerHsv.ToRgb(h, 0.25, 1, 255),
                    ColorPickerHsv.ToRgb(h, 0.5, 1, 255),
                    ColorPickerHsv.ToRgb(h, 0.75, 1, 255),
                    ColorPickerHsv.ToRgb(h, 1, 1, 255),
                },
                stops: null, new Point(0, 0), new Point(bounds.Width, 0)));
            scope.Fill(bounds, radius, new LinearGradientBrush(
                new[] { new Color(0, 0, 0, 0), new Color(255, 0, 0, 0) },
                stops: null, new Point(0, 0), new Point(0, bounds.Height)));

            var thumb = new Rect(
                bounds.X + s * bounds.Width - 7.5,
                bounds.Y + (1 - v) * bounds.Height - 7.5, 15, 15);
            var circle = CornerRadius.All(7.5);
            scope.Stroke(thumb, circle, Color.FromRgb(0, 0, 0), 3);
            scope.Stroke(thumb, circle, Color.FromRgb(255, 255, 255), 2);
        }

        public void DrawHue(DrawScope scope)
        {
            Host = scope.Node;
            var bounds = scope.SpaceBounds;
            var (h, _, _) = EffectiveHsv();
            var radius = CornerRadius.All(7);

            scope.Fill(bounds, radius, new LinearGradientBrush(
                new[]
                {
                    ColorPickerHsv.ToRgb(0, 1, 1, 255),
                    ColorPickerHsv.ToRgb(60, 1, 1, 255),
                    ColorPickerHsv.ToRgb(120, 1, 1, 255),
                    ColorPickerHsv.ToRgb(180, 1, 1, 255),
                    ColorPickerHsv.ToRgb(240, 1, 1, 255),
                    ColorPickerHsv.ToRgb(300, 1, 1, 255),
                    ColorPickerHsv.ToRgb(360, 1, 1, 255),
                },
                stops: null, new Point(0, 0), new Point(bounds.Width, 0)));

            var x = bounds.X + (h / 360) * bounds.Width;
            var thumb = new Rect(x - 6, bounds.Y - 2, 12, bounds.Height + 4);
            scope.Stroke(thumb, CornerRadius.All(6), Color.FromRgb(0, 0, 0), 3);
            scope.Stroke(thumb, CornerRadius.All(6), Color.FromRgb(255, 255, 255), 2);
        }

        public void DrawPreview(DrawScope scope)
        {
            var theme = ThemeAmbient.Current;
            var bounds = scope.SpaceBounds;
            scope.Fill(bounds, CornerRadius.All(4), Current);
            scope.Stroke(bounds, CornerRadius.All(4), theme.CardStrokeColorDefault, 1);
        }
    }

    [Composable]
    public static Element ColorPicker_Render(
        RenderContext ctx, Color value, Action<Color>? onValueChange,
        bool enabled = true, bool showChannelFields = true)
    {
        var spectrumInteraction = ctx.UseInteraction();
        var hueInteraction = ctx.UseInteraction();
        var (hexOverride, setHexOverride) = ctx.UseState<string?>(null);
        var slot = ctx.UseMemo(() => new ColorPickerSlot());
        slot.Current = value;
        slot.Enabled = enabled;
        slot.OnValueChange = onValueChange;

        // 外部值变化（光谱拖动/字段提交之外）时收敛 Hex 文本到当前值。
        ctx.UseEffect(() =>
        {
            if (hexOverride is not null &&
                TryParseHex(hexOverride, out var parsed) &&
                parsed != value)
            {
                setHexOverride(null);
            }
        }, value);

        void Commit(Color color)
        {
            if (enabled)
                onValueChange?.Invoke(color);
        }

        var spectrum = new Container
        {
            Layout = LayoutKind.None,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.DrawSpectrum))
                .Then(new FocusableElement(existingNode: spectrumInteraction.Focusable))
                .Then(new PointerHandlerElement(slot.OnSpectrumPointer) { Cancelled = slot.OnSpectrumCancelled })
                .Then(new KeyHandlerElement(slot.OnSpectrumKey))
                .Then(new SizeElement(256, 160)),
        };

        var hue = new Container
        {
            Layout = LayoutKind.None,
            Modifier = Modifier.Empty
                .Then(new CustomDrawElement(slot, slot.DrawHue))
                .Then(new FocusableElement(existingNode: hueInteraction.Focusable))
                .Then(new PointerHandlerElement(slot.OnHuePointer) { Cancelled = slot.OnHueCancelled })
                .Then(new SizeElement(272, 16)),
        };

        var left = new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 10,
            Children = new Element[] { spectrum, hue },
        };

        if (!showChannelFields)
            return left;

        var theme = ThemeAmbient.Current;
        Element ChannelField(string label, float channel, Action<float> setChannel) =>
            new Container
            {
                Layout = LayoutKind.Row,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = new Element[]
                {
                    new Container
                    {
                        Layout = LayoutKind.Box,
                        Modifier = Modifier.Empty.Then(new SizeElement(14, null)),
                        Children = new Element[]
                        {
                            new Text
                            {
                                Value = label,
                                Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                            },
                        },
                    },
                    new Controls.NumberBox(
                        channel, v => setChannel(Math.Clamp(v, 0, 255)),
                        0, 255, 1, null,
                        NumberBoxSpinButtonPlacementMode.Hidden, enabled, 92, default),
                },
            };

        var hexText = hexOverride ?? $"{value.R:X2}{value.G:X2}{value.B:X2}";
        var hexRow = new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = new Element[]
            {
                new Text
                {
                    Value = "Hex",
                    Style = LocalTextStyle.Current with { Color = theme.TextFillColorSecondary },
                },
                ctx.TextField(hexText, text =>
                {
                    setHexOverride(text);
                    if (TryParseHex(text, out var parsed) && parsed != value)
                        Commit(parsed);
                }, enabled: enabled),
            },
        };

        var withPreview = new Container
        {
            Layout = LayoutKind.Column,
            Spacing = 8,
            Children = new Element[]
            {
                new Container
                {
                    Layout = LayoutKind.None,
                    Modifier = Modifier.Empty
                        .Then(new CustomDrawElement(slot, slot.DrawPreview))
                        .Then(new SizeElement(64, 48)),
                },
                ChannelField("R", value.R, v => Commit(Color.FromArgb(value.A, (byte)Math.Round(v), value.G, value.B))),
                ChannelField("G", value.G, v => Commit(Color.FromArgb(value.A, value.R, (byte)Math.Round(v), value.B))),
                ChannelField("B", value.B, v => Commit(Color.FromArgb(value.A, value.R, value.G, (byte)Math.Round(v)))),
                hexRow,
            },
        };

        return new Container
        {
            Layout = LayoutKind.Row,
            Spacing = 16,
            VerticalAlignment = VerticalAlignment.Top,
            Children = new Element[] { left, withPreview },
        };
    }

    static bool TryParseHex(string text, out Color color)
    {
        color = default;
        var t = text.Trim().TrimStart('#');
        try
        {
            if (t.Length == 6 && uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            {
                color = Color.Hex(rgb);
                return true;
            }

            if (t.Length == 8 && uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var argb))
            {
                color = Color.FromArgb(
                    (byte)((argb >> 24) & 0xFF), (byte)((argb >> 16) & 0xFF),
                    (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));
                return true;
            }

            if (t.Length == 3)
            {
                var r = Convert.ToByte($"{t[0]}{t[0]}", 16);
                var g = Convert.ToByte($"{t[1]}{t[1]}", 16);
                var b = Convert.ToByte($"{t[2]}{t[2]}", 16);
                color = Color.FromRgb(r, g, b);
                return true;
            }
        }
        catch (FormatException)
        {
            return false;
        }

        return false;
    }
}

/// <summary>HSV/RGB 互转（纯函数）。</summary>
internal static class ColorPickerHsv
{
    public static (double H, double S, double V) FromRgb(Color color)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        var h = d == 0 ? 0
            : max == r ? (60 * ((g - b) / d) + 360) % 360
            : max == g ? 60 * ((b - r) / d) + 120
            : 60 * ((r - g) / d) + 240;
        var s = max == 0 ? 0 : d / max;
        return (h, s, max);
    }

    public static Color ToRgb(double h, double s, double v, byte a)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromArgb(a,
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}
