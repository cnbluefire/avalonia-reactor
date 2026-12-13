using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Reactor.Generator;

/// <summary>
/// 函数组件生成器：扫描 [Composable] 静态函数, 为每个函数生成同容器内的嵌套 Element 记录类型。
/// 约定: 函数名必须以 <c>_Render</c> 结尾(剥后缀即类型名), 是 static、非泛型方法,
/// 位于 partial 命名类型内, 首参数可为 RenderContext(生成 Render 转发传入), 其余参数变属性。
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ComposableGenerator : IIncrementalGenerator
{
    static readonly DiagnosticDescriptor Gen001 = Desc("REACTOR_GEN001", "[Composable] method name must end with '_Render'");
    static readonly DiagnosticDescriptor Gen002 = Desc("REACTOR_GEN002", "[Composable] method must be static");
    static readonly DiagnosticDescriptor Gen003 = Desc("REACTOR_GEN003", "Generic [Composable] shapes are not supported");
    static readonly DiagnosticDescriptor Gen004 = Desc("REACTOR_GEN004", "Containing type must be declared partial");
    static readonly DiagnosticDescriptor Gen005 = Desc("REACTOR_GEN005", "[Composable] method must return Reactor.Declarative.Element");
    static readonly DiagnosticDescriptor Gen006 = Desc("REACTOR_GEN006", "Unsupported parameter shape (ref/out/in is not supported)");
    static readonly DiagnosticDescriptor Gen007 = Desc("REACTOR_GEN007", "Duplicate generated element type name in the same containing type");
    static readonly DiagnosticDescriptor Gen008 = Desc("REACTOR_GEN008", "Unsupported parameter default value shape");
    static readonly DiagnosticDescriptor Gen009 = Desc("REACTOR_GEN009", "Parameter name collides with a reserved member name");

    static DiagnosticDescriptor Desc(string id, string title) => new(
        id, title, title + ": '{0}'", "Reactor.Generator", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var candidates = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                "Reactor.Declarative.ComposableAttribute",
                static (node, _) => node is MethodDeclarationSyntax,
                static (ctx, _) => Extract(ctx))
            .Collect();

        context.RegisterSourceOutput(candidates, static (spc, models) => Emit(spc, models));
    }

    static Candidate Extract(GeneratorAttributeSyntaxContext ctx)
    {
        var method = (IMethodSymbol)ctx.TargetSymbol;
        var decl = (MethodDeclarationSyntax)ctx.TargetNode;
        var compilation = ctx.SemanticModel.Compilation;
        Location ErrorLoc(string id) => id == "REACTOR_GEN001" ? decl.Identifier.GetLocation() : decl.GetLocation();
        Candidate Fail(string id, string arg) => new(null, id, ImmutableArray.Create(arg), ErrorLoc(id));

        // GEN001: 命名约定
        const string suffix = "_Render";
        if (!method.Name.EndsWith(suffix, StringComparison.Ordinal) || method.Name.Length <= suffix.Length)
            return Fail("REACTOR_GEN001", method.Name);

        // GEN002: static
        if (!method.IsStatic)
            return Fail("REACTOR_GEN002", method.Name);

        // GEN003: 泛型方法或泛型容器(含嵌套)
        if (method.IsGenericMethod)
            return Fail("REACTOR_GEN003", method.Name);
        for (var t = method.ContainingType; t is not null; t = t.ContainingType)
        {
            if (t.TypeParameters.Length > 0)
                return Fail("REACTOR_GEN003", method.Name);
        }

        if (method.ContainingType is null)
            return Fail("REACTOR_GEN003", method.Name);

        // GEN004: 容器链 partial
        for (var t = method.ContainingType; t is not null; t = t.ContainingType)
        {
            foreach (var syntaxRef in t.DeclaringSyntaxReferences)
            {
                if (syntaxRef.GetSyntax() is TypeDeclarationSyntax typeDecl &&
                    !typeDecl.Modifiers.Any(SyntaxKind.PartialKeyword))
                    return Fail("REACTOR_GEN004", t.Name);
            }
        }

        // GEN005: 返回类型
        var elementType = compilation.GetTypeByMetadataName("Reactor.Declarative.Element")!;
        var renderContextType = compilation.GetTypeByMetadataName("Reactor.Declarative.RenderContext")!;
        if (!SymbolEqualityComparer.Default.Equals(
                method.ReturnType.WithNullableAnnotation(NullableAnnotation.NotAnnotated), elementType))
            return Fail("REACTOR_GEN005", method.Name);

        // 参数
        var componentName = method.Name.Substring(0, method.Name.Length - suffix.Length);
        var hasCtx = false;
        var parms = ImmutableArray.CreateBuilder<ParamModel>();
        for (int i = 0; i < method.Parameters.Length; i++)
        {
            var p = method.Parameters[i];
            if (i == 0 && SymbolEqualityComparer.Default.Equals(p.Type, renderContextType))
            {
                hasCtx = true;
                continue;
            }

            if (p.RefKind != RefKind.None)
                return Fail("REACTOR_GEN006", p.Name);

            var propName = PropName(p.Name).TrimStart('@');
            if (ReservedMemberNames.Contains(propName) || propName == componentName)
                return Fail("REACTOR_GEN009", p.Name);

            if (!TryFormatDefault(p, out var defaultText))
                return Fail("REACTOR_GEN008", p.Name);

            parms.Add(new ParamModel(
                PropName(p.Name),
                p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat
                    .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier)),
                p.Type.TypeKind == TypeKind.Delegate,
                IsElementCollection(p.Type, elementType, compilation),
                defaultText));
        }

        // 容器链(最外层在前)
        var chain = new List<ContainingModel>();
        for (var t = method.ContainingType; t is not null; t = t.ContainingType)
        {
            chain.Add(new ContainingModel(
                t.Name,
                t.IsRecord ? "record" : t.TypeKind == TypeKind.Struct ? "struct" : t.TypeKind == TypeKind.Interface ? "interface" : "class",
                t.IsStatic,
                AccessibilityKeyword(t.DeclaredAccessibility)));
        }
        chain.Reverse();

        var ns = method.ContainingNamespace is { IsGlobalNamespace: false } n
            ? n.ToDisplayString()
            : "";
        var hint = (ns.Length > 0 ? ns + "." : "") +
            string.Join(".", chain.Select(c => c.Name)) + "." + componentName + ".g.cs";

        var model = new BuilderModel(
            componentName,
            method.Name,
            ns,
            AccessibilityKeyword(method.DeclaredAccessibility),
            hasCtx,
            parms.ToImmutable(),
            chain.ToImmutableArray(),
            hint);
        return new Candidate(model, null, ImmutableArray<string>.Empty, decl.GetLocation());
    }

    static bool IsElementCollection(ITypeSymbol type, INamedTypeSymbol elementType, Compilation compilation)
    {
        // 任意 IEnumerable<T>(数组视为集合; string 除外——其序比无意义且逐字比较贵)
        if (type is IArrayTypeSymbol)
            return true;
        if (type is not INamedTypeSymbol named || named.SpecialType == SpecialType.System_String)
            return false;
        var enumerableDef = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1")!;
        bool Matches(INamedTypeSymbol t) =>
            SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, enumerableDef)
            && t.TypeArguments.Length == 1;
        return Matches(named) || named.AllInterfaces.Any(Matches);
    }

    static bool TryFormatDefault(IParameterSymbol p, out string? text)
    {
        text = null;
        if (!p.HasExplicitDefaultValue)
            return true;

        var v = p.ExplicitDefaultValue;
        if (p.Type.TypeKind == TypeKind.Enum)
        {
            // 枚举默认值装箱后是底层整数, 必须显式转回枚举类型(裸整数不能作默认参数)
            text = v is null
                ? "default"
                : $"({p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}){Convert.ToInt64(v, CultureInfo.InvariantCulture)}";
            return true;
        }

        switch (v)
        {
            case null:
                text = "default";
                return true;
            case bool b:
                text = b ? "true" : "false";
                return true;
            case string s:
                text = SymbolDisplay.FormatLiteral(s, quote: true);
                return true;
            case char ch:
                text = SymbolDisplay.FormatLiteral(ch, quote: true);
                return true;
            case float f:
                if (float.IsNaN(f)) text = "global::System.Single.NaN";
                else if (float.IsPositiveInfinity(f)) text = "global::System.Single.PositiveInfinity";
                else if (float.IsNegativeInfinity(f)) text = "global::System.Single.NegativeInfinity";
                else text = f.ToString("R", CultureInfo.InvariantCulture) + "F";
                return true;
            case double d:
                if (double.IsNaN(d)) text = "global::System.Double.NaN";
                else if (double.IsPositiveInfinity(d)) text = "global::System.Double.PositiveInfinity";
                else if (double.IsNegativeInfinity(d)) text = "global::System.Double.NegativeInfinity";
                else text = d.ToString("R", CultureInfo.InvariantCulture);
                return true;
            case decimal m:
                text = m.ToString(CultureInfo.InvariantCulture) + "M";
                return true;
            case sbyte or byte or short or ushort or int or uint or long or ulong:
                text = Convert.ToString(v, CultureInfo.InvariantCulture);
                return true;
            case Enum e:
                var enumType = p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                text = $"(global::{enumType.TrimStart()} )".TrimEnd(')');
                text = $"({p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}){Convert.ToInt64(v, CultureInfo.InvariantCulture)}";
                return true;
            default:
                return false;
        }
    }

    static readonly HashSet<string> ReservedMemberNames = new()
    {
        "Modifier", "Key", "Render",
    };

    static string PropName(string paramName)
    {
        var trimmed = paramName.TrimStart('_');
        if (trimmed.Length == 0)
            return paramName;
        var name = char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
        return SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;
    }

    static string AccessibilityKeyword(Accessibility a) => a switch
    {
        Accessibility.Public => "public",
        Accessibility.Internal => "internal",
        Accessibility.Private => "private",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "internal",
    };

    static void Emit(SourceProductionContext spc, ImmutableArray<Candidate> candidates)
    {
        var valid = new List<BuilderModel>();
        foreach (var c in candidates)
        {
            if (c.Model is null)
            {
                spc.ReportDiagnostic(Diagnostic.Create(
                    DescriptorFor(c.ErrorId!), c.Location!, c.ErrorArgs.ToArray()));
            }
            else
            {
                valid.Add(c.Model);
            }
        }

        // 重名诊断: 同容器同生成类型名多于一个时整组跳过
        var groups = valid.GroupBy(m => m.GroupKey);
        foreach (var group in groups)
        {
            var list = group.ToList();
            if (list.Count > 1)
            {
                foreach (var m in list)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Gen007, m.Location!, m.ComponentName));
                }
                continue;
            }

            EmitOne(spc, list[0]);
        }
    }

    static DiagnosticDescriptor DescriptorFor(string id) => id switch
    {
        "REACTOR_GEN001" => Gen001,
        "REACTOR_GEN002" => Gen002,
        "REACTOR_GEN003" => Gen003,
        "REACTOR_GEN004" => Gen004,
        "REACTOR_GEN005" => Gen005,
        "REACTOR_GEN006" => Gen006,
        "REACTOR_GEN007" => Gen007,
        "REACTOR_GEN009" => Gen009,
        _ => Gen008,
    };

    static void EmitOne(SourceProductionContext spc, BuilderModel m)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        if (m.Namespace.Length > 0)
        {
            sb.AppendLine($"namespace {m.Namespace};");
            sb.AppendLine();
        }

        var indent = "";
        foreach (var c in m.Chain)
        {
            sb.AppendLine($"{indent}{c.Accessibility}{(c.IsStatic ? " static" : "")} partial {c.KindKeyword} {c.Name}");
            sb.AppendLine($"{indent}{{");
            indent += "    ";
        }

        var builderPath = "global::" +
            (m.Namespace.Length > 0 ? m.Namespace + "." : "") +
            string.Join(".", m.Chain.Select(c => c.Name)) + "." + m.MethodName;

        sb.AppendLine($"{indent}[global::Reactor.Declarative.RenderImplementation(nameof({builderPath}))]");
        sb.AppendLine($"{indent}[global::System.CodeDom.Compiler.GeneratedCode(\"Reactor.Generator\", \"1.0.0\")]");
        var paramList = string.Join(", ",
            m.Params.Select(p => $"{p.TypeDisplay} {p.PropName}" + (p.DefaultText is { } d ? $" = {d}" : "")));
        // 能力走接口：可组合恒实现；含委托参数加携带委托标记；含委托/集合参数加树同步判等接口（显式实现，不上公开面）。
        var interfaces = new List<string> { "global::Reactor.Declarative.IComposableElement" };
        if (m.Params.Any(p => p.IsDelegate))
            interfaces.Add("global::Reactor.Declarative.IHasDelegatesElement");
        if (m.Params.Any(p => p.IsDelegate || p.IsCollection))
            interfaces.Add("global::Reactor.Declarative.ITreeMatchableElement");
        sb.AppendLine($"{indent}{m.Accessibility} sealed record {m.ComponentName}({paramList}) : global::Reactor.Declarative.Element, {string.Join(", ", interfaces)}");
        sb.AppendLine($"{indent}{{");
        var bodyIndent = indent + "    ";

        sb.AppendLine();

        var forwardArgs = new List<string>();
        if (m.HasCtx)
            forwardArgs.Add("ctx");
        forwardArgs.AddRange(m.Params.Select(p => p.PropName.TrimStart('@')));
        sb.AppendLine($"{bodyIndent}public override global::Reactor.Declarative.Element? Render(global::Reactor.Declarative.RenderContext ctx)");
        sb.AppendLine($"{bodyIndent}    => {m.MethodName}({string.Join(", ", forwardArgs)});");

        // MatchesInTree: 委托或集合参数存在时发射(无则默认记录相等即可)
        if (m.Params.Any(p => p.IsDelegate || p.IsCollection))
        {
            sb.AppendLine();
            string comparisons;
            if (m.Params.Any(p => p.IsCollection))
            {
                var parts = m.Params.Select(p => p.IsCollection
                    ? $"({p.PropName} is null ? o.{p.PropName} is null : o.{p.PropName} is not null && global::System.Linq.Enumerable.SequenceEqual({p.PropName}, o.{p.PropName}))"
                    : $"global::System.Collections.Generic.EqualityComparer<{p.TypeDisplay}>.Default.Equals({p.PropName}, o.{p.PropName})");
                comparisons = string.Join("\n" + bodyIndent + "    && ", parts);
                sb.AppendLine($"{bodyIndent}bool global::Reactor.Declarative.ITreeMatchableElement.MatchesInTree(global::Reactor.Declarative.Element other)");
                sb.AppendLine($"{bodyIndent}    => other is {m.ComponentName} o");
                sb.AppendLine($"{bodyIndent}    && {comparisons};");
            }
            else if (m.Params.Length == 1)
            {
                // 单参数不能拼 1 元组（(x,) 非法语法），走 EqualityComparer 比较。
                var p = m.Params[0];
                sb.AppendLine($"{bodyIndent}bool global::Reactor.Declarative.ITreeMatchableElement.MatchesInTree(global::Reactor.Declarative.Element other)");
                sb.AppendLine($"{bodyIndent}    => other is {m.ComponentName} o && global::System.Collections.Generic.EqualityComparer<{p.TypeDisplay}>.Default.Equals({p.PropName}, o.{p.PropName});");
            }
            else
            {
                var mine = string.Join(", ", m.Params.Select(p => p.PropName));
                var theirs = string.Join(", ", m.Params.Select(p => "o." + p.PropName));
                sb.AppendLine($"{bodyIndent}bool global::Reactor.Declarative.ITreeMatchableElement.MatchesInTree(global::Reactor.Declarative.Element other)");
                sb.AppendLine($"{bodyIndent}    => other is {m.ComponentName} o && ({mine}).Equals(({theirs}));");
            }
        }

        sb.AppendLine($"{indent}}}");
        for (int i = m.Chain.Length - 1; i >= 0; i--)
        {
            indent = indent.Substring(0, indent.Length - 4);
            sb.AppendLine($"{indent}}}");
        }

        spc.AddSource(m.HintName, sb.ToString());
    }

    internal readonly record struct ParamModel(
        string PropName, string TypeDisplay, bool IsDelegate, bool IsCollection, string? DefaultText);

    internal readonly record struct ContainingModel(
        string Name, string KindKeyword, bool IsStatic, string Accessibility);

    internal sealed class BuilderModel : IEquatable<BuilderModel>
    {
        internal BuilderModel(
            string componentName, string methodName, string ns, string accessibility,
            bool hasCtx, ImmutableArray<ParamModel> parms,
            ImmutableArray<ContainingModel> chain, string hintName)
        {
            ComponentName = componentName;
            MethodName = methodName;
            Namespace = ns;
            Accessibility = accessibility;
            HasCtx = hasCtx;
            Params = parms;
            Chain = chain;
            HintName = hintName;
        }

        public string ComponentName { get; }
        public string MethodName { get; }
        public string Namespace { get; }
        public string Accessibility { get; }
        public bool HasCtx { get; }
        public ImmutableArray<ParamModel> Params { get; }
        public ImmutableArray<ContainingModel> Chain { get; }
        public string HintName { get; }
        public Location? Location { get; internal set; }

        public string GroupKey =>
            Namespace + "|" + string.Join(".", Chain.Select(c => c.Name)) + "|" + ComponentName;

        public bool Equals(BuilderModel? other) =>
            other is not null
            && ComponentName == other.ComponentName
            && MethodName == other.MethodName
            && Namespace == other.Namespace
            && Accessibility == other.Accessibility
            && HasCtx == other.HasCtx
            && Params.SequenceEqual(other.Params)
            && Chain.SequenceEqual(other.Chain)
            && HintName == other.HintName;

        public override bool Equals(object? obj) => Equals(obj as BuilderModel);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = ComponentName.GetHashCode() * 31 + MethodName.GetHashCode();
                h = h * 31 + Namespace.GetHashCode();
                h = h * 31 + HasCtx.GetHashCode();
                foreach (var p in Params) h = h * 31 + p.GetHashCode();
                foreach (var c in Chain) h = h * 31 + c.GetHashCode();
                return h;
            }
        }
    }

    internal sealed class Candidate : IEquatable<Candidate>
    {
        internal Candidate(BuilderModel? model, string? errorId, ImmutableArray<string> errorArgs, Location? location)
        {
            Model = model;
            ErrorId = errorId;
            ErrorArgs = errorArgs;
            Location = location;
            if (model is not null)
                model.Location = location;
        }

        public BuilderModel? Model { get; }
        public string? ErrorId { get; }
        public ImmutableArray<string> ErrorArgs { get; }
        public Location? Location { get; }

        public bool Equals(Candidate? other) =>
            other is not null
            && Equals(Model, other.Model)
            && ErrorId == other.ErrorId
            && ErrorArgs.SequenceEqual(other.ErrorArgs);

        public override bool Equals(object? obj) => Equals(obj as Candidate);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Model?.GetHashCode() ?? 0;
                h = h * 31 + (ErrorId?.GetHashCode() ?? 0);
                foreach (var a in ErrorArgs) h = h * 31 + a.GetHashCode();
                return h;
            }
        }
    }
}
