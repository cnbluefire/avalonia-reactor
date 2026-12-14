using System;
using System.Collections.Generic;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>标签数据（TabView 用）：标题 + 内容 + 可否关闭。</summary>
public sealed record TabData(string Header, Element Content, bool Closable = true);

/// <summary>标签视图（函数组件）：标签行（选中指示 + 关闭钮 + 新增钮）+ 内容区切换。</summary>
