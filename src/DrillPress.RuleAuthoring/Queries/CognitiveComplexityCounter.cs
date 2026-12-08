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
        Stack<SyntaxNode>? operators = null;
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
                        complexity += OperatorChanges(node, operators ??= new());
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

    // Each change of operator in source order costs one, so a && b && c costs one and a || b && c || d three. An
    // in-order walk of just the operators, through parentheses, visits them in source order.
    private static int OperatorChanges(SyntaxNode expression, Stack<SyntaxNode> operators)
    {
        var changes = 0;
        var previous = SyntaxKind.None;
        SyntaxNode? operand = expression;
        while (true)
        {
            for (
                operand = Unparenthesized(operand);
                IsOperator(operand);
                operand = Unparenthesized(Left(operand!))
            )
                operators.Push(operand!);
            if (!operators.TryPop(out var current))
                return changes;
            if (!current.IsKind(previous))
            {
                changes++;
                previous = current.Kind();
            }
            operand = Right(current);
        }
    }

    private static SyntaxNode? Unparenthesized(SyntaxNode? node)
    {
        while (true)
            switch (node)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    node = parenthesized.Expression;
                    break;
                case ParenthesizedPatternSyntax parenthesized:
                    node = parenthesized.Pattern;
                    break;
                default:
                    return node;
            }
    }

    private static SyntaxNode Left(SyntaxNode node) =>
        node is BinaryExpressionSyntax binary ? binary.Left : ((BinaryPatternSyntax)node).Left;

    private static SyntaxNode Right(SyntaxNode node) =>
        node is BinaryExpressionSyntax binary ? binary.Right : ((BinaryPatternSyntax)node).Right;

    private static bool IsOperator(SyntaxNode? node) =>
        node.IsKind(SyntaxKind.LogicalAndExpression)
        || node.IsKind(SyntaxKind.LogicalOrExpression)
        || node.IsKind(SyntaxKind.AndPattern)
        || node.IsKind(SyntaxKind.OrPattern);
}
