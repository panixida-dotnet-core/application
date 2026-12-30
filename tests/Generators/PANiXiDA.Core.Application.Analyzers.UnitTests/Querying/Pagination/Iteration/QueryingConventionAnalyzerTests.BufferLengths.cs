namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Merged iterators preserve values and optional side effects beyond the shortest buffer")]
    [InlineData("flag ? new[] { input, other } : new[] { input }", 1)]
    [InlineData("flag ? new[] { input } : new[] { input, other }", 1)]
    [InlineData("flag ? new[] { input, input } : new[] { input }", 0)]
    [InlineData("flag ? new[] { input, input } : new[] { input, other }", 1)]
    [InlineData("flag ? new[] { other } : new[] { other, input }", 0)]
    [InlineData("flag ? new[] { input } : new[] { input }", 0)]
    public async Task Analyze_WhenAdvancingDifferentLengths_ConsidersLongerAlternatives(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    System.Collections.Generic.IEnumerable<SortingParameters> values = {{statement}};
                    var cursor = values.GetEnumerator();
                    cursor.MoveNext();
                    if (cursor.MoveNext()) sortingParameters = cursor.Current;
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
