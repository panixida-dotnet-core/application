namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Sorting a list or array reorders only the affected elements")]
    [InlineData("list.Sort((a,b) => 0); sortingParameters = list[0];", 0)]
    [InlineData("list.Add(input); list.Sort(); sortingParameters = list[1];", 0)]
    [InlineData("list.Add(other); list.Sort((a,b) => 0); sortingParameters = list[0];", 1)]
    [InlineData("list.Add(other); list.Sort(0, 1, null); sortingParameters = list[0];", 0)]
    [InlineData("list.Add(other); list.Add(input); list.Sort(1, 2, null); sortingParameters = list[0];", 0)]
    [InlineData("list.Clear(); list.Sort((a,b) => { sortingParameters = other; return 0; });", 0)]
    [InlineData("Array.Sort(array); sortingParameters = array[0];", 1)]
    [InlineData("Array.Sort(array, 1, 2); sortingParameters = array[0];", 0)]
    [InlineData("Array.Sort(array, 1, 2); sortingParameters = array[2];", 1)]
    [InlineData("Array.Sort(array, offset, 2); sortingParameters = array[0];", 1)]
    [InlineData("Array.Sort(array, 0, 1); sortingParameters = array[0];", 0)]
    [InlineData("Array.Sort(array, 0, number); sortingParameters = array[0];", 1)]
    [InlineData("Array.Sort(new[] { 3, 2, 1 }, array); sortingParameters = array[0];", 1)]
    [InlineData("Array.Sort(new[] { 3, 2, 1 }, array, 1, 2); sortingParameters = array[0];", 0)]
    [InlineData("Array.Sort(array, (a,b) => 0); sortingParameters = array[0];", 1)]
    [InlineData("Array.Sort(new[] { input, input }, (a,b) => 0);", 0)]
    [InlineData("var alias = array; Array.Sort(alias); sortingParameters = array[0];", 1)]
    [InlineData("Array.Sort(new[] { 2, 1 }, (a,b) => { sortingParameters = other; return a.CompareTo(b); });", 1)]
    [InlineData("Array.Sort(new[] { 1 }, (a,b) => { sortingParameters = other; return a.CompareTo(b); });", 0)]
    [InlineData("Array.Sort(external, (a,b) => { sortingParameters = other; return 0; });", 1)]
    [InlineData("sortingParameters = other; Array.Sort(external, (a,b) => { sortingParameters = input; return 0; });", 1)]
    [InlineData("sortingParameters = other; Array.Sort(new[] { 1,2 }.Where(x => flag).ToArray(), (a,b) => { sortingParameters = input; return 0; });", 1)]
    [InlineData("var keys = flag ? new[] { 1, 2 } : new[] { 1 }; Array.Sort(keys, (a,b) => { sortingParameters = other; return 0; });", 1)]
    [InlineData("var keys = flag ? new[] { 1, 2 } : new[] { 1 }; Array.Sort(keys, (a,b) => { sortingParameters = input; return 0; });", 0)]
    [InlineData("SortingParameters Sort() => sortingParameters; sortingParameters = Sort();", 0)]
    [InlineData("Array.Sort(array, -1, 2); sortingParameters = array[0];", 0)]
    [InlineData("list.Add(other); list.Sort(-1, 2, System.Collections.Generic.Comparer<SortingParameters>.Create((a,b) => { sortingParameters = other; return 0; }));", 0)]
    public async Task Analyze_WhenSortingAnIndexedSequence_MergesTheAffectedPositions(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int offset, int number, bool flag, int[] external)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var list = new System.Collections.Generic.List<SortingParameters> { input };
                    var array = new[] { input, other, input };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An unknown sort length can leave captured state unchanged")]
    [InlineData("Array.Sort(values, 0, count, comparer);", 1)]
    [InlineData("Array.Sort(values, 0, 2, comparer);", 0)]
    [InlineData("Array.Sort(values, comparer);", 0)]
    [InlineData("Array.Sort(values, 0, 1, comparer);", 1)]
    [InlineData("values.ToList().Sort(0, count, comparer);", 1)]
    [InlineData("values.ToList().Sort(0, 2, comparer);", 0)]
    [InlineData("Array.Sort(values, new[] { 0, 1 }, 0, count, comparer);", 1)]
    public async Task Analyze_WhenSortingWithAnUnknownLength_MergesSkippedComparisons(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var comparer = System.Collections.Generic.Comparer<int>.Create((a,b) => { sortingParameters = saved; return 0; });
                    var values = new[] { 1, 2 };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Comparison effects include all elements in the sorted range")]
    [InlineData("Array.Sort(values, comparer);", 1)]
    [InlineData("Array.Sort(values, 0, 2, comparer);", 0)]
    [InlineData("values.ToList().Sort(comparer);", 1)]
    [InlineData("values.ToList().Sort(0, 2, comparer);", 0)]
    [InlineData("values.ToList().Sort((a,b) => { sortingParameters = a; return 0; });", 1)]
    [InlineData("Array.Sort(new[] { input, input, input }, comparer);", 0)]
    [InlineData("values.OrderBy(x => x, comparer).ToArray();", 1)]
    [InlineData("values.OrderBy(x => 1).ThenBy(x => x, comparer).ToArray();", 1)]
    public async Task Analyze_WhenSortingMoreThanTwoElements_ConsidersLaterInputs(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { input, input, other };
                    var comparer = System.Collections.Generic.Comparer<SortingParameters>.Create((a,b) => { sortingParameters = b; return 0; });
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
