using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageInput(ITypeSymbol expected, INamedTypeSymbol? query, CancellationToken cancellationToken)
{
    internal bool IsForwarded(IOperation value)
    {
        return value switch
        {
            IParameterReferenceOperation input => ApplicationSymbolFacts.Same(input.Type, expected),
            IPropertyReferenceOperation property => property.Property.Name == expected.Name
                && property.Instance is IParameterReferenceOperation request
                && ApplicationSymbolFacts.Implements(request.Parameter.Type, query),
            IConversionOperation conversion => IsForwarded(conversion.Operand),
            ILocalReferenceOperation local => IsAlias(local),
            IConditionalOperation choice => IsForwarded(choice.WhenTrue) && IsForwarded(choice.WhenFalse!),
            IInvocationOperation call => call.Instance is not null && IsForwarded(call.Instance)
                || call.Arguments.Any(argument => IsForwarded(argument.Value)),
            _ => false
        };
    }

    private bool IsAlias(ILocalReferenceOperation local)
    {
        var declaration = local.Local.DeclaringSyntaxReferences.First().GetSyntax(cancellationToken);
        if (declaration is not VariableDeclaratorSyntax { Initializer.Value: { } initializer }
            || initializer.Span.End > local.Syntax.SpanStart)
        {
            return false;
        }

        var model = local.SemanticModel!;
        var body = declaration.Ancestors().OfType<BlockSyntax>().First();
        var writes = body.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(write => write.SpanStart < local.Syntax.SpanStart);
        return !writes.Any(write => SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(write.Left, cancellationToken).Symbol, local.Local))
            && IsForwarded(model.GetOperation(initializer, cancellationToken)!);
    }
}
