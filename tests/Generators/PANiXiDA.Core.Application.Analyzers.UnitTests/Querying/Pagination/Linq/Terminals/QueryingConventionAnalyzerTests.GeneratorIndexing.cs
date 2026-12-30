namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Indexed projections respect the true generator length beyond the tracked prefix")]
    [InlineData("Enumerable.Repeat(input, length).ElementAt(length - 1)", 0)]
    [InlineData("Enumerable.Repeat(input, length).ElementAtOrDefault(length - 1)", 0)]
    [InlineData("Enumerable.Repeat(input, length).ElementAtOrDefault(length)", 1)]
    [InlineData("Enumerable.Repeat(other, length).ElementAt(length - 1)", 1)]
    [InlineData("Enumerable.Repeat(input, length).ElementAt(^length)", 0)]
    [InlineData("Enumerable.Repeat(input, int.MaxValue).ElementAt(int.MaxValue - 1)", 0)]
    [InlineData("Enumerable.Repeat(input, length).Select(value => value).ElementAt(length - 1)", 0)]
    [InlineData("Enumerable.Range(0, length).Select(value => input).ElementAt(length - 1)", 0)]
    public async Task Analyze_WhenIndexingLongGenerators_UsesTheSummarizedTail(string expression, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    const int length = 4097;
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    sortingParameters = {{expression}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
