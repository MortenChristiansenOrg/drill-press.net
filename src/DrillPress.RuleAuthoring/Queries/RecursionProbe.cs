using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DrillPress;

// Recognizes direct calls from a method or local function to itself, as the reference C# analyzer of Cognitive
// Complexity does; recursion through other functions is not followed. Binding is the costly step, so only calls whose
// written name and argument count fit are considered, and an unqualified call resolves from declarations when no other
// member, parameter or local of that name could capture it.
internal sealed class RecursionProbe
{
    private readonly SemanticModel _model;
    private readonly SyntaxNode? _declaration;
    private readonly string _name = "";
    private readonly ParameterListSyntax? _parameters;
    private IMethodSymbol? _symbol;
    private bool _bound;
    private bool? _unqualifiedCallsResolveToItself;

    public RecursionProbe(SyntaxNode root, SemanticModel model)
    {
        _model = model;
        // Code inside a lambda that is the whole scope still belongs to the function declaring that lambda.
        for (
            var node = CodeBody.IsFunction(root) ? root.Parent : root;
            node is not null;
            node = node.Parent
        )
        {
            if (node is MethodDeclarationSyntax method)
            {
                (_declaration, _name, _parameters) = (
                    method,
                    method.Identifier.ValueText,
                    method.ParameterList
                );
                break;
            }
            if (node is LocalFunctionStatementSyntax local)
            {
                (_declaration, _name, _parameters) = (
                    local,
                    local.Identifier.ValueText,
                    local.ParameterList
                );
                break;
            }
            if (node is AnonymousFunctionExpressionSyntax or MemberDeclarationSyntax)
                break;
        }
    }

    private IMethodSymbol? Symbol
    {
        get
        {
            if (!_bound)
                (_symbol, _bound) = (
                    _model.GetDeclaredSymbol(_declaration!) as IMethodSymbol,
                    true
                );
            return _symbol;
        }
    }

    public bool CallsItself(InvocationExpressionSyntax invocation)
    {
        if (_parameters is null)
            return false;
        var (name, receiver) = invocation.Expression switch
        {
            SimpleNameSyntax simple => (simple.Identifier, false),
            MemberAccessExpressionSyntax access => (access.Name.Identifier, true),
            MemberBindingExpressionSyntax binding => (binding.Name.Identifier, true),
            _ => (default, false),
        };
        if (name.ValueText != _name || !Accepts(invocation.ArgumentList.Arguments.Count, receiver))
            return false;
        if (
            invocation.Expression is IdentifierNameSyntax
            && (_unqualifiedCallsResolveToItself ??= ResolvesUnqualifiedCalls())
        )
            return true;
        if (Symbol is not { } declared)
            return false;
        var target = _model.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
        // A dynamic or otherwise unresolved call has no target, which mustn't match an absent implementation.
        if ((target?.ReducedFrom ?? target)?.OriginalDefinition is not { } called)
            return false;
        var definition = Definition(declared);
        // A static call of a member in an extension block binds to the implementation the compiler generates for it.
        return SymbolEqualityComparer.Default.Equals(called, definition)
            || SymbolEqualityComparer.Default.Equals(
                called,
                definition.AssociatedExtensionImplementation
            );
    }

    // A call to a partial method binds to its definition part, while the body belongs to the implementation.
    private static IMethodSymbol Definition(IMethodSymbol method) =>
        method.PartialDefinitionPart ?? method;

    // Required parameters skip defaults, params arrays and attributed parameters, which [Optional] can make optional.
    // A receiver may supply an extension method's first argument, unless it names the static class, and a static call
    // of an extension block member passes the receiver as an extra first argument. A partial method's
    // defaults can be on its other declaration, so any count could fit.
    private bool Accepts(int arguments, bool receiver)
    {
        var parameters = _parameters!.Parameters;
        if (
            _declaration is MemberDeclarationSyntax member
            && member.Modifiers.Any(SyntaxKind.PartialKeyword)
        )
            return true;
        return Fits(parameters, arguments)
            || receiver
                && parameters.Count > 0
                && parameters[0].Modifiers.Any(SyntaxKind.ThisKeyword)
                && Fits(parameters, arguments + 1)
            || _declaration!.Parent is ExtensionBlockDeclarationSyntax
                && Fits(parameters, arguments - 1);
    }

    private static bool Fits(SeparatedSyntaxList<ParameterSyntax> parameters, int arguments)
    {
        var required = 0;
        foreach (var parameter in parameters)
            if (
                parameter.Default is null
                && parameter.AttributeLists.Count == 0
                && !parameter.Modifiers.Any(SyntaxKind.ParamsKeyword)
            )
                required++;
        var unbounded =
            parameters.Count > 0 && parameters[^1].Modifiers.Any(SyntaxKind.ParamsKeyword);
        return arguments >= required && (unbounded || arguments <= parameters.Count);
    }

    // An unqualified call of an ordinary class, struct or record method's own name binds to the method itself when
    // neither its type, the types containing it, nor their base types declare anything else of that name, and neither
    // the method nor a primary constructor declares a parameter, local or local function of it.
    private bool ResolvesUnqualifiedCalls() =>
        _declaration
            is MethodDeclarationSyntax
            {
                ExplicitInterfaceSpecifier: null,
                Parent: TypeDeclarationSyntax type,
            } method
        && type is ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax
        && Symbol is { } declared
        && IsOnlyMemberNamed(declared.ContainingType, Definition(declared))
        && !DeclaresOtherwise(method)
        && type.ParameterList?.Parameters.Any(parameter => parameter.Identifier.ValueText == _name)
            != true;

    private static bool IsOnlyMemberNamed(INamedTypeSymbol type, IMethodSymbol method)
    {
        for (INamedTypeSymbol? scope = type; scope is not null; scope = scope.ContainingType)
        for (INamedTypeSymbol? current = scope; current is not null; current = current.BaseType)
            foreach (var member in current.GetMembers(method.Name))
                if (!SymbolEqualityComparer.Default.Equals(member, method))
                    return false;
        return true;
    }

    private bool DeclaresOtherwise(MethodDeclarationSyntax method)
    {
        foreach (var token in method.DescendantTokens())
            if (
                token.IsKind(SyntaxKind.IdentifierToken)
                && token.ValueText == _name
                && token.Parent is not (SimpleNameSyntax or MethodDeclarationSyntax)
            )
                return true;
        return false;
    }
}
