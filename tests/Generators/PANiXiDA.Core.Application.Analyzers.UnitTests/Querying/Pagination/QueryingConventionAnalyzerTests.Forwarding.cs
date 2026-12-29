namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string PageSource = RepositoryUsings + """
        using System.Linq;
        using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;

        public sealed record PageQuery(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
            : IQuery<Result<PaginationResult<int>>>;

        public interface IProducts : IReadRepository<int>
        {
            Task<PaginationResult<int>> Read(PaginationParameters paginationParameters, SortingParameters sortingParameters);
        }

        """;

    [Fact(DisplayName = "Repository contracts, query factories and wrapped results require sorting while a slice of an ordered query does not")]
    public async Task Analyze_WhenPagingIsSeparateFromSorting_ChecksOnlyPageContracts()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public interface IInvalid : IReadRepository<int>
            {
                Task<PaginationResult<int>> Read(PaginationParameters paginationParameters);
                void Missing(PaginationParameters paginationParameters);
            }
            public abstract class Store : IReadRepository<int>
            {
                public abstract Task<bool> ExistsByIdAsync(int id, CancellationToken token);
                public abstract Task<bool> AnyAsync(CancellationToken token);
                protected virtual IQueryable<T> ApplyPagination<T>(IQueryable<T> query, PaginationParameters paginationParameters)
                    => query.Skip(paginationParameters.Skip).Take(paginationParameters.Take);
                protected abstract Task<Result<PaginationResult<int>>> Load(PaginationParameters paginationParameters);
                internal abstract PageQuery Create(PaginationParameters paginationParameters);
                private void Sort(SortingParameters sortingParameters) { }
            }
            """);

        diagnostics.Count(item => item.Id == ReadRepositoryPagination).ShouldBe(1);
        diagnostics.Count(item => item.Id == MethodSorting).ShouldBe(4);
        diagnostics.ShouldNotContain(item => item.GetMessage().Contains("ApplyPagination"));
    }

    [Theory(DisplayName = "A handler forwards both inputs, including aliases and sorting transformations")]
    [InlineData("query.PaginationParameters", "query.SortingParameters", 0)]
    [InlineData("query.PaginationParameters", "First(query.SortingParameters)", 0)]
    [InlineData("query.PaginationParameters", "query.SortingParameters.WithDefault(SortingParameters.None)", 0)]
    [InlineData("query.PaginationParameters", "alias", 0)]
    [InlineData("request.PaginationParameters", "request.SortingParameters", 0)]
    [InlineData("query.PaginationParameters", "changed.SortingParameters", 1)]
    [InlineData("query.PaginationParameters", "IncomingFromCache().SortingParameters", 1)]
    [InlineData("query.PaginationParameters", "((PageQuery)request).SortingParameters", 0)]
    [InlineData("new PaginationParameters(1, 10)", "SortingParameters.None", 2)]
    [InlineData("query.PaginationParameters", "SortingParameters.None", 1)]
    [InlineData("query.PaginationParameters", "other.SortingParameters", 1)]
    [InlineData("query.PaginationParameters", "replaced", 1)]
    [InlineData("query.PaginationParameters", "empty", 1)]
    [InlineData("query.PaginationParameters", "flag ? query.SortingParameters : SortingParameters.None", 1)]
    [InlineData("query.PaginationParameters", "flag ? SortingParameters.None : query.SortingParameters", 1)]
    public async Task Analyze_WhenCallingReadRepository_TracksArguments(string page, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public sealed class Handler(IProducts products, PageQuery other, bool flag)
                : IQueryHandler<PageQuery, Result<PaginationResult<int>>>
            {
                public async Task<Result<PaginationResult<int>>> HandleAsync(PageQuery query, CancellationToken token)
                {
                    var request = query;
                    var changed = request;
                    changed = other;
                    var alias = query.SortingParameters;
                    var replaced = alias;
                    replaced = SortingParameters.None;
                    SortingParameters empty;
                    empty = SortingParameters.None;
                    var result = await products.Read(sortingParameters: {{sort}}, paginationParameters: {{page}});
                    return Result.Success(result);
                }

                private PageQuery IncomingFromCache() => other;
                private static SortingParameters First(SortingParameters sortingParameters) => sortingParameters;
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Overwriting the original query or a paging input breaks forwarding")]
    [InlineData("query = other;", "query.PaginationParameters", "query.SortingParameters", 2)]
    [InlineData("sortingParameters = SortingParameters.None;", "paginationParameters", "sortingParameters", 1)]
    [InlineData("sortingParameters = sortingParameters.WithDefault(SortingParameters.None);", "paginationParameters", "sortingParameters", 0)]
    [InlineData("SortingParameters sort; sort = sortingParameters;", "paginationParameters", "sort", 0)]
    [InlineData("Replace(ref sortingParameters);", "paginationParameters", "sortingParameters", 1)]
    [InlineData("Reset(out paginationParameters);", "paginationParameters", "sortingParameters", 1)]
    [InlineData("(sortingParameters, _) = (SortingParameters.None, 1);", "paginationParameters", "sortingParameters", 1)]
    [InlineData("var request = query; query = other;", "request.PaginationParameters", "request.SortingParameters", 0)]
    public async Task Analyze_WhenAnInputChanges_ChecksWritesBeforeUse(string statement, string page, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(PageQuery other)
            {
                public PageQuery Map(PageQuery query, PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                    return new PageQuery({{page}}, {{sort}});
                }

                private static void Replace(ref SortingParameters sortingParameters) => sortingParameters = SortingParameters.None;
                private static void Reset(out PaginationParameters paginationParameters) => paginationParameters = new(1, 10);
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Only an overwrite of the forwarded member invalidates a mutable request and its aliases")]
    [InlineData("query.Search = query.Search.Trim();", 0)]
    [InlineData("request.SortingParameters = SortingParameters.None;", 1)]
    [InlineData("var saved = query.SortingParameters; request.SortingParameters = SortingParameters.None; query.SortingParameters = saved;", 0)]
    [InlineData("var saved = query.SortingParameters; query.SortingParameters = SortingParameters.None; request.SortingParameters = saved;", 0)]
    [InlineData("var saved = query.SortingParameters; if (query.Search.Length > 0) query.SortingParameters = SortingParameters.None;", 1)]
    [InlineData("query.SortingParameters = query.SortingParameters.WithDefault(SortingParameters.None);", 0)]
    [InlineData("query.PaginationParameters = new(1, 10);", 1)]
    public async Task Analyze_WhenQueryMembersAreAssigned_TracksOnlyTheMatchingInput(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mutable : IQuery<Result<PaginationResult<int>>>
            {
                public string Search { get; set; } = "";
                public PaginationParameters PaginationParameters { get; set; } = new(1, 10);
                public SortingParameters SortingParameters { get; set; } = SortingParameters.None;
            }
            public class Mapper
            {
                public PageQuery Map(Mutable query)
                {
                    var request = query;
                    {{statement}}
                    return new PageQuery(query.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Additional out parameters are destinations, never incoming values")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenAQueryFactoryHasOutputs_ChecksOnlyTheInputs(string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public abstract class Mapper
            {
                public abstract PageQuery Create(PaginationParameters paginationParameters, SortingParameters sortingParameters,
                    out SortingParameters effective);
                public abstract PageQuery Read(out PaginationParameters page, SortingParameters sortingParameters);
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    _ = Read(out _, SortingParameters.None);
                    return Create(paginationParameters, {{sort}}, out var effective);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Fact(DisplayName = "Page factories, query constructors and paging helpers forward the original typed parameters")]
    public async Task Analyze_WhenPassingPageInputs_RejectsReplacementsAtEachBoundary()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public class Endpoints
            {
                public static readonly PageQuery Cached = Map(new PaginationParameters(1, 5), SortingParameters.None);
                private static PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => new(paginationParameters, sortingParameters);
                private static PageQuery Lost(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => new(paginationParameters, SortingParameters.None);
                private static PageQuery Endpoint(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => Map(paginationParameters, default!);
                private static PageQuery Standalone() => Map(new PaginationParameters(1, 5), SortingParameters.None);
                private static void Slice(PaginationParameters paginationParameters) { }
                private static PaginationResult<int> Page(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => throw new NotSupportedException();
                private static PaginationResult<int> Load(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    Slice(new PaginationParameters(1, 1));
                    return Page(paginationParameters, SortingParameters.None);
                }
                private static void Sort(SortingParameters sortingParameters) => First(SortingParameters.None);
                private static PageQuery First(SortingParameters sortingParameters) => throw new NotSupportedException();
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding, Forwarding, Forwarding]);
    }
}
