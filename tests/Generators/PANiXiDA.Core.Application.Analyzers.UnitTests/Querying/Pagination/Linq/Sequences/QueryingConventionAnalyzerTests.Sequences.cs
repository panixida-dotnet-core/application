namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "SequenceEqual advances both inputs only as far as the first mismatch")]
    [InlineData("Values().SequenceEqual(new[] { 0 })", 1)]
    [InlineData("new[] { 0 }.SequenceEqual(Values())", 1)]
    [InlineData("Longer().SequenceEqual(new[] { 1, 1 })", 0)]
    [InlineData("new[] { 1, 1 }.SequenceEqual(Longer())", 0)]
    [InlineData("new[] { 0 }.SequenceEqual(Longer())", 1)]
    [InlineData("Longer().SequenceEqual(new[] { 0 })", 1)]
    [InlineData("Longer().SequenceEqual(new int[0])", 0)]
    [InlineData("new int[0].SequenceEqual(Values())", 1)]
    [InlineData("new[] { unknown }.SequenceEqual(Longer())", 1)]
    [InlineData("Longer().SequenceEqual(new[] { unknown, 1 })", 1)]
    [InlineData("external.SequenceEqual(Values())", 1)]
    [InlineData("new[] { 1 }.Select(selector).SequenceEqual(Values())", 1)]
    [InlineData("Values().SequenceEqual(new[] { 1 }.Select(selector))", 1)]
    [InlineData("new[] { 0, 1 }.SequenceEqual(Longer())", 1)]
    [InlineData("new[] { \"a\" }.SequenceEqual(new[] { \"A\" }, StringComparer.OrdinalIgnoreCase)", 0)]
    public async Task Analyze_WhenComparingSequences_StopsAtTheFirstMismatch(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int unknown, int[] external, Func<int, int> selector)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                    }
                    System.Collections.Generic.IEnumerable<int> Longer()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An unknown comparer allows both stopping and continuing SequenceEqual")]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, comparer);", 1)]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, StringComparer.Ordinal);", 0)]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, StringComparer.OrdinalIgnoreCase);", 1)]
    [InlineData("_ = Values().SequenceEqual(new[] { \"a\", \"z\" }, external);", 1)]
    public async Task Analyze_WhenComparingWithAnUnknownComparer_MergesPossibleStops(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IEqualityComparer<string> external)
                {
                    System.Collections.Generic.IEnumerable<string> Values()
                    {
                        yield return "A";
                        sortingParameters = SortingParameters.None;
                        yield return "z";
                    }
                    var comparer = StringComparer.OrdinalIgnoreCase;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Zip advances its operands together and yields only complete pairs")]
    [InlineData("one.Zip(empty, reset).ToArray()", 0)]
    [InlineData("one.Zip(one.Take(0), reset).ToArray()", 0)]
    [InlineData("empty.Zip(one, reset).ToList()", 0)]
    [InlineData("one.Zip(one, reset).ToArray()", 1)]
    [InlineData("one.Zip(empty, (a, b) => { sortingParameters = SortingParameters.None; return a; }).ToArray()", 0)]
    [InlineData("one.Zip(one, reset)", 0)]
    [InlineData("one.Zip(Values()).ToList()", 0)]
    [InlineData("Values().Zip(one).ToList()", 1)]
    [InlineData("Values().Zip(Values()).First()", 0)]
    [InlineData("one.Zip(one, empty).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray()", 0)]
    [InlineData("one.Zip(one, one).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray()", 1)]
    [InlineData("one.Concat(one).Zip(Values()).ToList()", 1)]
    [InlineData("one.Zip(one.Concat(one), reset).First()", 1)]
    [InlineData("one.Zip(one, reset).GetEnumerator().MoveNext()", 1)]
    public async Task Analyze_WhenPairingSequences_StopsAtTheShortestOperand(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 1;
                        sortingParameters = SortingParameters.None;
                        yield return 2;
                    }
                    var one = new[] { 0 };
                    var empty = new int[0];
                    Func<int, int, int> reset = (left, right) => { sortingParameters = SortingParameters.None; return left; };
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
