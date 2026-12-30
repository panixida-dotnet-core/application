namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Closures inherit the enclosing state at lambda creation and local function calls")]
    [InlineData("var sort = query.SortingParameters;", 0)]
    [InlineData("var sort = query.SortingParameters; sort = SortingParameters.None;", 2)]
    [InlineData("var sort = SortingParameters.None;", 2)]
    public async Task Analyze_WhenAFunctionCapturesAnAlias_UsesTheEnclosingState(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Handler(IProducts products)
            {
                public Task<PaginationResult<int>> Handle(PageQuery query)
                {
                    var request = query;
                    {{statement}}
                    Task<PaginationResult<int>> Local() => products.Read(request.PaginationParameters, sort);
                    Func<Task<PaginationResult<int>>> callback = Local;
                    _ = Local();
                    return Task.Run(() => products.Read(request.PaginationParameters, sort));
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A stored delegate reads captured variables at invocation")]
    [InlineData("sortingParameters = SortingParameters.None; return create();", 1)]
    [InlineData("var callback = create; sortingParameters = SortingParameters.None; return callback();", 1)]
    [InlineData("var saved = sortingParameters; sortingParameters = SortingParameters.None; sortingParameters = saved; return create();", 0)]
    [InlineData("var result = create(); sortingParameters = SortingParameters.None; return result;", 0)]
    [InlineData("_ = create(); sortingParameters = SortingParameters.None; return create();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; return Invoke(create);", 1)]
    [InlineData("return create();", 0)]
    public async Task Analyze_WhenInvokingAStoredDelegate_UsesReachableValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public static PageQuery Invoke(Func<PageQuery> callback) => callback();
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    Func<PageQuery> create = () => new PageQuery(paginationParameters, sortingParameters);
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Returning a delegate exposes the captured values at the return site")]
    [InlineData("return create;", 0)]
    [InlineData("sortingParameters = SortingParameters.None; return create;", 1)]
    [InlineData("var copy = create; sortingParameters = SortingParameters.None; return copy;", 1)]
    [InlineData("var saved = sortingParameters; sortingParameters = SortingParameters.None; sortingParameters = saved; return create;", 0)]
    public async Task Analyze_WhenReturningADelegate_TracksCapturedValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public Func<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    Func<PageQuery> create = () => new PageQuery(paginationParameters, sortingParameters);
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Closures must forward outer query inputs unless the function is static")]
    [InlineData("query.SortingParameters", 0)]
    [InlineData("SortingParameters.None", 2)]
    public async Task Analyze_WhenAFunctionCapturesAQuery_TracksTheOuterInputs(string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Handler(IProducts products)
            {
                public Task<PaginationResult<int>> Handle(PageQuery query)
                {
                    static PageQuery Cached() => new(new PaginationParameters(1, 10), SortingParameters.None);
                    Task<PaginationResult<int>> Local() => products.Read(query.PaginationParameters, {{sort}});
                    return Task.Run(() => products.Read(query.PaginationParameters, {{sort}}));
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
