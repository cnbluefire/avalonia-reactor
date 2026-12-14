using System.Collections.Generic;
using AvaloniaVector3D = Avalonia.Vector3D;
using Reactor.Core;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 单个节点的进/出过渡状态机（与具体合成器解耦）。
///
/// 一个节点可以挂多个 <see cref="EnterExitTransitionNode"/>：本框架允许入场与离场用不同规格
///（ContentDialog：进场缩放 250ms、退场 167ms，根淡入淡出 83ms 各一侧一个节点）。
/// 因此按“当前方向”逐个节点取对应侧与它自己的动画规格，绝不假设只有一个过渡节点。
/// </summary>
internal sealed class TransitionVisualSync
{
    private readonly VisualAnimationBinder _binder;

    private bool _enterPlayed;
    private bool _exitPlayed;

    /// <summary>是否正在播放离场（离场期间受影响通道无条件归动画所有）。</summary>
    public bool ExitPlaying => _exitPlayed;

    public TransitionVisualSync(VisualAnimationBinder binder) =>
        _binder = binder ?? throw new System.ArgumentNullException(nameof(binder));

    /// <summary>过渡状态机结果：是否处于过渡、受过渡接管的通道（同步其余通道时须跳过）。</summary>
    internal readonly record struct State(
        bool Active,
        bool AffectsOpacity,
        bool AffectsTranslation,
        bool AffectsScale);

    public State Update(
        Node node,
        IAnimatedVisual visual,
        float naturalOpacity,
        AvaloniaVector3D naturalTranslation,
        AvaloniaVector3D naturalScale)
    {
        var transitions = new List<EnterExitTransitionNode>(node.Modifiers.FindAll<EnterExitTransitionNode>());

        if (transitions.Count == 0)
        {
            _enterPlayed = false;
            _exitPlayed = false;
            return default;
        }

        var exiting = node.Exiting;
        if (exiting && !_exitPlayed)
        {
            foreach (var transition in transitions)
            {
                if (transition.Exit is { } exit)
                {
                    _exitPlayed |= _binder.PlayExit(
                        visual, exit, transition.Animation,
                        naturalOpacity, naturalTranslation, naturalScale);
                }
            }
        }
        else if (!exiting && _exitPlayed)
        {
            // 离场中复活：停播恢复自然值且不重放入场（_enterPlayed 置真防下一趟误重播）。
            _binder.StopAll(visual);
            _exitPlayed = false;
            _enterPlayed = true;
        }
        else if (!exiting && !_enterPlayed)
        {
            foreach (var transition in transitions)
            {
                if (transition.Enter is { } enter)
                {
                    _enterPlayed |= _binder.PlayEnter(
                        visual, enter, transition.Animation,
                        naturalOpacity, naturalTranslation, naturalScale);
                }
            }
        }

        var active = _enterPlayed || _exitPlayed;
        var affectsOpacity = false;
        var affectsTranslation = false;
        var affectsScale = false;
        if (active)
        {
            foreach (var transition in transitions)
            {
                // 只统计当前方向真正在播的那一侧：入场节点没有 Exit、退场节点没有 Enter，
                // 混在一起统计会把未接管通道误标为受过渡压制。
                var side = exiting ? transition.Exit : transition.Enter;
                if (side is null)
                    continue;

                var (opacityFactor, translationDelta, scaleFactor, scaleFactorY, _) =
                    VisualAnimationBinder.Accumulate(side, entering: !exiting);
                affectsOpacity |= opacityFactor is not null;
                affectsTranslation |= translationDelta != default;
                affectsScale |= scaleFactor != 1f || scaleFactorY != 1f;
            }
        }

        return new State(active, affectsOpacity, affectsTranslation, affectsScale);
    }
}
