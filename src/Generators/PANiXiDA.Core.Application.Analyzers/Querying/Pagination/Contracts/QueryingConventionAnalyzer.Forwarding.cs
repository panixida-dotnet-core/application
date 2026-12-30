using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

public sealed partial class QueryingConventionAnalyzer
{
    private static void AnalyzeForwarding(OperationAnalysisContext context, QueryingTypes types)
    {
        var argument = (IArgumentOperation)context.Operation;
        if (argument.Parameter is not { ContainingSymbol: IMethodSymbol target } parameter
            || parameter.RefKind == RefKind.Out || !IsPageArgument(parameter.Type, types)
            || !IsPageCall(target, types))
        {
            return;
        }

        var caller = argument.SemanticModel!.GetEnclosingSymbol(argument.Syntax.SpanStart, context.CancellationToken);
        if (caller is not IMethodSymbol method || !PageInput.Parameters(method).Any(input => Supplies(input.Type, parameter.Type, types)))
        {
            return;
        }

        var source = new PageInput(argument, types.PaginationPairs, context.CancellationToken);
        if (!source.IsForwarded(context.GetControlFlowGraph(), method, types.Query))
        {
            context.ReportDiagnostic(Diagnostic.Create(QueryingRules.Forwarding, argument.Syntax.GetLocation(),
                parameter.Type.Name, target.Name));
        }
    }

    private static bool IsPageArgument(ITypeSymbol type, QueryingTypes types)
    {
        return ApplicationSymbolFacts.Same(type, types.Pagination) || ApplicationSymbolFacts.Same(type, types.Sorting);
    }

    private static bool IsPageCall(IMethodSymbol target, QueryingTypes types)
    {
        var result = target.MethodKind == MethodKind.Constructor ? target.ContainingType : target.ReturnType;
        return ReturnsPageOrQuery(result, types)
            && target.Parameters.Any(parameter => parameter.RefKind != RefKind.Out && ApplicationSymbolFacts.Same(parameter.Type, types.Pagination));
    }

    private static bool Supplies(ITypeSymbol input, ITypeSymbol expected, QueryingTypes types)
    {
        return ApplicationSymbolFacts.Same(input, expected)
            || PageSources.IsQuery(input, types.Query) && PageSources.Contracts(input).Any(types.PaginationPairs.HasPaginationParameters);
    }
}
