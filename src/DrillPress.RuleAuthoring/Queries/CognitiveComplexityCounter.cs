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
        var owner = Owner(root);
        var recursion = false;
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
                case SyntaxKind.IfStatement when node.Parent.IsKind(SyntaxKind.ElseClause):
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
                    if (node != root)
                        childNesting = nesting + 1;
                    break;
                case SyntaxKind.ElseClause
                or SyntaxKind.GotoStatement
                or SyntaxKind.GotoCaseStatement
                or SyntaxKind.GotoDefaultStatement:
                    complexity++;
                    break;
                case SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression:
                    var binary = (BinaryExpressionSyntax)node;
                    if (StartsSequence(binary, binary.Left))
                        complexity++;
                    break;
                case SyntaxKind.AndPattern or SyntaxKind.OrPattern:
                    var pattern = (BinaryPatternSyntax)node;
                    if (StartsSequence(pattern, pattern.Left))
                        complexity++;
                    break;
                case SyntaxKind.InvocationExpression when !recursion && owner is not null:
                    recursion = CallsOwner((InvocationExpressionSyntax)node, owner.Value, model);
                    break;
            }
            foreach (var child in node.ChildNodesAndTokens())
                if (child.AsNode() is { } nested)
                    pending.Push((nested, childNesting));
        }
        return recursion ? complexity + 1 : complexity;
    }

    // A run of one logical operator counts once, however it is parenthesized; a different operator, or the same one
    // behind a negation or other expression, starts a new run.
    private static bool StartsSequence(SyntaxNode node, SyntaxNode left) =>
        !Unwrapped(left).IsKind(node.Kind())
        && !(
            Enclosing(node) is { } parent
            && parent.IsKind(node.Kind())
            && RightOf(parent) == Outermost(node)
        );

    private static SyntaxNode Unwrapped(SyntaxNode node)
    {
        while (true)
        {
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
    }

    private static SyntaxNode Outermost(SyntaxNode node)
    {
        while (node.Parent is ParenthesizedExpressionSyntax or ParenthesizedPatternSyntax)
            node = node.Parent;
        return node;
    }

    private static SyntaxNode? Enclosing(SyntaxNode node) => Outermost(node).Parent;

    private static SyntaxNode? RightOf(SyntaxNode node) =>
        node switch
        {
            BinaryExpressionSyntax binary => binary.Right,
            BinaryPatternSyntax pattern => pattern.Right,
            _ => null,
        };

    // Recursion costs one per function; like the reference C# analyzer, only direct calls to the function itself are
    // recognized. Calls whose written name and argument count match resolve from declarations when nothing else of
    // that name could bind, and through the semantic model otherwise.
    private static (string Name, SyntaxNode Declaration, ParameterListSyntax Parameters)? Owner(
        SyntaxNode root
    )
    {
        for (var node = root; node is not null; node = node.Parent)
            switch (node)
            {
                case MethodDeclarationSyntax method:
                    return (method.Identifier.ValueText, method, method.ParameterList);
                case LocalFunctionStatementSyntax local:
                    return (local.Identifier.ValueText, local, local.ParameterList);
                case AnonymousFunctionExpressionSyntax
                or AccessorDeclarationSyntax
                or MemberDeclarationSyntax:
                    return null;
            }
        return null;
    }

    private static bool CallsOwner(
        InvocationExpressionSyntax invocation,
        (string Name, SyntaxNode Declaration, ParameterListSyntax Parameters) owner,
        SemanticModel model
    )
    {
        var (name, qualified) = invocation.Expression switch
        {
            SimpleNameSyntax simple => (simple.Identifier.ValueText, false),
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access => (
                access.Name.Identifier.ValueText,
                true
            ),
            _ => (null, false),
        };
        if (
            name != owner.Name
            || !Accepts(owner.Parameters, invocation.ArgumentList.Arguments.Count)
            || model.GetDeclaredSymbol(owner.Declaration) is not IMethodSymbol declared
        )
            return false;
        // A call to a partial method binds to its definition part, while the body belongs to the implementation.
        var definition = declared.PartialDefinitionPart ?? declared;
        if (
            owner.Declaration is MethodDeclarationSyntax
            && definition.ContainingType is { TypeKind: not TypeKind.Interface } type
            && IsOnlyMemberNamed(type, definition)
            && (qualified || !DeclaresOtherwise(owner.Declaration, name))
        )
            return true;
        return SymbolEqualityComparer.Default.Equals(
            model.GetSymbolInfo(invocation).Symbol?.OriginalDefinition,
            definition
        );
    }

    private static bool IsOnlyMemberNamed(INamedTypeSymbol type, IMethodSymbol method)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
            foreach (var member in current.GetMembers(method.Name))
                if (!SymbolEqualityComparer.Default.Equals(member, method))
                    return false;
        return true;
    }

    // Any declaration of the name inside the method, such as a parameter, local or local function, could capture an
    // unqualified call.
    private static bool DeclaresOtherwise(SyntaxNode method, string name)
    {
        foreach (var token in method.DescendantTokens())
            if (
                token.IsKind(SyntaxKind.IdentifierToken)
                && token.ValueText == name
                && token.Parent is not (SimpleNameSyntax or MethodDeclarationSyntax)
            )
                return true;
        return false;
    }

    // Binding is the costly step, so calls whose argument count no overload of this shape accepts skip it.
    private static bool Accepts(ParameterListSyntax list, int arguments)
    {
        var parameters = list.Parameters;
        var unbounded =
            parameters.Count > 0 && parameters[^1].Modifiers.Any(SyntaxKind.ParamsKeyword);
        return arguments >= Required(parameters) && (unbounded || arguments <= parameters.Count);
    }

    private static int Required(SeparatedSyntaxList<ParameterSyntax> parameters)
    {
        var required = 0;
        foreach (var parameter in parameters)
            if (parameter.Default is null && !parameter.Modifiers.Any(SyntaxKind.ParamsKeyword))
                required++;
        return required;
    }
}
