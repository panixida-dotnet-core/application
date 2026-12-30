namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "RemoveAll retains element writes from a predicate that keeps the item")]
    [InlineData("values.RemoveAll(_ => { values[0] = SortingParameters.None; return false; });", 1)]
    [InlineData("values[0] = SortingParameters.None; values.RemoveAll(_ => { values[0] = sortingParameters; return false; });", 0)]
    [InlineData("values.Add(sortingParameters); values.RemoveAll(_ => { values[0] = SortingParameters.None; return false; });", 1)]
    [InlineData("var alias = values; values.RemoveAll(_ => { alias[0] = SortingParameters.None; return false; });", 1)]
    public async Task Analyze_WhenMutatingTheFilteredList_UsesUpdatedElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { sortingParameters }.ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Collection copies preserve optional positions when expanding their input")]
    [InlineData("var values = new System.Collections.Generic.List<SortingParameters>(source);", 1)]
    [InlineData("SortingParameters[] values = [.. source];", 1)]
    [InlineData("System.Collections.Generic.List<SortingParameters> values = [.. source];", 1)]
    [InlineData("var values = new System.Collections.Generic.List<SortingParameters>(); values.AddRange(source);", 1)]
    [InlineData("var values = new[] { sortingParameters }.ToList(); values.InsertRange(0, source);", 1)]
    [InlineData("var values = new System.Collections.Generic.List<SortingParameters>(source.ToArray());", 1)]
    [InlineData("SortingParameters[] values = [sortingParameters, .. source];", 0)]
    public async Task Analyze_WhenExpandingFilteredCollections_TracksOptionalItems(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var source = new[] { sortingParameters }.Where(_ => flag).Concat(new[] { SortingParameters.None });
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Optional list elements do not guarantee execution of their callbacks")]
    [InlineData("values.ForEach(x => sortingParameters = saved);", 1)]
    [InlineData("values.RemoveAll(x => { sortingParameters = saved; return false; });", 1)]
    [InlineData("values.RemoveAll(x => { sortingParameters = saved; return true; });", 1)]
    [InlineData("values.Add(1); values.ForEach(x => sortingParameters = saved);", 0)]
    [InlineData("values.Add(1); values.RemoveAll(x => { sortingParameters = saved; return false; });", 0)]
    public async Task Analyze_WhenVisitingAFilteredList_PreservesSkippedCallbacks(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var values = new[] { 0 }.Where(_ => flag).ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Indexed list mutations consider every possible position after a filter")]
    [InlineData("values.RemoveAt(0); values.Add(SortingParameters.None);", 1)]
    [InlineData("values.RemoveAt(0); values.Add(sortingParameters);", 0)]
    [InlineData("values.RemoveRange(0, 1); values.Add(SortingParameters.None);", 1)]
    [InlineData("values.RemoveRange(0, 1); values.Add(sortingParameters);", 0)]
    [InlineData("values.RemoveRange(index, 1);", 1)]
    [InlineData("values.RemoveRange(0, index);", 1)]
    [InlineData("values.RemoveRange(4, 1);", 1)]
    [InlineData("values.RemoveRange(1, 2);", 1)]
    [InlineData("values.Insert(0, sortingParameters);", 0)]
    [InlineData("values.InsertRange(0, new[] { sortingParameters });", 0)]
    [InlineData("values.Insert(1, sortingParameters);", 1)]
    public async Task Analyze_WhenRemovingFromAFilteredList_KeepsPossibleRuntimePositions(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, int index)
                {
                    var values = new[] { SortingParameters.None }.Where(_ => flag).Concat(new[] { sortingParameters }).ToList();
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
