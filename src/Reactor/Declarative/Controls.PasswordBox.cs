using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>密码框（函数组件）：样式壳 TextBox 的密码形态（掩码显示 + 右侧显示/隐藏钮）。</summary>
public static partial class Controls
{
    [Composable]
    public static Element PasswordBox_Render(
        RenderContext ctx, string value, Action<string> onValueChange,
        string? placeholder = null, bool enabled = true, Action? onDone = null)
    {
        return new Controls.TextField(
            value, onValueChange, placeholder, default, enabled, true, true, onDone);
    }
}
