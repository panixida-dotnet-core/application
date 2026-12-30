namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Disposing a suspended iterator unwinds only pending finally blocks")]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.Dispose();", 0)]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.MoveNext(); iterator.Dispose();", 1)]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.MoveNext(); iterator.Dispose(); sortingParameters = saved; iterator.Dispose();", 0)]
    [InlineData("using (var iterator = Reset().GetEnumerator()) { iterator.MoveNext(); }", 1)]
    [InlineData("foreach (var item in Reset()) { break; }", 1)]
    public async Task Analyze_WhenAnIteratorIsDisposed_AppliesPendingFinalizers(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Reset()
                    {
                        try
                        {
                            yield return 0;
                            paginationParameters = new(2, 10);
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

    [Theory(DisplayName = "Exhausting Take on a nested cursor unwinds both enumerators")]
    [InlineData("e.Dispose();", 1)]
    [InlineData("e.MoveNext();", 1)]
    [InlineData("e.MoveNext(); e.Dispose();", 1)]
    [InlineData("_ = e.Current;", 0)]
    public async Task Analyze_WhenDisposingAfterTheLastInnerValue_RunsPendingCleanup(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Outer() { yield return 0; }
                    System.Collections.Generic.IEnumerable<int> Inner()
                    {
                        try { yield return 0; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    var e = Outer().SelectMany(x => Inner()).Take(1).GetEnumerator();
                    e.MoveNext();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A rejecting TakeWhile disposes both SelectMany cursors")]
    [InlineData("new[] { 0 }.SelectMany(_ => Values()).TakeWhile(_ => false)", 1)]
    [InlineData("Values().SelectMany(_ => new[] { 0 }).TakeWhile(_ => false)", 1)]
    [InlineData("new[] { 0 }.SelectMany(_ => Values()).TakeWhile(_ => true)", 0)]
    [InlineData("Values().SelectMany(_ => Values()).TakeWhile(_ => false)", 1)]
    public async Task Analyze_WhenExhaustingAFlattenedSequence_DisposesSuspendedIterators(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        try { yield return 0; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    var e = {{statement}}.GetEnumerator();
                    e.MoveNext();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
