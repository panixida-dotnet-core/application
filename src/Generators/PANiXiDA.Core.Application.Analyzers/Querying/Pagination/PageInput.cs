using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageInput(
    IMethodSymbol caller,
    ITypeSymbol expected,
    INamedTypeSymbol? query,
    CancellationToken cancellationToken)
{
    internal bool IsForwarded(IOperation value, bool receiver = false)
    {
        return value switch
        {
            IParameterReferenceOperation input => IsIncoming(input, receiver),
            ILocalReferenceOperation local => IsAlias(local, receiver),
            IConversionOperation conversion => IsForwarded(conversion.Operand, receiver),
            IConditionalOperation choice => IsForwarded(choice.WhenTrue, receiver) && IsForwarded(choice.WhenFalse!, receiver),
            IPropertyReferenceOperation property => !receiver && property.Property.Name == expected.Name
                && property.Instance is { } request && IsForwarded(request, true),
            IInvocationOperation call => !receiver && IsTransformation(call),
            _ => false
        };
    }

    private bool IsIncoming(IParameterReferenceOperation input, bool receiver)
    {
        var parameter = input.Parameter;
        return SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, caller)
            && (receiver ? ApplicationSymbolFacts.Implements(parameter.Type, query) : ApplicationSymbolFacts.Same(parameter.Type, expected))
            && !HasWrite(input, parameter);
    }

    private bool IsAlias(ILocalReferenceOperation local, bool receiver)
    {
        var declaration = local.Local.DeclaringSyntaxReferences.First().GetSyntax(cancellationToken);
        return declaration is VariableDeclaratorSyntax { Initializer.Value: { } initializer }
            && initializer.Span.End <= local.Syntax.SpanStart
            && !HasWrite(local, local.Local)
            && IsForwarded(local.SemanticModel!.GetOperation(initializer, cancellationToken)!, receiver);
    }

    private bool IsTransformation(IInvocationOperation call)
    {
        return call.Instance is not null && IsForwarded(call.Instance)
            || call.Arguments.Any(argument => IsForwarded(argument.Value));
    }

    private bool HasWrite(IOperation reference, ISymbol source)
    {
        var scope = reference.Syntax.Ancestors().First(node => node is BaseMethodDeclarationSyntax
            or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or CompilationUnitSyntax);
        var model = reference.SemanticModel!;
        var targets = scope.DescendantNodes().TakeWhile(node => node.SpanStart < reference.Syntax.SpanStart)
            .Select(node => node switch
            {
                AssignmentExpressionSyntax assignment => assignment.Left,
                ArgumentSyntax argument when argument.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword
                    => argument.Expression,
                _ => null
            });
        return targets.OfType<ExpressionSyntax>()
            .SelectMany(target => target.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            .Any(name => SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name, cancellationToken).Symbol, source));
    }
}
