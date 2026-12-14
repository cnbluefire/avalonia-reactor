using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>卡片变体（对应 WinUI 的卡片样式族：投影卡面 / 填充卡面 / 描边卡面）。</summary>
public enum CardVariant
{
    Elevated,
    Filled,
    Outlined,
}

/// <summary>简单容器/徽章类第一方控件（函数组件）：分割线、卡片、图标按钮、徽章、头像。</summary>
