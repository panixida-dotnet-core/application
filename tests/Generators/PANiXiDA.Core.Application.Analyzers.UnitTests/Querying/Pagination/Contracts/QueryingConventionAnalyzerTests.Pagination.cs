namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Fact(DisplayName = "Queries pair public page parameters with results in both directions")]
    public async Task Analyze_QueryPagination_HandlesInheritanceWrappersAndGenericDeclarations()
    {
        var diagnostics = await AnalyzeAsync(PaginationUsings + """
            public class Settings<T>
            {
                public T PaginationParameters => default!;
                public SortingParameters SortingParameters => default!;
            }
            public class PageBase
            {
                public PaginationResult<int> Page => default!;
                public static PaginationResult<int> StaticPage => default!;
            }
            public sealed class InheritedEnvelope : PageBase, IReadModel;
            public sealed class AmbiguousEnvelope : PageBase, IReadModel
            {
                public PaginationResult<int> AnotherPage => default!;
            }
            public sealed class GenericEnvelope<T> : PageBase, IReadModel;
            public sealed class Paged : Settings<PaginationParameters>, IQuery<Result<PaginationResult<int>>>;
            public sealed class Wrapped : Settings<PaginationParameters>, IQuery<Result<Task<ValueTask<InheritedEnvelope>>>>;
            public sealed class QueryWithNoPage : Settings<PaginationParameters>, IQuery<Result<int>>;
            public sealed class QueryWithNoParameters : IQuery<Result<PaginationResult<int>>>;
            public sealed class AmbiguousPage : Settings<PaginationParameters>, IQuery<Result<AmbiguousEnvelope>>;
            public sealed class GenericPage : Settings<PaginationParameters>, IQuery<Result<GenericEnvelope<int>>>;
            public sealed class OpenPage<T> : Settings<PaginationParameters>, IQuery<Result<PaginationResult<T>>>;
            public sealed class OpenParameters<T> : Settings<T>, IQuery<Result<PaginationResult<int>>>;
            public sealed class Plain : IQuery<Result<int>>;
            """, projectName: PresentationProject);

        diagnostics.ShouldAllBe(item => item.Id == QueryPagination);
        diagnostics.Select(item => item.GetMessage().Split('\'')[1]).Order(StringComparer.Ordinal).ShouldBe(
            ["AmbiguousPage", "GenericPage", "OpenParameters<T>", "QueryWithNoPage", "QueryWithNoParameters"]);
    }

    [Fact(DisplayName = "Concrete query handlers pair the handled query parameters with their own results")]
    public async Task Analyze_HandlerPagination_UsesItsContractIncludingClosedAndConstrainedQueries()
    {
        var diagnostics = await AnalyzeAsync(PaginationUsings + """
            public abstract class Settings<T>
            {
                public T PaginationParameters => default!;
                public SortingParameters SortingParameters => default!;
            }
            public abstract class PagedQuery : Settings<PaginationParameters>, IQuery<Result<PaginationResult<int>>>;
            public sealed class OpenQuery<T> : Settings<T>, IQuery<Result>;
            public interface IPagedQuery : IQuery<Result<PaginationResult<int>>>
            {
                PaginationParameters PaginationParameters { get; }
                SortingParameters SortingParameters { get; }
            }
            public sealed class Covariant : IQueryHandler<PagedQuery, Result>
            {
                public Task<Result> HandleAsync(PagedQuery query, CancellationToken token) => throw new NotImplementedException();
            }
            public sealed class Closed : IQueryHandler<OpenQuery<PaginationParameters>, Result>
            {
                public Task<Result> HandleAsync(OpenQuery<PaginationParameters> query, CancellationToken token) => throw new NotImplementedException();
            }
            public sealed class ClassConstraint<T> : IQueryHandler<T, Result<PaginationResult<int>>> where T : PagedQuery
            {
                public Task<Result<PaginationResult<int>>> HandleAsync(T query, CancellationToken token) => throw new NotImplementedException();
            }
            public sealed class InterfaceConstraint<T> : IQueryHandler<T, Result<PaginationResult<int>>> where T : IPagedQuery
            {
                public Task<Result<PaginationResult<int>>> HandleAsync(T query, CancellationToken token) => throw new NotImplementedException();
            }
            public abstract class Abstract : IQueryHandler<PagedQuery, Result>
            {
                public abstract Task<Result> HandleAsync(PagedQuery query, CancellationToken token);
            }
            public sealed class ByReferenceQuery : IQuery<Result>
            {
                private PaginationParameters _page = new();
                public ref PaginationParameters PaginationParameters => ref _page;
            }
            public sealed class ByReferenceHandler : IQueryHandler<ByReferenceQuery, Result>
            {
                public Task<Result> HandleAsync(ByReferenceQuery query, CancellationToken token) => throw new NotImplementedException();
            }
            """, projectName: PresentationProject);

        diagnostics.ShouldAllBe(item => item.Id == HandlerPagination);
        diagnostics.Select(item => item.GetMessage().Split('\'')[1]).Order(StringComparer.Ordinal).ShouldBe(
            ["Closed", "Covariant", "InterfaceConstraint<T>"]);
    }
}
