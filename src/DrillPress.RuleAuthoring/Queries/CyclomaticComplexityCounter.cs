using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DrillPress;

// McCabe's cyclomatic complexity of one function's written control flow: its two-way decisions plus one. Each
// construct counts the extra edges it adds to the flow graph, so an n-way switch adds a decision per non-default case.
internal static class CyclomaticComplexityCounter
{
    public static int Count(SyntaxNode root, CancellationToken cancellationToken)
    {
        var complexity = 1;
        var pending = new Stack<SyntaxNode>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A nested function, even one that is the whole scope, has its own complexity.
            if (CodeBody.IsFunction(node))
                continue;
            complexity += Decisions(node);
            foreach (var child in node.ChildNodesAndTokens())
                if (child.AsNode() is { } nested)
                    pending.Push(nested);
        }
        return complexity;
    }

    private static int Decisions(SyntaxNode node) =>
        node.Kind() switch
        {
            SyntaxKind.IfStatement
            or SyntaxKind.WhileStatement
            or SyntaxKind.DoStatement
            or SyntaxKind.ForEachStatement
            or SyntaxKind.ForEachVariableStatement
            or SyntaxKind.ConditionalExpression
            or SyntaxKind.LogicalAndExpression
            or SyntaxKind.LogicalOrExpression
            or SyntaxKind.CoalesceExpression
            or SyntaxKind.CoalesceAssignmentExpression
            or SyntaxKind.ConditionalAccessExpression
            or SyntaxKind.CaseSwitchLabel
            or SyntaxKind.WhenClause
            or SyntaxKind.CatchClause
            or SyntaxKind.CatchFilterClause
            or SyntaxKind.AndPattern
            or SyntaxKind.OrPattern => 1,
            SyntaxKind.ForStatement => ((ForStatementSyntax)node).Condition is null ? 0 : 1,
            SyntaxKind.CasePatternSwitchLabel => MatchesAnything(
                ((CasePatternSwitchLabelSyntax)node).Pattern
            )
                ? 0
                : 1,
            SyntaxKind.SwitchExpressionArm => MatchesAnything(
                ((SwitchExpressionArmSyntax)node).Pattern
            )
                ? 0
                : 1,
            _ => 0,
        };

    // A discard or var pattern always matches, like a default label; a when clause on it counts separately.
    private static bool MatchesAnything(PatternSyntax pattern)
    {
        while (pattern is ParenthesizedPatternSyntax parenthesized)
            pattern = parenthesized.Pattern;
        return pattern
            is DiscardPatternSyntax
                or VarPatternSyntax
                {
                    Designation: SingleVariableDesignationSyntax or DiscardDesignationSyntax
                };
    }
}
