using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DrillPress;

// Cognitive Complexity as specified by SonarSource (G. Ann Campbell, 2017): breaks in linear flow cost one, plus their
// nesting level for structures that nest; nested functions add nesting and count toward the function declaring them.
internal static class CognitiveComplexityCounter
{
    public static int Count(
        SyntaxNode root,
        SemanticModel model,
        CancellationToken cancellationToken
    )
    {
        var recursion = new RecursionProbe(root, model);
        var recursive = false;
        var complexity = 0;
        var pending = new Stack<(SyntaxNode Node, int Nesting)>();
        pending.Push((root, 0));
        while (pending.TryPop(out var item))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (node, nesting) = item;
            var childNesting = nesting;
            switch (node.Kind())
            {
                // An else-if costs one through its else clause and stays at the nesting of the if it continues.
                case SyntaxKind.IfStatement
                    when node != root && node.Parent.IsKind(SyntaxKind.ElseClause):
                    break;
                case SyntaxKind.IfStatement
                or SyntaxKind.ConditionalExpression
                or SyntaxKind.SwitchStatement
                or SyntaxKind.SwitchExpression
                or SyntaxKind.ForStatement
                or SyntaxKind.ForEachStatement
                or SyntaxKind.ForEachVariableStatement
                or SyntaxKind.WhileStatement
                or SyntaxKind.DoStatement
                or SyntaxKind.CatchClause:
                    complexity += nesting + 1;
                    childNesting = nesting + 1;
                    break;
                case SyntaxKind.SimpleLambdaExpression
                or SyntaxKind.ParenthesizedLambdaExpression
                or SyntaxKind.AnonymousMethodExpression
                or SyntaxKind.LocalFunctionStatement:
                    childNesting = nesting + 1;
                    break;
                case SyntaxKind.ElseClause
                or SyntaxKind.GotoStatement
                or SyntaxKind.GotoCaseStatement
                or SyntaxKind.GotoDefaultStatement:
                    complexity++;
                    break;
                case SyntaxKind.BreakStatement when ((BreakStatementSyntax)node).Name is not null:
                case SyntaxKind.ContinueStatement
                    when ((ContinueStatementSyntax)node).Name is not null:
                    complexity++;
                    break;
                case SyntaxKind.LogicalAndExpression
                or SyntaxKind.LogicalOrExpression
                or SyntaxKind.AndPattern
                or SyntaxKind.OrPattern:
                    if (StartsOperatorRun(node, root))
                        complexity += OperatorChanges(node);
                    break;
                case SyntaxKind.InvocationExpression when !recursive:
                    recursive = recursion.CallsItself((InvocationExpressionSyntax)node);
                    break;
            }
            foreach (var child in node.ChildNodesAndTokens())
                if (child.AsNode() is { } nested)
                    pending.Push((nested, childNesting));
        }
        return recursive ? complexity + 1 : complexity;
    }

    // The outermost logical operator of an expression, through parentheses, counts the whole expression; an operator
    // behind a negation or any other expression starts an expression of its own.
    private static bool StartsOperatorRun(SyntaxNode node, SyntaxNode root)
    {
        var outermost = node;
        while (
            outermost != root
            && outermost.Parent is ParenthesizedExpressionSyntax or ParenthesizedPatternSyntax
        )
            outermost = outermost.Parent;
        return outermost == root || !IsOperator(outermost.Parent);
    }

    // Each change of operator in source order costs one, so a && b && c costs one and a || b && c || d three.
    private static int OperatorChanges(SyntaxNode expression)
    {
        var changes = 0;
        var previous = SyntaxKind.None;
        foreach (
            var token in expression.DescendantTokens(node =>
                node == expression
                || IsOperator(node)
                || node is ParenthesizedExpressionSyntax or ParenthesizedPatternSyntax
            )
        )
        {
            var kind = token.Kind();
            if (
                kind
                    is not (
                        SyntaxKind.AmpersandAmpersandToken
                        or SyntaxKind.BarBarToken
                        or SyntaxKind.AndKeyword
                        or SyntaxKind.OrKeyword
                    )
                || kind == previous
            )
                continue;
            changes++;
            previous = kind;
        }
        return changes;
    }

    private static bool IsOperator(SyntaxNode? node) =>
        node.IsKind(SyntaxKind.LogicalAndExpression)
        || node.IsKind(SyntaxKind.LogicalOrExpression)
        || node.IsKind(SyntaxKind.AndPattern)
        || node.IsKind(SyntaxKind.OrPattern);
}
