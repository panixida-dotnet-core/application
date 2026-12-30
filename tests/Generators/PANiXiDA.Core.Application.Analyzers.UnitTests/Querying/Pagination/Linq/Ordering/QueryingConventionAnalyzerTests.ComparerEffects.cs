namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Nonlocal helper selectors follow call forwarding and unknown keys merge possible origins")]
    [InlineData("new[] { sortingParameters }.Select(Normalize).First()", 0)]
    [InlineData("new[] { SortingParameters.None }.Select(Normalize).First()", 1)]
    [InlineData("values.OrderBy(value => value == SortingParameters.None ? 0 : 1).First()", 1)]
    [InlineData("values.OrderBy(value => value == SortingParameters.None ? 0 : 1).ThenBy(value => 0).First()", 1)]
    [InlineData("values.OrderBy(value => 0).ThenBy(value => value == SortingParameters.None ? 0 : 1).First()", 1)]
    [InlineData("values.OrderBy(value => (string?)null).First()", 0)]
    [InlineData("new[] { sortingParameters, sortingParameters }.OrderBy(value => Marker(value)).First()", 0)]
    public async Task Analyze_WhenSelectingByAnUnknownOrder_PreservesEveryCandidate(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private static SortingParameters Normalize(SortingParameters sortingParameters) => sortingParameters;
                private static int Marker(SortingParameters sortingParameters) => sortingParameters.GetHashCode();
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters, SortingParameters.None };
                    var result = {{statement}};
                    return new PageQuery(paginationParameters, result);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Optional ordering inputs also make key selector effects optional")]
    [InlineData("source.OrderBy(x => { sortingParameters = saved; return x; })", 1)]
    [InlineData("source.OrderBy(x => 0).ThenBy(x => { sortingParameters = saved; return x; })", 1)]
    [InlineData("source.Append(1).OrderBy(x => { sortingParameters = saved; return x; })", 0)]
    public async Task Analyze_WhenOrderingWithAnOptionalKey_MergesSkippedEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    var source = new[] { 0 }.Where(x => flag);
                    sortingParameters = SortingParameters.None;
                    _ = {{statement}}.ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
