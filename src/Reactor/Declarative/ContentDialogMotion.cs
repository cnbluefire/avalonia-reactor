using System;
using Reactor.Core;

namespace Reactor.Declarative;

/// <summary>ContentDialog 模板动效规格（ContentDialog_themeresources）：缩放入场 250ms、退场 167ms，
/// 曲线均为 ControlFastOutSlowInKeySpline(0,0,0,1)；根不透明度 83ms Linear。
/// 缩放与淡出是两个独立过渡节点，各用各的规格（不退化成同一条曲线）。</summary>
internal static class ContentDialogMotion
{
    internal static readonly TweenSpec<float> ScaleEnter = new(250, easing: EasingFunctions.WinUiFastOutSlowIn);

    internal static readonly TweenSpec<float> ScaleExit = new(167, easing: EasingFunctions.WinUiFastOutSlowIn);

    internal static readonly TweenSpec<float> Opacity = new(83, easing: EasingFunctions.Linear);
}

/// <summary>模态对话框与教学提示（函数组件）：居中模态浮层（焦点陷阱/默认按钮）与锚点教学卡片。</summary>
