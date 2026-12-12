namespace Reactor.Declarative;

/// <summary>
/// 把静态方法标记为函数组件的渲染体（生成器据此生成同容器内的嵌套 Element 类型）。
/// 约束（生成器强制）：方法名须以 <c>_Render</c> 后缀结尾（剥后缀即生成类型名）、
/// 方法须为 static、所在类型须 partial 且为命名类型；函数体内 hooks 必须无条件调用，
/// 且只能经生成的 Element 类型展开被框架调用，禁止在用户代码里直调。
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ComposableAttribute : System.Attribute;

/// <summary>
/// 把静态方法标记为自定义 Hook 函数：其内部可以调用框架 hooks，
/// 自身被调用时和 hook 调用点受同样的无条件约束（见分析器规则）。
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ReactorHookAttribute : System.Attribute;

/// <summary>
/// 标记在生成 Element 类型头部的机读链接：值是生成该类型的
/// <c>[Composable]</c> 函数（用 nameof 引用以便 F12 跳转与编译期校验）。
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class RenderImplementationAttribute(string builderMethod) : System.Attribute
{
    /// <summary>实现该类型 Render 的函数名（nameof 表达式求值后的简单名）。</summary>
    public string BuilderMethod { get; } = builderMethod;
}
