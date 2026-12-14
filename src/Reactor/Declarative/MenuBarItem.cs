using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>菜单栏数据项：顶栏项（标题 + 下拉叶子）。</summary>
public sealed record MenuBarItem(string Header, IReadOnlyList<MenuLeaf>? Items = null);

/// <summary>菜单叶子项：标题 + 点击回调 + 可选子菜单。</summary>
