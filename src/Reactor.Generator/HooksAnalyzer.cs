using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Reactor.Generator;

/// <summary>
/// Hooks 纪律分析器（计划 §6.3）：
/// REACTOR_HOOK001 作用域外调用 hook；REACTOR_HOOK002 条件上下文调用 hook；
/// REACTOR_HOOK003 直调 [Composable] 函数（只许经生成 Render 转发）；
/// REACTOR_ELEM001 Element 派生类型声明可变成员。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HooksAnalyzer : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor Hook001 = new(
        "REACTOR_HOOK001", "Hook called outside a composable scope",
        "Hook '{0}' must be called unconditionally at the top level of a [Composable] function, a [ReactorHook] function, or an Element.Render override",
        "Reactor.Hooks", DiagnosticSeverity.Error, isEnabledByDefault: true);

    static readonly DiagnosticDescriptor Hook002 = new(
        "REACTOR_HOOK002", "Hook called in a conditional context",
        "Hook '{0}' must not be called inside a branch, loop, conditional expression, or after a conditional return",
        "Reactor.Hooks", DiagnosticSeverity.Error, isEnabledByDefault: true);

    static readonly DiagnosticDescriptor Hook003 = new(
        "REACTOR_HOOK003", "[Composable] function called directly",
        "'{0}' is a [Composable] builder and must only be invoked by its generated Element.Render, not called directly",
        "Reactor.Hooks", DiagnosticSeverity.Error, isEnabledByDefault: true);

    static readonly DiagnosticDescriptor Elem001 = new(
        "REACTOR_ELEM001", "Element types must not declare mutable members",
        "Element derived type '{0}' declares mutable member '{1}'; state belongs in hooks slots, elements are immutable snapshots",
        "Reactor.Elements", DiagnosticSeverity.Error, isEnabledByDefault: true);

    static readonly DiagnosticDescriptor Elem002 = new(
        "REACTOR_ELEM002", "Element types should not declare settable properties",
        "Element derived type '{0}' declares settable property '{1}'; prefer init-only properties",
        "Reactor.Elements", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    static readonly HashSet<string> HookNames = new()
    {
        "UseState", "UseMemo", "UseEffect", "UseSnapshotState", "UseAnimatable",
        "AnimateValueAsState", "UseTransition", "UseRef", "UseCompositionRef", "UseInteraction",
    };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Hook001, Hook002, Hook003, Elem001, Elem002);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
        context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
    }

    static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var target = invocation.TargetMethod;
        var isHook = IsHookCall(target);
        var isComposable = HasAttribute(target, "Reactor.Declarative.ComposableAttribute");
        if (!isHook && !isComposable)
            return;

        var syntax = invocation.Syntax;
        var model = invocation.SemanticModel;
        context.CancellationToken.ThrowIfCancellationRequested();

        // 找最近的成员边界(方法声明/局部函数/访问器/构造)与其符号
        SyntaxNode? boundary = null;
        IMethodSymbol? enclosing = null;
        var insideAnonymous = false;
        var insideLocal = false;
        foreach (var ancestor in syntax.Ancestors())
        {
            if (ancestor is AnonymousFunctionExpressionSyntax)
                insideAnonymous = true;
            if (ancestor is LocalFunctionStatementSyntax)
            {
                insideLocal = true;
                boundary = ancestor;
                enclosing = model.GetDeclaredSymbol((LocalFunctionStatementSyntax)ancestor);
                break;
            }
            if (ancestor is MethodDeclarationSyntax methodDecl)
            {
                boundary = ancestor;
                enclosing = model.GetDeclaredSymbol(methodDecl);
                break;
            }
            if (ancestor is AccessorDeclarationSyntax or ConstructorDeclarationSyntax)
            {
                boundary = ancestor;
                break;
            }
        }

        var location = syntax.GetLocation();

        // 直调禁令: [Composable] 函数只许生成 Render(或手写 Element.Render 转发)调用
        if (isComposable)
        {
            var callerOk = enclosing is not null
                && !insideAnonymous && !insideLocal
                && OverridesRender(enclosing);
            if (!callerOk)
                context.ReportDiagnostic(Diagnostic.Create(Hook003, location, target.Name));
            return;
        }

        // hook 调用: 作用域检查
        var scopeOk = enclosing is not null
            && !insideAnonymous && !insideLocal
            && IsHookScope(enclosing);
        if (!scopeOk)
        {
            context.ReportDiagnostic(Diagnostic.Create(Hook001, location, target.Name));
            return;
        }

        // 分支检查(语法启发式 v1)
        if (boundary is not null && IsInConditionalContext(syntax, boundary))
            context.ReportDiagnostic(Diagnostic.Create(Hook002, location, target.Name));
    }

    static bool IsHookCall(IMethodSymbol target)
    {
        var containing = target.ContainingType?.ToDisplayString();
        if (containing == "Reactor.Declarative.RenderContext" || containing == "Reactor.Declarative.Hooks")
            return HookNames.Contains(target.Name);
        return HasAttribute(target, "Reactor.Declarative.ReactorHookAttribute");
    }

    static bool HasAttribute(ISymbol symbol, string metadataName) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == metadataName);

    static bool OverridesRender(IMethodSymbol method)
    {
        for (var cur = method; cur is not null; cur = cur.OverriddenMethod)
        {
            var full = cur.ContainingType?.ToDisplayString() + "." + cur.Name;
            if (full == "Reactor.Declarative.Element.Render" ||
                full == "Reactor.Declarative.Component.Render")
                return true;
        }
        return false;
    }

    static bool IsHookScope(IMethodSymbol method)
    {
        if (HasAttribute(method, "Reactor.Declarative.ComposableAttribute") ||
            HasAttribute(method, "Reactor.Declarative.ReactorHookAttribute"))
            return true;

        var containing = method.ContainingType?.ToDisplayString();
        if (containing == "Reactor.Declarative.RenderContext" || containing == "Reactor.Declarative.Hooks")
            return true;

        // 旧 Component 基类的 hook 转发方法(过渡期): 本身即 hook 实现层
        if (containing == "Reactor.Declarative.Component" && HookNames.Contains(method.Name))
            return true;

        return OverridesRender(method);
    }

    static bool IsDescendantOf(SyntaxNode node, SyntaxNode ancestor) =>
        ancestor.Span.Contains(node.Span) && node.SyntaxTree == ancestor.SyntaxTree;

    static bool IsInConditionalContext(SyntaxNode invocation, SyntaxNode boundary)
    {
        foreach (var ancestor in invocation.Ancestors())
        {
            if (ancestor == boundary)
                break;
            switch (ancestor)
            {
                case IfStatementSyntax ifs:
                    if ((ifs.Statement is not null && IsDescendantOf(invocation, ifs.Statement)) ||
                        (ifs.Else?.Statement is { } elseStmt && IsDescendantOf(invocation, elseStmt)))
                        return true;
                    break;
                case SwitchSectionSyntax:
                case ForStatementSyntax:
                case ForEachStatementSyntax:
                case WhileStatementSyntax:
                case DoStatementSyntax:
                case CatchClauseSyntax:
                case TryStatementSyntax:
                    return true;
                case ConditionalExpressionSyntax cond:
                    if (IsDescendantOf(invocation, cond.WhenTrue) || IsDescendantOf(invocation, cond.WhenFalse))
                        return true;
                    break;
                case ConditionalAccessExpressionSyntax access:
                    if (access.WhenNotNull is not null && IsDescendantOf(invocation, access.WhenNotNull))
                        return true;
                    break;
                case BinaryExpressionSyntax bin
                    when bin.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression:
                    if (IsDescendantOf(invocation, bin.Right))
                        return true;
                    break;
            }
        }

        // 前置条件早退: 任一祖先块中, 本语句之前存在条件 return/throw
        foreach (var ancestor in invocation.Ancestors())
        {
            if (ancestor == boundary)
                break;
            if (ancestor is BlockSyntax block)
            {
                // 找出块内包含 invocation 的直接子语句
                StatementSyntax? containing = null;
                foreach (var stmt in block.Statements)
                {
                    if (IsDescendantOf(invocation, stmt) || stmt == invocation)
                    {
                        containing = stmt;
                        break;
                    }
                }
                if (containing is null)
                    continue;
                foreach (var stmt in block.Statements)
                {
                    if (stmt == containing)
                        break;
                    if (EndsWithExit(stmt))
                        return true;
                }
            }
        }

        return false;
    }

    static bool EndsWithExit(StatementSyntax stmt) => stmt switch
    {
        ReturnStatementSyntax or ThrowStatementSyntax => true,
        IfStatementSyntax ifs => BranchExits(ifs.Statement) || (ifs.Else?.Statement is { } e && BranchExits(e)),
        BlockSyntax block => block.Statements.Any(EndsWithExit),
        _ => false,
    };

    static bool BranchExits(StatementSyntax? stmt) => stmt is not null && EndsWithExit(stmt);

    static void AnalyzeType(SymbolAnalysisContext context)
    {
        if (context.Symbol is not INamedTypeSymbol type || type.TypeKind == TypeKind.Interface)
            return;

        var elementType = context.Compilation.GetTypeByMetadataName("Reactor.Declarative.Element");
        if (elementType is null)
            return;
        var derives = false;
        for (var t = type.BaseType; t is not null; t = t.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(t, elementType))
            {
                derives = true;
                break;
            }
        }
        if (!derives)
            return;

        foreach (var member in type.GetMembers())
        {
            if (member is IFieldSymbol field)
            {
                if (field.IsConst || field.IsReadOnly || field.IsImplicitlyDeclared)
                    continue;
                if (field.AssociatedSymbol is IPropertySymbol)
                    continue; // 自动属性后备字段由属性规则管
                context.ReportDiagnostic(Diagnostic.Create(
                    Elem001, field.Locations.FirstOrDefault(), type.Name, field.Name));
            }
            else if (member is IPropertySymbol prop && prop.SetMethod is { IsInitOnly: false } set)
            {
                // init-only 豁免; 普通 set 仅警告(过渡期存量)
                context.ReportDiagnostic(Diagnostic.Create(
                    Elem002, prop.Locations.FirstOrDefault(), type.Name, prop.Name));
            }
        }
    }
}

