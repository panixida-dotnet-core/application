namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Empty selections use the explicit default argument, including after filtering")]
    [InlineData("Empty().FirstOrDefault(sortingParameters)", 0)]
    [InlineData("Empty().LastOrDefault(sortingParameters)", 0)]
    [InlineData("Empty().SingleOrDefault(sortingParameters)", 0)]
    [InlineData("Empty().FirstOrDefault(SortingParameters.None)", 1)]
    [InlineData("values.FirstOrDefault(sortingParameters)", 1)]
    [InlineData("values.LastOrDefault(sortingParameters)", 1)]
    [InlineData("values.SingleOrDefault(sortingParameters)", 1)]
    [InlineData("values.Where(v => false).FirstOrDefault(sortingParameters)", 0)]
    [InlineData("values.SingleOrDefault(v => false, sortingParameters)", 0)]
    [InlineData("Empty().Concat(new[] { sortingParameters }).LastOrDefault(SortingParameters.None)", 0)]
    [InlineData("new[] { sortingParameters }.ToArray().First()", 0)]
    [InlineData("new[] { sortingParameters }.ToList().First()", 0)]
    public async Task Analyze_WhenSelectingWithAFallback_UsesTheDefaultOnlyForEmptyResults(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Empty() { yield break; }
                    var values = new[] { SortingParameters.None };
                    var sort = {{statement}};
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Positional terminals consume through the selected index and preserve its value")]
    [InlineData("_ = Values().ElementAt(0);", 0)]
    [InlineData("_ = Values().ElementAt(1);", 1)]
    [InlineData("_ = Values().ElementAtOrDefault(1);", 1)]
    [InlineData("_ = Values().ElementAtOrDefault(2);", 1)]
    [InlineData("_ = Values().ElementAtOrDefault(-1);", 0)]
    [InlineData("_ = Values().ElementAt(index);", 1)]
    [InlineData("sortingParameters = Values().ElementAt(0);", 0)]
    [InlineData("sortingParameters = Values().ElementAt(1);", 1)]
    [InlineData("sortingParameters = Values().ElementAt(^2);", 0)]
    [InlineData("sortingParameters = Values().ElementAt(^1);", 1)]
    [InlineData("sortingParameters = Values().ElementAtOrDefault(^3)!;", 1)]
    [InlineData("sortingParameters = Values().ElementAtOrDefault(^0)!;", 1)]
    public async Task Analyze_WhenSelectingByIndex_StopsAtTheRequestedPosition(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Values()
                    {
                        var input = sortingParameters;
                        yield return input;
                        sortingParameters = SortingParameters.None;
                        yield return SortingParameters.None;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Aggregate terminals consume input and invoke accumulator and result callbacks in order")]
    [InlineData("_ = Values().Sum();", 1)]
    [InlineData("_ = Values().Average();", 1)]
    [InlineData("_ = Values().Min();", 1)]
    [InlineData("_ = Values().Max();", 1)]
    [InlineData("_ = Values().Aggregate((x, y) => x + y);", 1)]
    [InlineData("_ = Values().Take(1).Aggregate((x, y) => { sortingParameters = SortingParameters.None; return x; });", 0)]
    [InlineData("_ = Values().Take(1).Aggregate(0, (x, y) => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("_ = Values().Take(1).Aggregate(0, (x, y) => x, x => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("_ = Values().Take(1).Sum(x => { sortingParameters = SortingParameters.None; return x; });", 1)]
    [InlineData("sortingParameters = Values().Aggregate(input, (x, y) => x);", 0)]
    [InlineData("sortingParameters = new[] { input, SortingParameters.None }.Aggregate((x, y) => y);", 1)]
    public async Task Analyze_WhenReducingAnIterator_TracksTerminalEffects(string statement, int count)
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
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Single stops at the second match and disposes its enumerator")]
    [InlineData("Values().Single()", 0)]
    [InlineData("Values().SingleOrDefault()", 0)]
    [InlineData("Values().Single(x => true)", 0)]
    [InlineData("Values().SingleOrDefault(x => x != 0)", 1)]
    [InlineData("Values().Single(x => x == 1)", 1)]
    [InlineData("WithDisposal().Single()", 1)]
    [InlineData("Values().Single(x => flag)", 1)]
    public async Task Analyze_WhenFindingASecondMatch_DoesNotReadPastTheFailure(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        yield return 1;
                        sortingParameters = SortingParameters.None;
                        yield return 2;
                    }
                    System.Collections.Generic.IEnumerable<int> WithDisposal()
                    {
                        try { yield return 0; yield return 1; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    try { _ = {{statement}}; }
                    catch (InvalidOperationException) { }
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
