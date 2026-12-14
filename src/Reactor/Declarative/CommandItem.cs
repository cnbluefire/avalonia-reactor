using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>命令项（命令栏用）：标签 + 图标元素 + 点击回调。
/// 选中态（对标 AppBarToggleButton）：<see cref="IsChecked"/> 为当前选中值（强调色底 + 反白前景），
/// 给定 <see cref="OnCheckedChanged"/> 时点击按取反值回调（迁移项自动变成可切换项，溢出菜单里带勾选框）；
/// 两者都缺省即普通命令按钮（悬停/按下走 AppBarButton 状态）。</summary>
public sealed record CommandItem(
    string Label, Element? Icon = null, Action? OnClick = null,
    bool IsChecked = false, Action<bool>? OnCheckedChanged = null);

/// <summary>菜单栏与命令栏（函数组件）：顶栏下拉菜单与主/次命令组 + 溢出菜单。</summary>
