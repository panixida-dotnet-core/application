namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Min and Max preserve the first tied element and merge unresolved comparisons")]
    [InlineData("values.Min(tie)", 1)]
    [InlineData("values.Max(tie)", 1)]
    [InlineData("values.Reverse().Min(tie)", 0)]
    [InlineData("values.Reverse().Max(tie)", 0)]
    [InlineData("values.Max(greater)", 0)]
    [InlineData("values.Min(greater)", 1)]
    [InlineData("values.Min(external)", 1)]
    [InlineData("values.Max(external)", 1)]
    [InlineData("values.MinBy(x => 0)", 1)]
    [InlineData("values.Reverse().MaxBy(x => 0)", 0)]
    [InlineData("values.MaxBy(x => flag)", 1)]
    [InlineData("values.Min(x => sortingParameters)", 0)]
    [InlineData("values.Max(x => SortingParameters.None)", 1)]
    public async Task Analyze_WhenSelectingAnExtremum_HonorsComparisons(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, System.Collections.Generic.IComparer<SortingParameters> external)
                {
                    var values = new[] { SortingParameters.None, sortingParameters };
                    var tie = System.Collections.Generic.Comparer<SortingParameters>.Create((a, b) => 0);
                    var greater = System.Collections.Generic.Comparer<SortingParameters>.Create((a, b) => 1);
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Extrema evaluate selectors and comparisons as items arrive")]
    [InlineData("new[] { 2, 1 }.Min()", 0)]
    [InlineData("new[] { 1, 2, 3, 4 }.Select(selector).Max()", 0)]
    [InlineData("new string[] { null }.Min()", 0)]
    [InlineData("new[] { 1, 2, 3, 4 }.Min(selector)", 0)]
    [InlineData("new[] { unknown, 1, 2 }.Max()", 0)]
    [InlineData("new[] { 1, unknown, 2 }.Max()", 0)]
    [InlineData("new[] { 1, 2 }.Max()", 0)]
    [InlineData("new[] { 1, 2 }.Min(System.Collections.Generic.Comparer<int>.Create((a,b) => { sortingParameters = SortingParameters.None; return a.CompareTo(b); }))", 1)]
    [InlineData("new[] { 1 }.Max(System.Collections.Generic.Comparer<int>.Create((a,b) => { sortingParameters = SortingParameters.None; return 0; }))", 0)]
    [InlineData("new[] { 1, 2 }.Min(x => { sortingParameters = SortingParameters.None; return x; })", 1)]
    [InlineData("new string[] { null, \"abc\" }.Max()", 0)]
    public async Task Analyze_WhenConsumingAnExtremum_PreservesSideEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int unknown, Func<int, int> selector)
                {
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
