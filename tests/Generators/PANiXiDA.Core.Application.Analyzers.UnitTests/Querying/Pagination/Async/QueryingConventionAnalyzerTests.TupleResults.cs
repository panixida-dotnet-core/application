namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Task batches and ordinary tuple results retain their distinct shapes")]
    [InlineData("var (sort, _) = await Task.FromResult((input, 0)); sortingParameters = sort;", 0)]
    [InlineData("var (sort, _) = await Task.FromResult((SortingParameters.None, 0)); sortingParameters = sort;", 1)]
    [InlineData("var (_, sort) = await Task.FromResult((0, input)).ConfigureAwait(false); sortingParameters = sort;", 0)]
    [InlineData("var pair = Task.FromResult((input, SortingParameters.None)); sortingParameters = (await pair).Item1;", 0)]
    [InlineData("var pair = Task.FromResult((input, SortingParameters.None)); sortingParameters = (await pair).Item2;", 1)]
    [InlineData("var pairs = await Task.WhenAll(Task.FromResult((input, 0))); sortingParameters = pairs[0].Item1;", 0)]
    [InlineData("var pairs = await Task.WhenAll(Task.FromResult((SortingParameters.None, 0))); sortingParameters = pairs[0].Item1;", 1)]
    [InlineData("var tasks = Task.WhenAll(Task.FromResult(input)); sortingParameters = (await tasks)[0];", 0)]
    public async Task Analyze_WhenAwaitingTuples_PreservesMemberOrigins(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
