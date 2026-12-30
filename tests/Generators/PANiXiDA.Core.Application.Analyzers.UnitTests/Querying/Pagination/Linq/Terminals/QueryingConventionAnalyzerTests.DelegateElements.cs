namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Delegate elements and defaults are data unless the overload declares a callback")]
    [InlineData("_ = values.FirstOrDefault(change);", 0)]
    [InlineData("_ = values.SingleOrDefault(change);", 0)]
    [InlineData("_ = values.LastOrDefault(change);", 0)]
    [InlineData("_ = values.FirstOrDefault(item => true, change);", 0)]
    [InlineData("_ = values.FirstOrDefault(item => { change(); return true; }, noop);", 1)]
    [InlineData("_ = values.Contains(change);", 0)]
    [InlineData("_ = values.Append(change).ToList();", 0)]
    [InlineData("_ = values.Aggregate(change, (acc, item) => item);", 0)]
    [InlineData("_ = values.Aggregate(change, (acc, item) => { acc(); return item; });", 1)]
    [InlineData("sortingParameters = SortingParameters.None; _ = values.FirstOrDefault(noop);", 1)]
    public async Task Analyze_WhenSequencesContainDelegates_InvokesOnlyCallbacks(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    Action noop = () => { };
                    Action change = () => sortingParameters = SortingParameters.None;
                    var values = new[] { noop };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
