using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>菜单叶子项：标题 + 点击回调 + 可选子菜单。</summary>
public sealed record MenuLeaf(string Header, Action? OnClick = null, IReadOnlyList<MenuLeaf>? Submenu = null);

/// <summary>命令项（命令栏用）：标签 + 图标元素 + 点击回调。</summary>
