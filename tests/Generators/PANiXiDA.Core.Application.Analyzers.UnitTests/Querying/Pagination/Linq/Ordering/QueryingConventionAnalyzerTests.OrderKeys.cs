namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "ThenBy buffers key selectors and preserves the primary ordering")]
    [InlineData("_ = values.OrderBy(value => 0).ThenBy(value => { sortingParameters = value; return 0; }).First();", 0)]
    [InlineData("_ = values.OrderBy(value => 0).ThenByDescending(value => { sortingParameters = value; return 0; }).First();", 0)]
    [InlineData("_ = numbers.OrderBy(x => 0).ThenBy(x => x).Select(x => { sortingParameters = values[x]; return x; }).First();", 1)]
    [InlineData("_ = numbers.OrderBy(x => x).ThenByDescending(x => x).First();", 0)]
    [InlineData("var e = values.OrderBy(value => 0).ThenBy(value => { sortingParameters = value; return 0; }).GetEnumerator(); e.MoveNext();", 0)]
    public async Task Analyze_WhenSortingOnSeveralKeys_EvaluatesEachOrderingLevel(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var values = new[] { SortingParameters.None, sortingParameters };
                    var numbers = new[] { 1, 0 };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Known comparer direction changes ordering before a short-circuiting downstream callback")]
    [InlineData("OrderBy(x => x, reverse)", 0)]
    [InlineData("OrderByDescending(x => x, reverse)", 1)]
    [InlineData("OrderBy(x => 0).ThenBy(x => x, reverse)", 0)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Default)", 1)]
    [InlineData("OrderBy(x => x, null)", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.CompareTo(b)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => 0))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.CompareTo(a)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(b)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(0)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => (0).CompareTo(a)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.CompareTo(1)))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a, b) => a.GetHashCode()))", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create(CompareInts))", 1)]
    [InlineData("OrderBy(x => x, comparer)", 1)]
    [InlineData("OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create(compare))", 1)]
    public async Task Analyze_WhenSupplyingAnOrderComparer_PreservesItsDirection(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private static int CompareInts(int left, int right) => left.CompareTo(right);
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IComparer<int> comparer, Comparison<int> compare)
                {
                    var values = new[] { 0, 1 };
                    var reverse = System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(a));
                    _ = values.{{statement}}.TakeWhile(x => x != 1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Ordering runs a comparison delegate only when it must compare elements")]
    [InlineData("new[] { 1, 0 }.OrderBy(x => x, comparer).ToArray()", 1)]
    [InlineData("new[] { 1 }.OrderBy(x => x, comparer).ToArray()", 0)]
    [InlineData("new[] { 1, 0 }.OrderBy(x => x, System.Collections.Generic.Comparer<int>.Create((a,b) => { sortingParameters = SortingParameters.None; return b.CompareTo(a); })).First()", 1)]
    [InlineData("new[] { 1, 0 }.OrderBy(x => x, comparer)", 0)]
    public async Task Analyze_WhenOrderingWithASideEffect_EvaluatesTheComparer(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var comparer = System.Collections.Generic.Comparer<int>.Create((a, b) =>
                    {
                        sortingParameters = SortingParameters.None;
                        return a.CompareTo(b);
                    });
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Ordering elements without a key selector controls downstream short circuits")]
    [InlineData("new[] { 1, 0 }.Order()", 0)]
    [InlineData("new[] { 1 }.Select(selector).Order()", 1)]
    [InlineData("new[] { 0, 1 }.OrderDescending()", 1)]
    [InlineData("new[] { 1, 0 }.OrderDescending(System.Collections.Generic.Comparer<int>.Create((a, b) => b.CompareTo(a)))", 0)]
    [InlineData("new[] { 0, 1 }.Order().ThenByDescending(x => x)", 0)]
    public async Task Analyze_WhenOrderingByElement_UsesTheElementAsTheKey(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<int, int> selector)
                {
                    {{statement}}
                        .TakeWhile(x => x != 0)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A captured parameter in a key selector is independent of the current element")]
    [InlineData("_ => key", 1)]
    [InlineData("value => value", 0)]
    [InlineData("value => key", 1)]
    public async Task Analyze_WhenOrderingByACapturedParameter_PreservesStableTies(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key)
                {
                    _ = new[] { 1, 0 }.OrderBy({{statement}}).TakeWhile(x => x != 0)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
