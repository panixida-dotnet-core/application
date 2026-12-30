namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "TakeWhile terminates the iterator and multicast predicates use the final return value")]
    [InlineData("_ = Values().TakeWhile(value => false).ToArray();", 0)]
    [InlineData("_ = Values().TakeWhile(value => true).ToArray();", 1)]
    [InlineData("_ = Values().TakeWhile(value => value == 0).ToArray();", 1)]
    [InlineData("var e = Values().TakeWhile(value => false).GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("predicate += value => { sortingParameters = SortingParameters.None; return true; }; _ = Values().Any(predicate);", 1)]
    [InlineData("predicate += value => false; _ = Values().Any(predicate);", 1)]
    [InlineData("predicate += value => false; _ = Values().TakeWhile(predicate).ToArray();", 0)]
    [InlineData("predicate += value => false; var filtered = Values().TakeWhile(predicate); predicate = value => true; _ = filtered.ToList();", 0)]
    [InlineData("predicate += value => { sortingParameters = SortingParameters.None; return false; }; predicate += value => { sortingParameters = input; return true; }; _ = Values().Any(predicate);", 0)]
    [InlineData("Func<int, bool> Filter(SortingParameters sort) => value => { sortingParameters = sort; return true; }; _ = Values().Any(Filter(SortingParameters.None));", 1)]
    public async Task Analyze_WhenFilteringAnIterator_StopsAtTheFirstRejectedPrefix(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    var input = sortingParameters;
                    Func<int, bool> predicate = value => true;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A rejected prefix disposes the iterator, including a pending finally block")]
    [InlineData("_ = Values().TakeWhile(value => false).ToArray();", 1)]
    [InlineData("var e = Values().TakeWhile(value => false).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("_ = Values().Where(external).ToList();", 1)]
    [InlineData("_ = Values().Any(external);", 1)]
    public async Task Analyze_WhenEndingAPrefix_RunsCleanup(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<int, bool> external)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        try
                        {
                            yield return 0;
                        }
                        finally
                        {
                            sortingParameters = SortingParameters.None;
                        }
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "SkipWhile stops evaluating the predicate once an element passes")]
    [InlineData("_ = Values().SkipWhile(value => value == 0).First();", 1)]
    [InlineData("_ = Values().SkipWhile(value => false).First();", 0)]
    [InlineData("_ = Values().SkipWhile(value => { sortingParameters = saved; return false; }).ToList();", 1)]
    [InlineData("var e = Values().SkipWhile(value => { sortingParameters = saved; return false; }).GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("_ = Values().SkipWhile(value => value > 0).Last();", 1)]
    [InlineData("_ = Values().Reverse().SkipWhile(value => value == 1).First();", 1)]
    public async Task Analyze_WhenSkippingAPrefix_EvaluatesOnlyUntilTheFirstFalse(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    var saved = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Indexed predicates compare against the index at their own stage")]
    [InlineData("new[] { 1 }.Where((value, index) => index == 1)", 0)]
    [InlineData("new[] { 1 }.Where((value, index) => index == 0)", 1)]
    [InlineData("new[] { 1 }.Where((value, index) => value == 1)", 1)]
    [InlineData("new[] { 2, 2 }.Where((value, index) => index == 1)", 1)]
    [InlineData("new[] { 1, 2 }.Skip(1).Where((value, index) => index == 0)", 1)]
    [InlineData("new[] { 1 }.SkipWhile((value, index) => index == 0)", 0)]
    [InlineData("new[] { 1 }.TakeWhile((value, index) => index == 0)", 1)]
    [InlineData("new[] { 1 }.Where(value => flag == 0)", 1)]
    public async Task Analyze_WhenFilteringWithAnIndex_CountsElementsIndependently(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int flag)
                {
                    _ = {{statement}}.Select(value => { sortingParameters = SortingParameters.None; return value; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Repeated indexed cursor analysis reaches a stable join")]
    [InlineData("foreach (var value in values) { sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("var e = values.GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var e = values.GetEnumerator(); while (e.MoveNext()) { sortingParameters = SortingParameters.None; }", 1)]
    public async Task Analyze_WhenReadingIndexedStages_TracksPositionsAcrossAdvances(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { 10, 11, 12 }.Where((value, index) => index != 1);
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An indexed selector does not substitute the source for the returned index")]
    [InlineData("(value, index) => index", 1)]
    [InlineData("(value, index) => value", 0)]
    public async Task Analyze_WhenProjectingTheIndex_KeepsElementAndIndexSeparate(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    _ = new[] { 42 }.Select({{statement}}).Where(x => x == 0)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
