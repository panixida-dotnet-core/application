namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Short LINQ terminals stop at the first yield and concatenation respects source order")]
    [InlineData("_ = Change().First();", 1)]
    [InlineData("_ = Change().Any();", 1)]
    [InlineData("_ = Change().FirstOrDefault();", 1)]
    [InlineData("_ = Change().ToList();", 0)]
    [InlineData("_ = Change().Concat(Reset()).ToArray();", 1)]
    [InlineData("_ = Reset().Concat(Change()).ToArray();", 0)]
    [InlineData("_ = Restore().Concat(Reset()).First();", 0)]
    [InlineData("_ = Restore().Concat(Reset()).Reverse().First();", 1)]
    [InlineData("_ = Restore().Concat(Reset()).OrderBy(value => value).First();", 1)]
    [InlineData("_ = Reset().Concat(Restore()).Reverse().First();", 0)]
    [InlineData("_ = Restore().Reverse().Concat(Reset()).First();", 0)]
    [InlineData("_ = None().Concat(Reset()).Any();", 1)]
    [InlineData("_ = None().Reverse().Any();", 0)]
    [InlineData("_ = None().Concat(Reset()).Reverse().First();", 1)]
    [InlineData("_ = Change().Concat(Reset());", 0)]
    [InlineData("_ = FinalizeOnDispose().First();", 1)]
    public async Task Analyze_WhenEnumeratingAPipeline_RespectsTerminalAndSourceOrder(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Change()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                        sortingParameters = saved;
                    }
                    System.Collections.Generic.IEnumerable<int> Reset() { sortingParameters = SortingParameters.None; yield return 0; }
                    System.Collections.Generic.IEnumerable<int> Restore() { sortingParameters = saved; yield return 0; }
                    System.Collections.Generic.IEnumerable<int> None() { yield break; }
                    System.Collections.Generic.IEnumerable<int> FinalizeOnDispose()
                    {
                        try { yield return 0; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Bounded enumeration advances only as far as its limit or matching predicate")]
    [InlineData("Skip(1).First()", 1)]
    [InlineData("Skip(1).Any()", 1)]
    [InlineData("Skip(0).First()", 0)]
    [InlineData("Skip(-1).First()", 0)]
    [InlineData("Skip(1).Take(1).ToArray()", 1)]
    [InlineData("Take(1).Skip(1).ToArray()", 0)]
    [InlineData("Skip(1).First(value => value == 1)", 1)]
    [InlineData("All(value => value == 0)", 1)]
    [InlineData("All(value => flag)", 1)]
    [InlineData("All(value => false)", 0)]
    [InlineData("Take(1).Where(value => value == 1).ToArray()", 0)]
    [InlineData("Where(value => value == 1).Take(1).ToArray()", 1)]
    [InlineData("Take(1).Where(value => value == 1).Any()", 0)]
    [InlineData("Take(2).Where(value => value == 1).ToArray()", 1)]
    [InlineData("Select(value => 1).First(value => value == 1)", 0)]
    [InlineData("Select(value => value).First(value => value == 1)", 1)]
    [InlineData("Select(value => 1).Where(value => value == 1).First()", 0)]
    [InlineData("Select(value => 0).Where(value => value == 1).Any()", 0)]
    [InlineData("Where(value => value == 1).First()", 1)]
    [InlineData("Where(value => value == 0).First()", 0)]
    [InlineData("Where(value => value != 0).Where(value => value == 1).Any()", 1)]
    [InlineData("Where(value => flag).First()", 1)]
    [InlineData("Where(value => value == 1).First(value => true)", 1)]
    [InlineData("First(value => value == 1)", 1)]
    [InlineData("Any(value => value == 1)", 1)]
    [InlineData("FirstOrDefault(value => value != 0)", 1)]
    [InlineData("First(value => value == 0)", 0)]
    [InlineData("Any(value => true)", 0)]
    [InlineData("Any(value => false)", 0)]
    [InlineData("Any(value => value > 0)", 1)]
    [InlineData("First(Matches)", 1)]
    [InlineData("Any(value => flag)", 1)]
    [InlineData("Any(value => { if (flag) return true; return value == 1; })", 1)]
    [InlineData("Take(1).ToArray()", 0)]
    [InlineData("Take(2).ToList()", 1)]
    [InlineData("Take(3).ToList()", 0)]
    [InlineData("Take(2).Take(1).ToList()", 0)]
    public async Task Analyze_WhenFilteringOrLimitingASource_StopsAtTheSelectedElement(string terminal, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(bool flag)
            {
                static bool Matches(int value) => value == 1;
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        var saved = sortingParameters;
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                        sortingParameters = saved;
                    }
                    _ = Values().{{terminal}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
