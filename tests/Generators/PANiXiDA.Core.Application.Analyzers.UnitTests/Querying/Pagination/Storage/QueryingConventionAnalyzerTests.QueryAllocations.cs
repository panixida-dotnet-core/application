namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Repeated calls to a query factory keep independent member assignments")]
    [InlineData("second.SortingParameters = SortingParameters.None; sortingParameters = first.SortingParameters;", 0)]
    [InlineData("first.SortingParameters = SortingParameters.None; sortingParameters = second.SortingParameters;", 0)]
    [InlineData("second.SortingParameters = SortingParameters.None; sortingParameters = second.SortingParameters;", 1)]
    [InlineData("first.SortingParameters = SortingParameters.None; sortingParameters = first.SortingParameters;", 1)]
    [InlineData("var alias = first; alias.SortingParameters = SortingParameters.None; sortingParameters = first.SortingParameters;", 1)]
    public async Task Analyze_WhenFactoriesAllocateQueries_WritesStayWithTheResult(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    Mutable Make() => new Mutable { PaginationParameters = paginationParameters, SortingParameters = sortingParameters };
                    var first = Make();
                    var second = Make();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
