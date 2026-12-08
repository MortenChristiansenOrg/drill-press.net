using DrillPress;
using DrillPress.Testing;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DrillPress.UnitTests.RuleAuthoring.Queries;

public sealed class CodeBodyTests
{
    [Theory]
    [InlineData("void M() { }", 1)]
    [InlineData("void M() { if (a) { } else if (b) { } else { } }", 3)]
    [InlineData(
        "void M() { while (a) { } do { } while (a); for (;;) { break; } for (var n = 0; n < 1; n++) { } foreach (var c in s!) { } }",
        5
    )]
    [InlineData("int M() => a && b || c ? 1 : 0;", 4)]
    [InlineData("void M() { var length = s?.Length ?? 0; s ??= \"\"; }", 4)]
    [InlineData(
        "void M() { switch (i) { case 1: case 2: break; case int n when n > 5: break; case var other when other < 0: break; default: break; } }",
        6
    )]
    [InlineData(
        "int M() => i switch { 1 or 2 => 0, > 5 and < 9 => 1, var v when v < 0 => 2, _ => 3 };",
        6
    )]
    [InlineData(
        "void M() { try { } catch (System.ArgumentException) when (a) { } catch { } finally { } }",
        4
    )]
    [InlineData(
        "void M() { System.Func<bool> f = () => a && b; bool L() => a || b; if (a) { } }",
        2
    )]
    [InlineData("System.Func<int, int> M() => x => x < 0 ? -x : x;", 1)]
    [InlineData("int M() => i switch { (var x) => x };", 1)]
    [InlineData("int M() { switch (i) { case (_): return 0; } }", 1)]
    public void Cyclomatic_complexity_counts_decisions_plus_one(string method, int expected)
    {
        var body = Body(method, NestedFunctions.Include);

        var complexity = body.CyclomaticComplexity;

        Assert.Equal(expected, complexity);
    }

    [Fact]
    public void Nested_functions_have_their_own_cyclomatic_complexity()
    {
        var body = Body("void M() { System.Func<bool> f = () => a && b || c; }");

        var complexities = body.NestedBodies().Select(nested => nested.CyclomaticComplexity);

        Assert.Equal([3], complexities);
    }

    [Theory]
    [InlineData("void M() { }", 0)]
    [InlineData("void M() { if (a) { } else if (b) { } else { } }", 3)]
    [InlineData("void M() { if (a) { for (;;) { if (b) { } } } }", 6)]
    [InlineData("void M() { if (a) { } else { if (b) { } } }", 4)]
    [InlineData("void M() { if (a && b && c || d || e && f) { } }", 4)]
    [InlineData("bool M() => a && b && (c && d);", 1)]
    [InlineData("bool M() => (a && b) && c;", 1)]
    [InlineData("bool M() => a || b && c || d;", 3)]
    [InlineData("bool M() => i is 1 or > 3 and < 8 or 10;", 3)]
    [InlineData("bool M() => a && F(b && c); static bool F(bool value) => value;", 2)]
    [InlineData("System.Func<int, int> M() => x => x < 0 ? -x : x;", 2)]
    [InlineData("bool M() => a && !(b && c);", 2)]
    [InlineData("bool M() => i is 1 or 2 or (4 or 5);", 1)]
    [InlineData("bool M() => i is > 0 and < 9 or 20;", 2)]
    [InlineData("int M() => a ? 1 : b ? 2 : 3;", 3)]
    [InlineData("int M() => s?.Length ?? 0;", 0)]
    [InlineData("void M() { switch (i) { case 1: goto case 2; case 2: break; } }", 2)]
    [InlineData("void M() { if (a) { var x = i switch { 1 => 0, _ => 1 }; } }", 3)]
    [InlineData("void M() { try { if (a) { } } catch { if (b) { } } }", 4)]
    [InlineData("void M() { System.Action f = () => { if (a) { } }; }", 2)]
    [InlineData("void M() { System.Action f = delegate { if (a) { } }; }", 2)]
    [InlineData("void M() { void L() { while (a) { } } }", 2)]
    [InlineData("int M(int n) => n <= 1 ? 1 : n * M(n - 1) + this.M(n - 2);", 2)]
    [InlineData("int M(int n) => M(\"x\"); int M(string text) => 0;", 0)]
    [InlineData("int M(int n) { System.Func<int, int> M = x => x; return M(n); }", 0)]
    [InlineData("static int M() => C.M();", 1)]
    [InlineData("int? M(C? other) => other?.M(null);", 1)]
    [InlineData("void M([System.Runtime.InteropServices.Optional] int n) => M();", 1)]
    [InlineData("void M() { void L() => M(); L(); }", 1)]
    [InlineData("void M(dynamic other) { other.M(other); }", 0)]
    public void Cognitive_complexity_weighs_breaks_in_flow_by_nesting(string method, int expected)
    {
        var body = Body(method);

        var complexity = body.CognitiveComplexity;

        Assert.Equal(expected, complexity);
    }

