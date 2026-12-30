namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "An unresolved last predicate keeps all potentially selected elements")]
    [InlineData("values.Last(value => value == SortingParameters.None)", 1)]
    [InlineData("values.Last(predicate)", 1)]
    [InlineData("values.LastOrDefault(predicate, sortingParameters)", 1)]
    [InlineData("values.Last(value => true)", 0)]
    [InlineData("values.Last()", 0)]
    [InlineData("new[] { sortingParameters, sortingParameters }.Last(predicate)", 0)]
    [InlineData("new[] { sortingParameters }.LastOrDefault(predicate, SortingParameters.None)", 1)]
    public async Task Analyze_WhenTakingTheLastMatch_PreservesEarlierCandidates(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<SortingParameters, bool> predicate)
                {
                    var values = new[] { SortingParameters.None, sortingParameters };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An uncertain predicate preserves the explicit fallback until a match is known")]
    [InlineData("sortingParameters = values.FirstOrDefault(value => flag, SortingParameters.None);", 1)]
    [InlineData("sortingParameters = values.FirstOrDefault(value => flag, sortingParameters);", 0)]
    [InlineData("sortingParameters = values.SingleOrDefault(value => flag, SortingParameters.None);", 1)]
    [InlineData("sortingParameters = values.SingleOrDefault(value => true, SortingParameters.None);", 0)]
    [InlineData("sortingParameters = values.FirstOrDefault(value => true, SortingParameters.None);", 0)]
    public async Task Analyze_WhenChoosingWithAPredicate_ConsidersNoMatch(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var values = new[] { sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "DefaultIfEmpty emits one fallback for the entire sequence")]
    [InlineData("sortingParameters = empty.DefaultIfEmpty(SortingParameters.None).Concat(input).First();", 1)]
    [InlineData("sortingParameters = empty.DefaultIfEmpty(sortingParameters).First();", 0)]
    [InlineData("sortingParameters = input.DefaultIfEmpty(SortingParameters.None).Last();", 0)]
    [InlineData("sortingParameters = input.Where(_ => false).DefaultIfEmpty(sortingParameters).First();", 0)]
    [InlineData("sortingParameters = empty.Concat(input).DefaultIfEmpty(SortingParameters.None).Last();", 0)]
    [InlineData("sortingParameters = empty.DefaultIfEmpty().Concat(input).First();", 1)]
    [InlineData("sortingParameters = Enumerable.Empty<SortingParameters>().DefaultIfEmpty(sortingParameters).First();", 0)]
    [InlineData("var e = empty.DefaultIfEmpty(sortingParameters).GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    [InlineData("var e = input.DefaultIfEmpty(SortingParameters.None).Concat(input).GetEnumerator(); e.MoveNext(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    public async Task Analyze_WhenChoosingAnEmptyDefault_UsesTheFallbackOnlyWhenEmpty(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var empty = new SortingParameters[0];
                    var input = new[] { sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An optional element can still leave a sequence empty")]
    [InlineData("input.Where(_ => flag).DefaultIfEmpty(SortingParameters.None).First()", 1)]
    [InlineData("input.Where(_ => flag).DefaultIfEmpty(sortingParameters).First()", 0)]
    [InlineData("input.Where(_ => flag).DefaultIfEmpty(SortingParameters.None).Last()", 1)]
    [InlineData("input.Where(_ => flag).Concat(input).DefaultIfEmpty(SortingParameters.None).Last()", 0)]
    [InlineData("input.Concat(input.Where(_ => flag)).DefaultIfEmpty(SortingParameters.None).Last()", 0)]
    public async Task Analyze_WhenApplyingAnOptionalDefault_MergesTheFallback(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = new[] { sortingParameters };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
