namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Scheduled delegates apply each callback in order and use the final result")]
    [InlineData("sortingParameters = await Task.Run(reset + keep);", 0)]
    [InlineData("sortingParameters = await Task.Run(keep + reset);", 1)]
    [InlineData("var work = Task.Run(reset + keep); _ = await work; sortingParameters = await work;", 0)]
    [InlineData("var work = Task.Run(keep + reset); _ = await work; sortingParameters = await work;", 1)]
    [InlineData("Action set = () => sortingParameters = input; Action clear = () => sortingParameters = SortingParameters.None; await Task.Run(clear + set);", 0)]
    [InlineData("Action set = () => sortingParameters = input; Action clear = () => sortingParameters = SortingParameters.None; await Task.Run(set + clear);", 1)]
    [InlineData("var callbacks = flag ? reset + keep : keep + reset; sortingParameters = await Task.Run(callbacks);", 1)]
    [InlineData("Func<SortingParameters> read = () => sortingParameters; Func<SortingParameters> clear = () => sortingParameters = SortingParameters.None; sortingParameters = await Task.Run(clear + read);", 1)]
    public async Task Analyze_WhenSchedulingMulticastDelegates_PreservesOrder(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    Func<SortingParameters> keep = () => input;
                    Func<SortingParameters> reset = () => SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
