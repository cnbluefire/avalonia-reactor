namespace Reactor.Core;

/// <summary>
/// 嵌套滚动连接（对应 Compose 的 <c>NestedScrollConnection</c>，接口在 compose-ui 的
/// nestedscroll 包）：挂到某个滚动容器上，在该容器的逻辑滚动（performScroll）前后拦截增量——
/// 前置可先行消费（阻挡/分流本次滚动），后置可消费剩余量（到界后的收尾，如折叠头收起），
/// 飞行同理可前置拦截速度、后置消费被边界截断的剩余速度。
///
/// 与 Compose 的差异（适配本框架模型，均为有意）：其一，Compose 的连接挂在任意布局节点上、
/// 经调度器沿祖先链传递；本框架的连接挂在滚动容器自身（元素上的 NestedScrollConnection 属性），
/// 回调即包裹该容器自己的逻辑滚动——等价于连接紧贴在该滚动器外侧一层的用法；
/// 其二，量纲是一维像素/像素每秒（沿容器滚动轴、偏移增大为正），不是 Compose 的二维 Offset/Velocity；
/// 其三，来源用本框架既有的 <see cref="NestedScrollSource"/>：UserInput 对应 Compose 的 UserInput
/// （现行 Compose 已改名，含拖动；其 Drag 旧名同义），Wheel 是本框架按来源拆出的滚轮值
/// （Compose 把滚轮并入 UserInput），Fling 只出现在越界效果内部、连接回调收不到。
/// 程序化滚动（ScrollTo/ScrollToItem/滚动条）不经连接（Compose 对应 SideEffect 来源，本框架不派发）。
/// 鼠标整数格滚轮的速度脉冲路径不经连接（见 ScrollBehavior 说明）。
/// </summary>
public interface INestedScrollConnection
{
    /// <summary>
    /// 前置滚动：容器逻辑滚动之前调用。返回本次要先行消费的增量（须与 available 同号、不得超过其幅值，
    /// 越界部分会被钳制）；返回 available 即完全拦截本次滚动。
    /// </summary>
    float OnPreScroll(float availableDelta, NestedScrollSource source) => 0f;

    /// <summary>
    /// 后置滚动：容器逻辑滚动之后调用，availableDelta 是未被逻辑滚动消费的剩余量。
    /// 返回要消费的剩余量（同上钳制口径）；消费后事件视为已消费、越界回弹不再触发。
    /// </summary>
    float OnPostScroll(float consumedDelta, float availableDelta, NestedScrollSource source) => 0f;

    /// <summary>前置飞行：松手飞行之前调用，返回要拦截的速度（同号钳制口径）；返回 available 即不飞行。</summary>
    float OnPreFling(float availableVelocity) => 0f;

    /// <summary>
    /// 后置飞行：容器飞行派发时以投影计算的消费量调用（本框架飞行落点当场可算，故在派发时报告，
    /// 非 Compose 的“飞行结束后”时机），availableVelocity 是被边界截断的剩余速度；
    /// 返回要消费的剩余速度，其余部分照旧链式交给最近的滚动祖先（无祖先时由越界效果吸收的口径不变）。
    /// </summary>
    float OnPostFling(float consumedVelocity, float availableVelocity) => 0f;
}
