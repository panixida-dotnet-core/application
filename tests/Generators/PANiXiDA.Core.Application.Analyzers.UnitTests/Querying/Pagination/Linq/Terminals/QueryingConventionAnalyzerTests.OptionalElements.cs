namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "An optional reduction preserves the accumulator when the element is absent")]
    [InlineData("input.Where(_ => flag).Aggregate(SortingParameters.None, (acc, value) => value)", 1)]
    [InlineData("input.Where(_ => flag).Aggregate(sortingParameters, (acc, value) => value)", 0)]
    [InlineData("replacement.Where(_ => flag).Aggregate(sortingParameters, (acc, value) => value)", 1)]
    [InlineData("input.Where(_ => flag).Concat(replacement).Aggregate((acc, value) => acc)", 1)]
    [InlineData("input.Concat(replacement.Where(_ => flag)).Aggregate((acc, value) => acc)", 0)]
    [InlineData("replacement.Where(_ => flag).Concat(input).Aggregate((acc, value) => value)", 0)]
    public async Task Analyze_WhenReducingOptionalInputs_RetainsTheSkippedValue(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = new[] { sortingParameters };
                    var replacement = new[] { SortingParameters.None };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "ElementAt tracks all possible positions after optional inputs")]
    [InlineData("optional.Concat(replacement).ElementAt(0)", 1)]
    [InlineData("optional.Concat(replacement).ElementAtOrDefault(0)!", 1)]
    [InlineData("optional.Concat(replacement).ElementAt(1)", 1)]
    [InlineData("optional.Concat(new[] { sortingParameters }).ElementAt(0)", 0)]
    [InlineData("optional.Concat(new[] { sortingParameters }).ElementAtOrDefault(1)!", 1)]
    [InlineData("replacement.Concat(optional).ElementAt(^1)", 1)]
    [InlineData("replacement.Concat(optional).ElementAt(^2)", 1)]
    [InlineData("optional.Concat(new[] { sortingParameters }).ElementAt(^1)", 0)]
    [InlineData("optional.ElementAtOrDefault(^1)!", 1)]
    [InlineData("optional.ElementAtOrDefault(index)!", 1)]
    [InlineData("optional.ElementAtOrDefault(^index)!", 1)]
    [InlineData("optional.ElementAtOrDefault(-1)!", 1)]
    public async Task Analyze_WhenIndexingAnOptionalSequence_MergesPossibleValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, int index)
                {
                    var optional = new[] { sortingParameters }.Where(_ => flag);
                    var replacement = new[] { SortingParameters.None };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Materialized indexers use the possible runtime positions of optional members")]
    [InlineData("source.ToArray()[0]", 1)]
    [InlineData("source.ToList()[0]", 1)]
    [InlineData("source.ToArray()[1]", 1)]
    [InlineData("new[] { sortingParameters }.Where(_ => flag).Append(sortingParameters).ToArray()[0]", 0)]
    [InlineData("source.Append(sortingParameters).ToArray()[1]", 1)]
    public async Task Analyze_WhenIndexingMaterializedResults_ConsidersMissingMembers(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var source = new[] { sortingParameters }.Where(_ => flag).Concat(new[] { SortingParameters.None });
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Optional inputs contribute a range of consumed positions to Skip and Take")]
    [InlineData("optional.Concat(new[] { 1 }).Skip(1)", 1)]
    [InlineData("optional.Concat(new[] { 1, 2 }).Skip(1)", 0)]
    [InlineData("optional.Concat(new[] { 1, 2 }).Skip(2)", 1)]
    [InlineData("optional.Concat(new[] { 1 }).Skip(0)", 0)]
    [InlineData("optional.Concat(new[] { 1 }).Take(1).Where(x => x == 1)", 1)]
    public async Task Analyze_WhenLimitingAnOptionalSequence_PreservesSkippedAlternatives(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var optional = new[] { 0 }.Where(_ => flag);
                    _ = {{statement}}.Select(x => { sortingParameters = saved; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Unseeded Aggregate skips its callback when the first candidate was absent")]
    [InlineData("prefix.Concat(new[] { 1 })", 1)]
    [InlineData("prefix.Concat(new[] { 1, 2 })", 0)]
    [InlineData("new[] { 0, 1 }", 0)]
    [InlineData("prefix.Append(1)", 1)]
    public async Task Analyze_WhenReducingAnOptionalPrefix_PreservesSkippedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var prefix = new[] { 0 }.Where(_ => flag);
                    _ = {{statement}}.Aggregate((x,y) => { sortingParameters = saved; return x; });
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
