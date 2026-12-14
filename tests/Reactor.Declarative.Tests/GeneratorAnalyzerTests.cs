using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Reactor.Generator;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>
/// 生成器与分析器的内存编译测试：命名强制、嵌套类型发射、hooks 分支/直调诊断。
/// </summary>
public sealed class GeneratorAnalyzerTests
{
    static Compilation Compile(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview));
        var refs = new List<MetadataReference>();
        var tpa = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        foreach (var p in tpa.Split(Path.PathSeparator))
            refs.Add(MetadataReference.CreateFromFile(p));
        refs.Add(MetadataReference.CreateFromFile(typeof(Element).Assembly.Location));
        return CSharpCompilation.Create("TestGenAssembly", [tree], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    static GeneratorDriverRunResult RunGenerator(string source, out ImmutableArray<Diagnostic> driverDiags)
    {
        var compilation = Compile(source);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ComposableGenerator().AsSourceGenerator()],
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out driverDiags);
        return driver.GetRunResult();
    }

    [Fact]
    public void Generator_EmitsNestedElementRecord()
    {
        var result = RunGenerator("""
            using Reactor.Core;
            using Reactor.Declarative;

            public static partial class Widgets
            {
                [Composable]
                public static Element Button_Render(RenderContext ctx, string text, bool enabled = true)
                {
                    var (count, _) = ctx.UseState(0);
                    return new Box { Children = [new Text { Value = text + count }] };
                }
            }
            """, out var diags);

        Assert.DoesNotContain(diags, d => d.Severity == DiagnosticSeverity.Error);
        var generated = Assert.Single(result.GeneratedTrees).GetText().ToString();
        Assert.Contains("record Button(", generated);
        Assert.Contains("RenderImplementation", generated);
        Assert.Contains("IComposableElement", generated);
        Assert.Contains("Button_Render(ctx, Text, Enabled)", generated);
    }

    [Fact]
    public void Generator_MissingRenderSuffix_IsError()
    {
        var result = RunGenerator("""
            using Reactor.Core;
            using Reactor.Declarative;

            public static partial class Widgets
            {
                [Composable]
                public static Element Button(RenderContext ctx) => new Box();
            }
            """, out var diags);

        Assert.Empty(result.GeneratedTrees);
        Assert.Contains(diags, d => d.Id == "REACTOR_GEN001" && d.Severity == DiagnosticSeverity.Error);
    }

    static async Task<ImmutableArray<Diagnostic>> Analyze(string source)
    {
        var compilation = Compile(source);
        var withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new HooksAnalyzer()));
        return await withAnalyzers.GetAnalyzerDiagnosticsAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Analyzer_FlagsConditionalHook()
    {
        var diags = await Analyze("""
            using Reactor.Core;
            using Reactor.Declarative;

            public static partial class Widgets
            {
                [Composable]
                public static Element Button_Render(RenderContext ctx, bool flag)
                {
                    if (flag)
                    {
                        _ = ctx.UseState(0);
                    }
                    return new Box();
                }
            }
            """);

        Assert.Contains(diags, d => d.Id == "REACTOR_HOOK002");
    }

    /// <summary>自定义 [ReactorHook]：条件上下文调用被标记（HOOK002），且其内部调内建 hook 不报作用域错误；
    /// 无条件顶层调用不报。</summary>
    [Fact]
    public async Task Analyzer_CustomHook_ConditionalCallFlagged_ScopeOk()
    {
        var diags = await Analyze("""
            using Reactor.Core;
            using Reactor.Declarative;

            public static partial class Widgets
            {
                [ReactorHook]
                public static int UseCustom(RenderContext ctx)
                {
                    var (value, _) = ctx.UseState(0);
                    return value;
                }

                [Composable]
                public static Element Button_Render(RenderContext ctx, bool flag)
                {
                    _ = UseCustom(ctx);
                    if (flag)
                    {
                        _ = UseCustom(ctx);
                    }
                    return new Box();
                }
            }
            """);

        // 恰一次条件调用标记（无条件那次不报，自定义 hook 内的 UseState 不报作用域）。
        Assert.Single(diags.Where(d => d.Id == "REACTOR_HOOK002"));
        Assert.DoesNotContain(diags, d => d.Id == "REACTOR_HOOK001");
    }

    /// <summary>未标注 [ReactorHook] 的方法即便名为 UseState 也不按 hook 处理（旧硬编码名单已删，
    /// 识别只看特性）：其条件调用不报 HOOK002。</summary>
    [Fact]
    public async Task Analyzer_UnannotatedUseStateName_NotTreatedAsHook()
    {
        var diags = await Analyze("""
            using Reactor.Core;
            using Reactor.Declarative;

            public sealed class FakeCtx
            {
                public int UseState() => 0;
            }

            public static partial class Widgets
            {
                [Composable]
                public static Element Button_Render(RenderContext ctx, bool flag)
                {
                    if (flag)
                    {
                        _ = new FakeCtx().UseState();
                    }
                    return new Box();
                }
            }
            """);

        Assert.DoesNotContain(diags, d => d.Id is "REACTOR_HOOK001" or "REACTOR_HOOK002");
    }

    /// <summary>[ReactorHook] 在作用域外（普通静态方法）被调用 → HOOK001。</summary>
    [Fact]
    public async Task Analyzer_CustomHookOutsideScope_Flagged()
    {
        var diags = await Analyze("""
            using Reactor.Core;
            using Reactor.Declarative;

            public static partial class Widgets
            {
                [ReactorHook]
                public static int UseCustom(RenderContext ctx) => ctx.UseState(0).Value;

                public static int Plain(RenderContext ctx) => UseCustom(ctx);
            }
            """);

        Assert.Contains(diags, d => d.Id == "REACTOR_HOOK001");
    }

    [Fact]
    public async Task Analyzer_FlagsDirectComposableCall()
    {
        var diags = await Analyze("""
            using Reactor.Core;
            using Reactor.Declarative;

            public static partial class Widgets
            {
                [Composable]
                public static Element Button_Render(RenderContext ctx) => new Box();

                public static Element Caller(RenderContext ctx) => Button_Render(ctx);
            }
            """);

        Assert.Contains(diags, d => d.Id == "REACTOR_HOOK003");
    }
}
