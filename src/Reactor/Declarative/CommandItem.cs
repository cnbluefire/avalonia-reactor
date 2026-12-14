using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>命令项（命令栏用）：标签 + 图标元素 + 点击回调。</summary>
public sealed record CommandItem(string Label, Element? Icon = null, Action? OnClick = null);

/// <summary>菜单栏与命令栏（函数组件）：顶栏下拉菜单与主/次命令组 + 溢出菜单。</summary>
