namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Task.Run preserves the receiver of a scheduled query method")]
    [InlineData("query.GetSorting", 0)]
    [InlineData("query.GetSortingAsync", 0)]
    [InlineData("other.GetSorting", 1)]
    [InlineData("other.GetSortingAsync", 1)]
    public async Task Analyze_WhenSchedulingInstanceMethods_PreservesBoundQueries(string method, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public sealed record Filter(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
                : IQuery<Result<PaginationResult<int>>>
            {
                public SortingParameters GetSorting() => SortingParameters;
                public Task<SortingParameters> GetSortingAsync() => Task.FromResult(SortingParameters);
            }

            public class Mapper
            {
                public async Task<PageQuery> Map(Filter query)
                {
                    var other = query with { SortingParameters = SortingParameters.None };
                    var sorting = await Task.Run({{method}});
                    return new PageQuery(query.PaginationParameters, sorting);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
