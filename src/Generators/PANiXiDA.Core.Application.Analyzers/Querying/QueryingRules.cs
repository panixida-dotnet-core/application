using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying;

internal static class QueryingRules
{
    private const string ParameterNameTitle = "Name querying parameters after their types";
    private const string ParameterNameMessage = "Method parameter '{1}' of type '{0}' must be named '{2}'";
    private const string PropertyNameTitle = "Name query properties after their types";
    private const string PropertyNameMessage = "Query '{0}' has a public property '{2}' of type '{1}' that must be named '{1}'";
    private const string MethodSortingTitle = "Accept sorting parameters when paginating";
    private const string MethodSortingMessage = "Method '{0}' accepting PaginationParameters must also accept SortingParameters";
    private const string QuerySortingTitle = "Expose sorting parameters on paginated queries";
    private const string QuerySortingMessage = "Query '{0}' with a public PaginationParameters property must also have a public SortingParameters property";
    private const string QueryPaginationTitle = "Pair query pagination parameters and results";
    private const string QueryPaginationMessage = "Query '{0}' must pair a public PaginationParameters property with a paginated result in '{1}'";
    private const string HandlerPaginationTitle = "Pair query handler pagination parameters and results";
    private const string HandlerPaginationMessage = "Query handler '{0}' must pair a public PaginationParameters property on '{1}' with a paginated result '{2}'";
    private const string ReadRepositoryPaginationTitle = "Pair read repository pagination parameters and results";
    private const string ReadRepositoryPaginationMessage = "Read repository method '{0}' must pair a PaginationParameters parameter with a PaginationResult<T> result";

    private const string ForwardingTitle = "Forward pagination and sorting inputs";
    private const string ForwardingMessage = "Pass the incoming '{0}' to '{1}' instead of replacing it";

    internal static readonly DiagnosticDescriptor ParameterName = Create(
        ApplicationDiagnosticIds.QueryingParameterName, ParameterNameTitle, ParameterNameMessage);
    internal static readonly DiagnosticDescriptor PropertyName = Create(
        ApplicationDiagnosticIds.QueryingPropertyName, PropertyNameTitle, PropertyNameMessage);
    internal static readonly DiagnosticDescriptor MethodSorting = Create(
        ApplicationDiagnosticIds.MethodSortingParameters, MethodSortingTitle, MethodSortingMessage);
    internal static readonly DiagnosticDescriptor QuerySorting = Create(
        ApplicationDiagnosticIds.QuerySortingParameters, QuerySortingTitle, QuerySortingMessage);
    internal static readonly DiagnosticDescriptor QueryPagination = Create(
        ApplicationDiagnosticIds.QueryPaginationPair, QueryPaginationTitle, QueryPaginationMessage);
    internal static readonly DiagnosticDescriptor HandlerPagination = Create(
        ApplicationDiagnosticIds.QueryHandlerPaginationPair, HandlerPaginationTitle, HandlerPaginationMessage);
    internal static readonly DiagnosticDescriptor ReadRepositoryPagination = Create(
        ApplicationDiagnosticIds.ReadRepositoryPaginationPair, ReadRepositoryPaginationTitle, ReadRepositoryPaginationMessage);

    internal static readonly DiagnosticDescriptor Forwarding = Create(
        ApplicationDiagnosticIds.PageInputForwarding, ForwardingTitle, ForwardingMessage);

    internal static ImmutableArray<DiagnosticDescriptor> All { get; } =
        [ParameterName, PropertyName, MethodSorting, QuerySorting, QueryPagination, HandlerPagination, ReadRepositoryPagination, Forwarding];

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(id, title, message, ApplicationConventions.DiagnosticCategory, DiagnosticSeverity.Warning, isEnabledByDefault: true);
    }
}
