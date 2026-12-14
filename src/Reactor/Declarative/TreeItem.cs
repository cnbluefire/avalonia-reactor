using System;
using System.Collections.Generic;

namespace Reactor.Declarative;

/// <summary>树节点数据（TreeView 用）：标题 + 可选子节点。</summary>
    public sealed record TreeItem(string Header, IReadOnlyList<TreeItem>? Children = null);
