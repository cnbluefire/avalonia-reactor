using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>信息提醒条严重程度（对应 WinUI <c>InfoBarSeverity</c>）。</summary>
public enum InfoBarSeverity
{
    Informational,
    Success,
    Warning,
    Error,
}

/// <summary>信息提醒条（函数组件）：严重程度色条 + 图标 + 标题/消息 + 可选操作与关闭。</summary>
