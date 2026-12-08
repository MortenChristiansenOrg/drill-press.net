using DrillPress.UnitTests.TestInfrastructure;
using Xunit;

namespace DrillPress.UnitTests.RuleAuthoring.Rules;

public sealed class RuleClauseTests
{
    [Fact]
    public void Forbid_reports_each_candidate_and_returns_the_rule_for_further_clauses()
    {
        var rules = new RuleCatalog();
        var rule = rules.Rule("TEST001", "Test message.");
        var solution = RuleTestData.Solution(("A.cs", ["Empty"]));

        var returned = rule.For(Code.MemberReferences).Forbid();
        var diagnostics = rules.Evaluate(solution);

        Assert.Same(rule, returned);
        Assert.Equal(
            [("TEST001", "A.cs", "Sample.Target.Empty")],
            diagnostics.Select(RuleTestData.Describe)
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData(RuleFixComplexity.Trivial)]
    [InlineData(RuleFixComplexity.Local)]
    [InlineData(RuleFixComplexity.Complex)]
    [InlineData(RuleFixComplexity.Architectural)]
    public void Declarations_preserve_optional_complexity(RuleFixComplexity? complexity)
    {
        var rules = new RuleCatalog();
        rules.Rule("A", "Forbid.", fixComplexity: complexity).For(Code.MemberReferences).Forbid();
        rules
            .Rule("B", "Require.", fixComplexity: complexity)
            .For(Code.MemberReferences)
            .Require(_ => false);
        rules
            .Rule(new RuleDescriptor("C", "Descriptor.") { FixComplexity = complexity })
            .For(Code.MemberReferences)
            .Forbid();
        var solution = RuleTestData.Solution(("A.cs", ["Empty"]));

        var diagnostics = rules.Evaluate(solution);

        Assert.Equal(
            new[]
            {
                new RuleDescriptor("A", "Forbid.") { FixComplexity = complexity },
                new RuleDescriptor("B", "Require.") { FixComplexity = complexity },
                new RuleDescriptor("C", "Descriptor.") { FixComplexity = complexity },
            },
            diagnostics.Select(diagnostic => diagnostic.Descriptor)
        );
    }

    [Fact]
    public void Candidates_without_a_location_must_choose_one()
    {
        var rules = new RuleCatalog();
        rules
            .Rule("TEST001", "Pair.")
            .For(Code.MemberReferences.Select(reference => (reference, reference.MemberName)))
            .Forbid();
        var solution = RuleTestData.Solution(("A.cs", ["Empty"]));

        var exception = Assert.Throws<InvalidOperationException>(() => rules.Evaluate(solution));

        Assert.Equal(
            "Candidate type 'System.ValueTuple`2[DrillPress.MemberReference,System.String]' has no source location; choose one with ReportAt(...).",
            exception.Message
        );
    }

    [Fact]
    public void Report_at_anchors_candidates_without_their_own_location()
    {
        var rules = new RuleCatalog();
        rules
            .Rule("TEST001", "Pair.")
            .For(
                Code.MemberReferences.Select(reference =>
                    (Reference: reference, reference.MemberName)
                )
            )
            .ReportAt(pair => pair.Reference)
            .Require(pair => pair.MemberName != "Empty");
        var solution = RuleTestData.Solution(("A.cs", ["Any", "Empty"]));

        var diagnostics = rules.Evaluate(solution);

        Assert.Equal(
            [("TEST001", "A.cs", "Sample.Target.Empty")],
            diagnostics.Select(RuleTestData.Describe)
        );
    }

    [Fact]
    public void Report_at_null_keeps_the_candidate_location()
    {
        var rules = new RuleCatalog();
        rules
            .Rule("TEST001", "Reference.")
            .For(Code.MemberReferences)
            .ReportAt(reference =>
                reference.MemberName == "Any" ? (SourceLocation?)null : reference.Location
            )
            .Forbid();
        var solution = RuleTestData.Solution(("A.cs", ["Any", "Empty"]));

        var diagnostics = rules.Evaluate(solution);

        Assert.Equal(
            [("TEST001", "A.cs", "Sample.Target.Any"), ("TEST001", "A.cs", "Sample.Target.Empty")],
            diagnostics.Select(RuleTestData.Describe)
        );
    }

    [Fact]
    public void Report_at_rejects_locations_outside_the_candidate_compilation()
    {
        var rules = new RuleCatalog();
        rules
            .Rule("TEST001", "Reference.")
            .For(Code.MemberReferences)
            .ReportAt(_ => new SourceLocation("Missing.cs", 0, 1, 1, 1))
            .Forbid();
        var solution = RuleTestData.Solution(("A.cs", ["Any"]));

        var exception = Assert.Throws<ArgumentException>(() => rules.Evaluate(solution));

        Assert.Equal("location", exception.ParamName);
    }

    [Fact]
    public void Tuples_report_at_syntax_and_locations_in_the_compilation_of_their_code_element()
    {
        var rules = new RuleCatalog();
        rules
            .Rule("SYNTAX", "Syntax.")
            .For(
                Code.MemberReferences.Select(reference =>
                    (Name: reference.MemberName, Reference: reference)
                )
            )
            .ReportAt(pair => pair.Reference.Syntax)
            .Forbid();
        rules
            .Rule("LOCATION", "Location.")
            .For(
                Code.MemberReferences.Select(reference =>
                    (reference.MemberName, Nested: (1, reference))
                )
            )
            .ReportAt(pair => pair.Nested.reference.Location)
            .Forbid();
        var solution = RuleTestData.Solution(("A.cs", ["Empty"]));

        var diagnostics = rules.Evaluate(solution);

        Assert.Equal(
            [
                ("LOCATION", "A.cs", "Sample.Target.Empty"),
                ("SYNTAX", "A.cs", "Sample.Target.Empty"),
            ],
            diagnostics.Select(RuleTestData.Describe)
        );
    }

    [Fact]
    public void Candidates_that_cannot_have_a_compilation_are_rejected_at_registration()
    {
        var clause = new RuleCatalog()
            .Rule("TEST001", "Name.")
            .For(
                Code.MemberReferences.Select(reference => new NamedReference(reference.MemberName))
            );

        var syntax = Assert.Throws<ArgumentException>(() =>
            clause.ReportAt(_ => (Microsoft.CodeAnalysis.SyntaxNode?)null)
        );

        Assert.Equal(
            "Candidate type 'DrillPress.UnitTests.RuleAuthoring.Rules.RuleClauseTests+NamedReference' has no compilation to find syntax, tokens or locations in: implement ICodeElement, select a tuple that contains a code element, or report at an element with ReportAt(candidate => element). (Parameter 'T')",
            syntax.Message
        );
    }

    [Fact]
    public void Candidates_that_cannot_have_a_location_must_choose_one_at_registration()
    {
        var clause = new RuleCatalog()
            .Rule("TEST001", "Name.")
            .For(
                Code.MemberReferences.Select(reference => new NamedReference(reference.MemberName))
            );

        var missing = Assert.Throws<InvalidOperationException>(() => clause.Forbid());

        Assert.Equal(
            "Candidate type 'DrillPress.UnitTests.RuleAuthoring.Rules.RuleClauseTests+NamedReference' has no source location; implement ICodeElement or choose one with ReportAt(...).",
            missing.Message
        );
    }

    [Fact]
    public void Evidence_describes_each_reported_occurrence()
    {
        var rules = new RuleCatalog();
        rules
            .Rule("TEST001", "Forbid.")
            .For(Code.MemberReferences)
            .WithEvidence(reference => $"member {reference.MemberName}")
            .Forbid();
        rules
            .Rule("TEST002", "Require.")
            .For(Code.MemberReferences)
            .WithEvidence(_ => " \t")
            .Require(reference => reference.MemberName == "A");
        var solution = RuleTestData.Solution(("A.cs", ["Empty"]));

        var diagnostics = rules.Evaluate(solution);

        Assert.Equal(
            [("TEST001", "member Empty"), ("TEST002", null)],
            diagnostics.Select(diagnostic => (diagnostic.Descriptor.Id, diagnostic.Evidence))
        );
    }

    [Fact]
    public void Evidence_follows_the_evidence_a_condition_supplies()
    {
        var rules = new RuleCatalog();
        rules
            .Rule("COV001", "Exercise reference.")
            .For(Code.MemberReferences)
            .WithEvidence(_ => "hot path")
            .Require(global::DrillPress.Coverage.Executed);
        var solution = RuleTestData.Solution(("A.cs", ["Empty"]));

        var diagnostic = Assert.Single(rules.Evaluate(solution));

        Assert.Equal("coverage: unknown (not-prepared); hot path", diagnostic.Evidence);
    }

    [Theory]
    [InlineData("first\nsecond")]
    [InlineData("\n")]
    [InlineData("first\tsecond")]
    public void Evidence_must_be_a_single_line(string evidence)
    {
        var rules = new RuleCatalog();
        rules
            .Rule("TEST001", "Forbid.")
            .For(Code.MemberReferences)
            .WithEvidence(_ => evidence)
            .Forbid();
        var solution = RuleTestData.Solution(("A.cs", ["Empty"]));

        var exception = Assert.Throws<InvalidOperationException>(() => rules.Evaluate(solution));

        Assert.Equal(
            $"Rule 'TEST001' returned evidence that is not a single line of text: '{evidence}'.",
            exception.Message
        );
    }

    private sealed record NamedReference(string Name);
}
