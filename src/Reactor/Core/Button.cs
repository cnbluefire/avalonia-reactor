using System;

namespace Reactor.Core;

/// <summary>按钮变体（对应 WinUI 的 AccentButtonStyle / 默认 Button / SubtleButton）。</summary>
public enum ButtonVariant
{
    /// <summary>强调按钮（accent 底，对应 WinUI AccentButtonStyle）。</summary>
    Filled,

    /// <summary>标准按钮（描边 + 半透明底，对应 WinUI 默认 Button）。</summary>
    Outlined,

    /// <summary>微妙按钮（透明底 + 悬停/按下底色，对应 WinUI SubtleButton）。</summary>
    Text,
}

