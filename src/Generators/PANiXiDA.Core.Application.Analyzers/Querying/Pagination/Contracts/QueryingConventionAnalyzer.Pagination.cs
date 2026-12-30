using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

public sealed partial class QueryingConventionAnalyzer
{
    private static void AnalyzeQueryPagination(SymbolAnalysisContext context, INamedTypeSymbol query,
        PaginationContracts pagination, INamedTypeSymbol[] contracts, bool hasPagination)
    {
        var mismatches = contracts.Where(contract => pagination.IsPaginatedResult(contract.TypeArguments[0]) is { } hasResult
            && hasPagination != hasResult);
        foreach (var contract in mismatches)
        {
            context.ReportDiagnostic(Diagnostic.Create(QueryingRules.QueryPagination, query.Locations[0], query, contract));
        }
    }

    private static void AnalyzeHandlerPagination(SymbolAnalysisContext context, INamedTypeSymbol handler, QueryingTypes declarations)
    {
        if (handler is not { TypeKind: TypeKind.Class, IsAbstract: false })
        {
            return;
        }

        var pagination = declarations.PaginationPairs;
        var mismatches = handler.AllInterfaces
            .Where(contract => ApplicationSymbolFacts.Same(contract.OriginalDefinition, declarations.QueryHandler))
            .Select(contract => contract.TypeArguments)
            .Where(arguments => arguments[0].TypeKind != TypeKind.Error
                && pagination.IsPaginatedResult(arguments[1]) is { } hasResult
                && pagination.HasPaginationParameters(arguments[0]) != hasResult);
        foreach (var arguments in mismatches)
        {
            context.ReportDiagnostic(Diagnostic.Create(QueryingRules.HandlerPagination, handler.Locations[0],
                handler, arguments[0], arguments[1]));
        }
    }
}