/// <summary>
/// 压制 <c>CA1707</c> 于 [Composable] 的 *_Render 方法名(框架命名约定)。
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ComposableNameSuppressor : DiagnosticSuppressor
{
    static readonly SuppressionDescriptor Rule = new(
        id: "REACTOR_SUP001",
        suppressedDiagnosticId: "CA1707",
        justification: "[Composable] *_Render methods use an underscore suffix by framework convention");

    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions => ImmutableArray.Create(Rule);

    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (var diag in context.ReportedDiagnostics)
        {
            if (diag.Id != "CA1707" || diag.Location.SourceTree is null)
                continue;

            var tree = diag.Location.SourceTree;
            var root = tree.GetRoot(context.CancellationToken);
            var node = root.FindNode(diag.Location.SourceSpan);
            var methodDecl = node.AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            if (methodDecl is null)
                continue;

            var model = context.GetSemanticModel(tree);
            if (model.GetDeclaredSymbol(methodDecl) is not IMethodSymbol method)
                continue;

            var composable = method.GetAttributes()
                .Any(a => a.AttributeClass?.ToDisplayString() == "Reactor.Declarative.ComposableAttribute");
            if (composable && method.Name.EndsWith("_Render", StringComparison.Ordinal))
                context.ReportSuppression(Suppression.Create(Rule, diag));
        }
    }
}
