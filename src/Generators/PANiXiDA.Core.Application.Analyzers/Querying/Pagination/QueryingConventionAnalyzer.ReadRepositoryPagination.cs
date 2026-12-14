using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

public sealed partial class QueryingConventionAnalyzer
{
    private static void AnalyzeReadRepositoryPagination(SymbolAnalysisContext context, IMethodSymbol method,
        PaginationContracts pagination, bool hasPagination)
    {
        if (method.IsStatic || (method.DeclaredAccessibility != Accessibility.Public
            && method is not { DeclaredAccessibility: Accessibility.Private, MethodKind: MethodKind.ExplicitInterfaceImplementation }))
        {
            return;
        }

        var hasResult = method.RefKind == RefKind.None
            ? pagination.IsPaginatedResult(method.ReturnType, allowReadModelEnvelope: false)
            : false;
        if (hasResult is { } isPaginated && hasPagination != isPaginated)
        {
            context.ReportDiagnostic(Diagnostic.Create(QueryingRules.ReadRepositoryPagination, method.Locations[0], method));
        }
    }
}
