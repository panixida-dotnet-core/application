namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Custom comparisons may be skipped when a filtered sequence has fewer than two items")]
    [InlineData("values.Where(_ => flag).OrderBy(x => x, comparer)", 1)]
    [InlineData("values.OrderBy(x => x, comparer)", 0)]
    [InlineData("values.Where(_ => flag).Append(1).OrderBy(x => x, comparer)", 1)]
    [InlineData("values.Where(_ => flag).Append(1).Append(2).OrderBy(x => x, comparer)", 0)]
    [InlineData("values.Take(1).OrderBy(x => x, comparer)", 1)]
    [InlineData("values.Where(_ => flag).OrderByDescending(x => x, comparer)", 1)]
    public async Task Analyze_WhenOrderingOptionalItems_MergesSkippedComparerWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var values = new[] { 1, 2 };
                    var comparer = System.Collections.Generic.Comparer<int>.Create((a,b) => { sortingParameters = saved; return 0; });
                    _ = {{statement}}.ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Secondary comparers run only for groups with possible primary ties")]
    [InlineData("values.OrderBy(x => x).ThenBy(x => x, comparer)", 1)]
    [InlineData("values.OrderBy(x => 1).ThenBy(x => x, comparer)", 0)]
    [InlineData("values.OrderBy(selector).ThenBy(x => x, comparer)", 1)]
    [InlineData("values.OrderBy(x => x).ThenByDescending(x => x, comparer)", 1)]
    [InlineData("values.OrderBy(x => 1).ThenBy(x => x).ThenBy(x => x, comparer)", 1)]
    [InlineData("new[] { 1, 2, 2 }.OrderBy(x => x).ThenBy(x => x, comparer)", 0)]
    [InlineData("new[] { 1, 2, 2 }.Where(_ => flag).OrderBy(x => x).ThenBy(x => x, comparer)", 1)]
    public async Task Analyze_WhenComparingSecondaryKeys_RequiresAPossibleTie(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, Func<int,int> selector)
                {
                    var input = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var values = new[] { 1, 2 };
                    var comparer = System.Collections.Generic.Comparer<int>.Create((a,b) => { sortingParameters = input; return 0; });
                    _ = {{statement}}.ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