    [Theory]
    [InlineData("static class E { static int M(this string s) => E.M(s); }")]
    [InlineData("static class E { extension(string s) { int M() => E.M(s); } }")]
    [InlineData(
        "static partial class C { static partial void M(int n = 0); static partial void M(int n) => C.M(); }"
    )]
    public void Recursion_recognizes_calls_through_any_receiver(string source)
    {
        var body = FirstBody(source);

        var complexity = body.CognitiveComplexity;

        Assert.Equal(1, complexity);
    }

    [Theory]
    [InlineData("class Outer { class Inner { void M() => M<int>(); } static void M<T>() { } }")]
    [InlineData(
        "class C : System.IDisposable { void System.IDisposable.Dispose() => Dispose(); public void Dispose() { } }"
    )]
    [InlineData(
        "class C { void M(int n) => this.M(\"\"); } static class E { public static void M(this C c, string s) { } }"
    )]
    public void Recursion_ignores_calls_that_resolve_to_other_methods(string source)
    {
        var body = FirstBody(source);

        var complexity = body.CognitiveComplexity;

        Assert.Equal(0, complexity);
    }

    [Fact]
    public void Labeled_jumps_cost_one()
    {
        var body = FirstBody(
            "class C { void M(bool a) { outer: while (a) { while (a) { break outer; } continue outer; } } }",
            LanguageVersion.Preview
        );

        var complexity = body.CognitiveComplexity;

        Assert.Equal(5, complexity);
    }

    [Fact]
    public void Selected_code_is_measured_on_its_own()
    {
        var method = Code
            .Methods.In(
                Analyze(
                    "class C { int M(bool a, bool b, bool c) { if (a) { } else if (a && (b && c)) { } return 0; } }"
                )
            )
            .Single();
        var elseIf = method.Syntax.DescendantNodes().OfType<IfStatementSyntax>().Last();
        var operands = method
            .Syntax.DescendantNodes()
            .OfType<ParenthesizedExpressionSyntax>()
            .Single()
            .Expression;

        var complexities = (
            CodeBody.Of(method.Source, elseIf).CognitiveComplexity,
            CodeBody.Of(method.Source, operands).CognitiveComplexity
        );

        Assert.Equal((2, 1), complexities);
    }

    [Fact]
    public void Local_functions_recognize_their_own_recursion()
    {
        var body = Body("void M() { int L(int n) => n == 0 ? 0 : L(n - 1); }");

        var complexities = (
            body.CognitiveComplexity,
            body.NestedBodies().Select(nested => nested.CognitiveComplexity).Single()
        );

        Assert.Equal((2, 2), complexities);
    }

    private static CodeBody Body(string method, NestedFunctions nested = NestedFunctions.Exclude) =>
        FirstBody(
            $$"""
            class C
            {
                bool a, b, c, d, e, f;
                int i;
                string? s;
                {{method}}
            }
            """,
            nested: nested
        );

    private static CodeBody FirstBody(
        string source,
        LanguageVersion languageVersion = LanguageVersion.CSharp14,
        NestedFunctions nested = NestedFunctions.Exclude
    ) => Code.Methods.Body(nested).In(Analyze(source, languageVersion)).First();

    private static AnalysisSolution Analyze(
        string source,
        LanguageVersion languageVersion = LanguageVersion.CSharp14
    )
    {
        var workspace = new RuleTestWorkspace();
        workspace.AddProject("Sample", [new("C.cs", source)], languageVersion: languageVersion);
        return workspace.Analyze(TestContext.Current.CancellationToken);
    }
}
