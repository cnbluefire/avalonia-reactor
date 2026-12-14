using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>拆分视图窗格显示模式（对应 WinUI <c>SplitViewDisplayMode</c>）。</summary>
public enum SplitViewDisplayMode
{
    /// <summary>窗格内嵌于内容左侧（开=窗格宽推挤内容，关=无窗格）。</summary>
    Inline,

    /// <summary>窗格覆盖于内容之上（开=窗格宽覆盖，关=无窗格）。</summary>
    Overlay,

    /// <summary>紧凑内嵌（开=窗格全宽内嵌，关=紧凑宽内嵌推挤）。</summary>
    CompactInline,

    /// <summary>紧凑覆盖（开=窗格全宽覆盖，关=紧凑宽内嵌推挤）。</summary>
    CompactOverlay,
}

/// <summary>拆分视图（函数组件，对应 WinUI <c>SplitView</c>）：窗格 + 内容，开关状态受控（动画由宿主过渡件承担）。</summary>
