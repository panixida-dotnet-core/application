namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Join projects matching pairs and GroupJoin projects every outer element")]
    [InlineData("one.Join(one, x => x, x => x, reset).ToArray()", 1)]
    [InlineData("one.Join(two, x => x, x => x, reset).ToArray()", 0)]
    [InlineData("one.Join(empty, x => x, x => x, reset).ToList()", 0)]
    [InlineData("empty.Join(one, x => x, x => { sortingParameters = SortingParameters.None; return x; }, reset).ToArray()", 0)]
    [InlineData("one.Join(one, x => x, x => x, reset)", 0)]
    [InlineData("one.GroupJoin(empty, x => x, x => x, (x,items) => { sortingParameters = SortingParameters.None; return x; }).ToArray()", 1)]
    [InlineData("one.GroupJoin(two, x => x, x => x, (x,items) => items.Select(y => reset(x,y)).ToArray()).ToArray()", 0)]
    [InlineData("one.GroupJoin(one, x => x, x => x, (x,items) => items.Select(y => reset(x,y)).ToArray()).ToArray()", 1)]
    [InlineData("one.Join(two, x => key, x => x, reset).ToArray()", 1)]
    [InlineData("one.Join(two, selector, x => x, reset).ToArray()", 1)]
    [InlineData("one.Join(two, x => x, x => key, reset).ToArray()", 1)]
    [InlineData("one.Join(two, x => \"a\", x => \"A\", reset, StringComparer.OrdinalIgnoreCase).First()", 1)]
    [InlineData("one.Join(two, x => (string)null, x => (string)null, reset).ToArray()", 0)]
    [InlineData("one.Join(one, x => x, x => x, reset).GetEnumerator().MoveNext()", 1)]
    [InlineData("one.Join(two, x => x, x => x, reset, comparer).ToArray()", 1)]
    [InlineData("one.GroupJoin(two, x => x, x => x, (x,items) => items.Select(y => reset(x,y)).ToArray(), comparer).ToArray()", 1)]
    [InlineData("one.Join(two, x => x, x => x, reset, null).ToArray()", 0)]
    public async Task Analyze_WhenMatchingJoinKeys_ExecutesTheApplicableResultSelector(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key, Func<int, int> selector, System.Collections.Generic.IEqualityComparer<int> comparer)
                {
                    var one = new[] { 1 };
                    var two = new[] { 2 };
                    var empty = new int[0];
                    Func<int, int, int> reset = (x, y) => { sortingParameters = SortingParameters.None; return x; };
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
