namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Selecting one element projects only the requested item when the source supports indexing")]
    [InlineData("values.Select(swap).ElementAt(1)", 1)]
    [InlineData("values.Select(swap).ElementAt(^1)", 1)]
    [InlineData("values.Select(swap).ElementAtOrDefault(1)", 1)]
    [InlineData("values.Select(swap).Last()", 1)]
    [InlineData("values.Select(swap).LastOrDefault()", 1)]
    [InlineData("values.ToList().Select(swap).ElementAt(1)", 1)]
    [InlineData("values.Select(swap).ElementAtOrDefault(3)", 0)]
    [InlineData("values.Select(swap).LastOrDefault(0)", 1)]
    [InlineData("values.Select(swap).Last(x => true)", 0)]
    [InlineData("values.Select((x,i) => swap(x)).ElementAt(1)", 0)]
    [InlineData("values.Where(_ => true).Select(swap).ElementAt(1)", 0)]
    [InlineData("values.Where(_ => flag).ToArray().Select(swap).ElementAtOrDefault(1)", 1)]
    [InlineData("values.Select(swap).Concat(values).ElementAt(1)", 0)]
    [InlineData("values.Select(swap).Select(swap).ElementAt(1)", 0)]
    public async Task Analyze_WhenProjectingAnIndexedSource_InvokesOnlyRequiredSelectors(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var alternate = SortingParameters.None;
                    var values = new[] { 0, 1 };
                    Func<int, int> swap = x => { (sortingParameters, alternate) = (alternate, sortingParameters); return x; };
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
