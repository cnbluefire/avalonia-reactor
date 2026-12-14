using System;
using System.Threading.Tasks;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>选择条视觉样式（三合一）：SelectorBar 胶囊 / Segmented 连体段 / TabRow 下划线标签行。</summary>
public enum SelectorBarStyle
{
    SelectorBar,
    Segmented,
    TabRow,
}

/// <summary>导航条族（函数组件）：面包屑、选择条、分段按钮、底部导航栏。</summary>
