namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "DistinctBy keeps the first element for each projected key")]
    [InlineData("new[] { 0, 1 }.DistinctBy(_ => 0)", 0)]
    [InlineData("new[] { 0, 1 }.DistinctBy(x => x)", 1)]
    [InlineData("new[] { 0, 0 }.DistinctBy(x => x)", 0)]
    [InlineData("new[] { \"A\", \"a\" }.DistinctBy(x => x, StringComparer.OrdinalIgnoreCase)", 0)]
    [InlineData("new[] { \"A\", \"a\" }.DistinctBy(x => x, StringComparer.Ordinal)", 1)]
    [InlineData("new[] { 1, 2 }.DistinctBy(x => x.ToString())", 1)]
    [InlineData("new[] { 0, 0 }.DistinctBy(x => { sortingParameters = SortingParameters.None; return 0; })", 1)]
    public async Task Analyze_WhenDeduplicatingSelectedKeys_EmitsTheOriginalValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    _ = {{statement}}.Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A guaranteed duplicate still produces an effect if the earlier key was optional")]
    [InlineData("optional.Concat(input).Distinct()", 0)]
    [InlineData("input.Concat(optional).Distinct()", 0)]
    [InlineData("optional.Concat(optional).Distinct()", 1)]
    [InlineData("optional.Concat(input).DistinctBy(x => x)", 0)]
    [InlineData("optional.Distinct()", 1)]
    public async Task Analyze_WhenDeduplicatingOptionalKeys_PreservesGuaranteedEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var input = new[] { 0 };
                    var optional = input.Where(_ => flag);
                    _ = {{statement}}.Select(x => { sortingParameters = saved; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An unresolved distinct key can suppress a downstream callback")]
    [InlineData("values.DistinctBy(_ => key)", 1)]
    [InlineData("values.DistinctBy(selector)", 1)]
    [InlineData("values.DistinctBy(x => x)", 0)]
    [InlineData("values.Distinct(comparer)", 1)]
    [InlineData("values.Distinct()", 0)]
    [InlineData("new[] { key, 1 }.Distinct()", 1)]
    [InlineData("new[] { 1, key }.Distinct()", 1)]
    [InlineData("values.Where(_ => flag).Concat(values).Distinct()", 0)]
    public async Task Analyze_WhenDeduplicatingDynamicKeys_PreservesSkippedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key, bool flag, Func<int, int> selector, System.Collections.Generic.IEqualityComparer<int> comparer)
                {
                    var input = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var values = new[] { 0, 1 };
                    _ = {{statement}}.Skip(1).Select(x => { sortingParameters = input; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
