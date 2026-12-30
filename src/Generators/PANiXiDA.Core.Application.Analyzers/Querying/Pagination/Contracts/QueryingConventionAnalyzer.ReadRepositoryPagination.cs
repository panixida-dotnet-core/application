using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

public sealed partial class QueryingConventionAnalyzer
{
    private static bool IsReadOperation(IMethodSymbol method)
    {
        return !method.IsStatic && (method.DeclaredAccessibility == Accessibility.Public
            || method is { DeclaredAccessibility: Accessibility.Private, MethodKind: MethodKind.ExplicitInterfaceImplementation });
    }

    private static void AnalyzeReadRepositoryPagination(SymbolAnalysisContext context, IMethodSymbol method,
        PaginationContracts pagination, bool hasPagination)
    {
        if (!IsReadOperation(method))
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
