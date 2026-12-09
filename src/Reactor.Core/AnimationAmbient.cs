using System;
using System.Threading;
using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 环境动画事务（对应 SwiftUI 的 <c>withAnimation</c> / 微软 Reactor 的
/// <c>AnimationScope.WithAnimation</c>）：在一段代码内标记“这次状态变更用这条动画规格”。
/// 状态由 <c>UseState</c> setter 写下时捕获当前环境规格，下一轮渲染的声明式动画
/// （<c>AnimateValueAsState</c>）优先使用该规格而不是声明处规格。
/// 事务只影响经 setter 捕获的变更；嵌套时内层覆盖外层，退出后恢复外层。
/// 以 <see cref="AsyncLocal{T}"/> 传递，随执行上下文跨 await 与调度跳板流动。
/// </summary>
public static class AnimationAmbient
{
    private static readonly AsyncLocal<AnimationSpec<float>?> _current = new();
    private static readonly AsyncLocal<int> _depth = new();

    /// <summary>当前环境规格；不在事务内时为 null。</summary>
    public static AnimationSpec<float>? Current => _depth.Value > 0 ? _current.Value : null;

    /// <summary>在事务内执行动作：期间的状态写入会捕获 <paramref name="spec"/>。</summary>
    public static void WithAnimation(AnimationSpec<float>? spec, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var previous = _current.Value;
        var previousDepth = _depth.Value;
        _current.Value = spec;
        _depth.Value = previousDepth + 1;
        try
        {
            action();
        }
        finally
        {
            _current.Value = previous;
            _depth.Value = previousDepth;
        }
    }

    /// <summary>异步版事务：动作的 await 链全程处于事务内。</summary>
    public static async Task WithAnimationAsync(AnimationSpec<float>? spec, Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var previous = _current.Value;
        var previousDepth = _depth.Value;
        _current.Value = spec;
        _depth.Value = previousDepth + 1;
        try
        {
            await action();
        }
        finally
        {
            _current.Value = previous;
            _depth.Value = previousDepth;
        }
    }

    /// <summary>setter 写下时捕获当前环境规格（不在事务内时为 null）。</summary>
    internal static AnimationSpec<float>? Capture() => _depth.Value > 0 ? _current.Value : null;
}
