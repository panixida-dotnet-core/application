namespace PANiXiDA.Core.Application.Shared;

internal static class ApplicationMetadataNames
{
    internal const string ApplicationNamespace = "PANiXiDA.Core.Application";
    internal const string QueryingNamespace = ApplicationNamespace + ".Querying";
    internal const string MediatorNamespace = ApplicationNamespace + ".Messaging.Mediator";
    internal const string Query = MediatorNamespace + ".Contracts.IQuery`1";
    internal const string QueryHandler = MediatorNamespace + ".Handlers.IQueryHandler`2";
    internal const string PaginationParameters = QueryingNamespace + ".Pagination.PaginationParameters";
    internal const string PaginationResult = QueryingNamespace + ".Pagination.PaginationResult`1";
    internal const string SortingParameters = QueryingNamespace + ".Sorting.SortingParameters";
    internal const string ReadRepository = ApplicationNamespace + ".Persistence.IReadRepository`1";
    internal const string ReadModel = QueryingNamespace + ".IReadModel";
    internal const string SortingParametersValidator = QueryingNamespace + ".Sorting.SortingParametersValidator";
    internal const string ResultPatternAssembly = "PANiXiDA.Core.ResultPattern";
    internal const string Result = ResultPatternAssembly + ".Result`1";

    internal const string CompilerGeneratedAttribute = "System.Runtime.CompilerServices.CompilerGeneratedAttribute";
    internal const string SystemNamespace = "System";
    internal const string SystemNamespacePrefix = SystemNamespace + NamespaceSeparator;
    internal const string Guid = SystemNamespacePrefix + "Guid";
    internal const string DateTimeOffset = SystemNamespacePrefix + "DateTimeOffset";
    internal const string DateOnly = SystemNamespacePrefix + "DateOnly";
    internal const string TimeOnly = SystemNamespacePrefix + "TimeOnly";
    internal const string TimeSpan = SystemNamespacePrefix + "TimeSpan";
    internal const string TaskFactory = SystemNamespacePrefix + "Threading.Tasks.Task";
    internal const string ValueTaskFactory = SystemNamespacePrefix + "Threading.Tasks.ValueTask";
    internal const string Task = TaskFactory + "`1";
    internal const string ValueTask = ValueTaskFactory + "`1";

    internal const string NamespaceSeparator = ".";
    internal const string GlobalNamespacePrefix = "global::";
}
