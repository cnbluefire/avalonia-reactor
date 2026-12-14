namespace Reactor.Declarative;

/// <summary>
/// 把静态方法标记为函数组件的渲染体（生成器据此生成 Element 类型，落点见 GeneratedElementOptions）。
/// 约束（生成器强制）：方法名须以 <c>_Render</c> 后缀结尾（剥后缀即生成类型名）、
/// 方法须为 static、所在类型须为命名类型（SameClass 落点时须 partial）；函数体内 hooks 必须无条件调用，
/// 且只能经生成的 Element 类型展开被框架调用，禁止在用户代码里直调。
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ComposableAttribute : System.Attribute;

/// <summary>
/// 把静态方法标记为自定义 Hook 函数：其内部可以调用框架 hooks，
/// 自身被调用时和 hook 调用点受同样的无条件约束（见分析器规则）。
/// 框架内建 hooks（<c>RenderContext</c>/<c>Hooks</c> 上的 Use* 方法）同样标注本特性——
/// 分析器统一按此特性识别 hook 调用与 hook 作用域，不再按类型/方法名硬编码。
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ReactorHookAttribute : System.Attribute;

/// <summary>生成 Element 类型的落点（生成器据此选择生成命名空间/容器）。</summary>
public enum GeneratedElementLocation
{
    /// <summary>与 _Render 方法同命名空间（顶级类型）。默认行为。</summary>
    SameNamespace = 0,

    /// <summary>嵌套进 _Render 方法所在类（该类须 partial，否则生成器报错）。</summary>
    SameClass = 1,

    /// <summary>指定自定义命名空间（<see cref="GeneratedElementOptionsAttribute.CustomNamespace"/> 必填且须合法，否则生成器报错）。</summary>
    CustomNamespace = 2,
}

/// <summary>
/// 控制 [Composable] 生成 Element 的落点。优先级：本特性 &gt; csproj 属性
/// （<c>ReactorGeneratedElementLocation</c> / <c>ReactorGeneratedElementCustomNamespace</c>）&gt; 默认
/// （<see cref="GeneratedElementLocation.SameNamespace"/>、空命名空间）。
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class GeneratedElementOptionsAttribute : System.Attribute
{
    /// <summary>生成落点（未写定时按 csproj 属性/默认解析）。</summary>
    public GeneratedElementLocation Location { get; set; }

    /// <summary>自定义命名空间（仅 <see cref="GeneratedElementLocation.CustomNamespace"/> 时有意义）。</summary>
    public string? CustomNamespace { get; set; }
}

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
