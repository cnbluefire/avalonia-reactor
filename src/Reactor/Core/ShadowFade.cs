using System;

namespace Reactor.Core;

/// <summary>
/// 阴影延迟淡入状态（容器内部自理：延迟 + 按比例缩放阴影规格 alpha，不走节点透明度——
/// 透明度沿子树级联会连带面板本体一起藏）。与裂开裁剪（<see cref="SplitClipState"/>）完全独立：
/// 裁剪负责揭示画面，本状态只负责阴影在裁剪播完后浮现。
/// 同步委托挂在面板本体绘制链首（DropShadow 之前），每帧把本节点 DropShadow 的规格 alpha
/// 按当前进度从原始规格缩放写入；进度读建立快照观察，动画期间逐帧自动重绘。
/// </summary>
public sealed class ShadowFadeState
{
    // 淡入规格：延迟 250ms（等裂开播完）+ 200ms 淡入（WinUI 录屏口径）。
    private static readonly AnimationSpec<float> Spec = new TweenSpec<float>(200, 250);

    private readonly Animatable<float, AnimationVector1D> _progress;
    private bool _started;

    public ShadowFadeState(MonotonicFrameClock? clock)
    {
        _progress = new Animatable<float, AnimationVector1D>(0f, TwoWayConverters.Float, clock);
    }

    /// <summary>当前淡入进度（0 未现、1 全显；测试用）。</summary>
    public float Progress => _progress.Value;

    /// <summary>面板绘制同步委托（实例方法引用保持描述符相等）：启动淡入并按进度缩放本节点阴影 alpha。</summary>
    public void SyncAlpha(DrawScope scope)
    {
        if (scope.Node.Modifiers.Find<DropShadow>() is not { } dropShadow)
            return;

        if (!_started)
        {
            _started = true;
            _ = _progress.AnimateTo(1, Spec);
        }

        var factor = _progress.Value;
        if (factor >= 1f)
        {
            if (!ReferenceEquals(dropShadow.Shadows, dropShadow.BaseShadows))
                dropShadow.Shadows = dropShadow.BaseShadows;
            return;
        }

        var scaled = new BoxShadowSpec[dropShadow.BaseShadows.Count];
        for (var i = 0; i < scaled.Length; i++)
        {
            var spec = dropShadow.BaseShadows[i];
            var c = spec.Color;
            scaled[i] = spec with { Color = new Color((byte)Math.Round(c.A * factor), c.R, c.G, c.B) };
        }

        dropShadow.Shadows = scaled;
    }
}
