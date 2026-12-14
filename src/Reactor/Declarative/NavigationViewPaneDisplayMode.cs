using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>导航窗格显示模式（对应 WinUI <c>NavigationViewPaneDisplayMode</c>；Left 家族 + Auto）。</summary>
public enum NavigationViewPaneDisplayMode
{
    /// <summary>左侧展开窗格（DisplayMode=Expanded）。</summary>
    Left,

    /// <summary>左侧紧凑窗格（DisplayMode=Compact：48 图标列，开时覆盖）。</summary>
    LeftCompact,

    /// <summary>左侧极简（DisplayMode=Minimal：无常驻窗格，头行只留切换钮，开时覆盖）。</summary>
    LeftMinimal,

    /// <summary>顶部窗格（本实现未提供，请求即抛异常）。</summary>
    Top,

    /// <summary>顶部紧凑（本实现未提供，请求即抛异常）。</summary>
    TopCompact,

    /// <summary>按宽自动（≥展开阈值 Expanded；&lt;紧凑阈值 Minimal；其间 Compact）。</summary>
    Auto,
}

/// <summary>导航视图（函数组件，对应 WinUI <c>NavigationView</c> 左窗格家族）：
/// 窗格头行（返回/切换/标题/窗格头）+ 检索行（AutoSuggestBox 或紧凑检索钮）+ 窗格自定义内容 +
/// 菜单项滚动区（组头/分隔/可展开组）+ 窗格脚 + 脚项/设置项；内容卡片（LayerFill + 左上圆角 + 左上边框）。
/// 选择受控（SelectedTag），OnItemInvoked 为用户单击（回显安全的导航入口，同 microsoft-ui-reactor Gallery 外壳用法）。</summary>
