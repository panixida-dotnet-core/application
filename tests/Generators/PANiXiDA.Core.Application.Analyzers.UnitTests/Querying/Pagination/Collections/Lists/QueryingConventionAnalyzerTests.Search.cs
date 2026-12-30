namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "List searches respect their range and stop when the predicate decides the result")]
    [InlineData("values.Exists(reset);", 1)]
    [InlineData("values.Exists(_ => { sortingParameters = SortingParameters.None; return true; });", 1)]
    [InlineData("values.TrueForAll(reset);", 1)]
    [InlineData("values.Find(reset);", 1)]
    [InlineData("values.FindLast(reset);", 1)]
    [InlineData("values.FindAll(reset);", 1)]
    [InlineData("values.FindIndex(reset);", 1)]
    [InlineData("values.FindLastIndex(reset);", 1)]
    [InlineData("values.FindIndex(1, 0, reset);", 0)]
    [InlineData("values.FindLastIndex(0, 0, reset);", 0)]
    [InlineData("values.FindLastIndex(0, reset);", 1)]
    [InlineData("values.FindIndex(1, reset);", 1)]
    [InlineData("values.Clear(); values.Exists(reset);", 0)]
    [InlineData("values.FindIndex(start, reset);", 1)]
    [InlineData("values.FindLastIndex(1, count, reset);", 1)]
    [InlineData("external.TrueForAll(reset);", 1)]
    [InlineData("values.FindAll(x => false).Exists(reset);", 0)]
    [InlineData("values.FindAll(x => true).FindLast(reset);", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); sortingParameters = list.Find(_ => true)!;", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); sortingParameters = list.FindLast(_ => true)!;", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); sortingParameters = list.Find(_ => false)!;", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.TrueForAll(x => { sortingParameters = x; return false; });", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.Exists(x => { sortingParameters = x; return true; });", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.Exists(x => { sortingParameters = x; return false; });", 1)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.FindLastIndex(0, x => { sortingParameters = x; return true; });", 0)]
    [InlineData("var list = new[] { saved, SortingParameters.None }.ToList(); list.FindIndex(1, x => { sortingParameters = x; return true; });", 1)]
    [InlineData("Array.Exists(new int[0], reset);", 0)]
    public async Task Analyze_WhenSearchingLists_ExecutesOnlyApplicablePredicates(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int start, int count, System.Collections.Generic.List<int> external)
                {
                    var values = new System.Collections.Generic.List<int> { 0, 1 };
                    var saved = sortingParameters;
                    Predicate<int> reset = x => { sortingParameters = SortingParameters.None; return true; };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "List callbacks on untracked receivers can run or be skipped")]
    [InlineData("values.ForEach(_ => sortingParameters = SortingParameters.None);", 1)]
    [InlineData("values.RemoveAll(_ => { sortingParameters = SortingParameters.None; return true; });", 1)]
    [InlineData("sortingParameters = SortingParameters.None; values.ForEach(_ => sortingParameters = input);", 1)]
    [InlineData("sortingParameters = SortingParameters.None; values.RemoveAll(_ => { sortingParameters = input; return false; });", 1)]
    [InlineData("values.ForEach(_ => sortingParameters = input);", 0)]
    [InlineData("values.RemoveAll(_ => false);", 0)]
    [InlineData("values.Add(1);", 0)]
    [InlineData("var alias = values; alias.ForEach(_ => sortingParameters = SortingParameters.None);", 1)]
    public async Task Analyze_WhenInvokingCallbacksOnAnUnknownList_PreservesBothPaths(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.List<int> values)
                {
                    var input = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Alternative list receivers execute on independent paths")]
    [InlineData("selected.ForEach(_ => sortingParameters = saved);", 1)]
    [InlineData("selected.RemoveAll(_ => { sortingParameters = saved; return true; });", 1)]
    [InlineData("selected.RemoveAll(_ => { sortingParameters = saved; return false; });", 1)]
    [InlineData("empty.Add(1); selected.ForEach(_ => sortingParameters = saved);", 0)]
    [InlineData("empty.Add(1); selected.RemoveAll(_ => { sortingParameters = saved; return true; });", 0)]
    [InlineData("sortingParameters = saved; selected.ForEach(_ => sortingParameters = SortingParameters.None);", 1)]
    public async Task Analyze_WhenChoosingAList_MergesIndependentCallbackEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var full = new System.Collections.Generic.List<int> { 1 };
                    var empty = new System.Collections.Generic.List<int>();
                    var selected = flag ? empty : full;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
