namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "A positional query preserves the incoming paging members individually")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 2)]
    public async Task Analyze_WhenConstructingARequest_TracksItsMembers(string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var request = new PageQuery(SortingParameters: {{sort}}, PaginationParameters: paginationParameters);
                    return new PageQuery(request.PaginationParameters, request.SortingParameters);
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
