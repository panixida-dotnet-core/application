namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Only the exhausted operand stops when a limit precedes Concat")]
    [InlineData("First().Take(1).Concat(Next()).ToArray()", 1)]
    [InlineData("First().Take(1).Concat(Next()).First()", 0)]
    [InlineData("First().TakeWhile(x => false).Concat(Next()).First()", 1)]
    [InlineData("First().Concat(Next()).Take(1).ToArray()", 0)]
    [InlineData("First().Concat(Next()).TakeWhile(value => false).ToList()", 0)]
    [InlineData("First().Take(1).Concat(Next()).Reverse().First()", 1)]
    [InlineData("First().Take(1).Concat(Next()).Concat(Next()).Skip(1).First()", 1)]
    [InlineData("new[] { 0, 1 }.Take(1).Concat(Next()).ToList()", 1)]
    [InlineData("new[] { 0, 1 }.Concat(Next()).Take(1).ToList()", 0)]
    public async Task Analyze_WhenBoundingASequence_StopsAtTheOwningOperator(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> First()
                    {
                        yield return 0;
                    }
                    System.Collections.Generic.IEnumerable<int> Next()
                    {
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

    [Theory(DisplayName = "An outer limit is shared by all sources of a concatenated cursor")]
    [InlineData("A().Concat(B()).Take(1)", 0)]
    [InlineData("A().Concat(B()).Take(2)", 1)]
    [InlineData("A().Take(1).Concat(B())", 1)]
    [InlineData("A().Concat(B())", 1)]
    [InlineData("new[] { 0 }.Concat(B()).Take(1)", 0)]
    [InlineData("A().Concat(B()).Take(1).Where(x => false)", 0)]
    [InlineData("A().Concat(B()).Skip(1)", 1)]
    public async Task Analyze_WhenAdvancingConcatenatedSources_RespectsSharedLimits(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> A() { yield return 0; }
                    System.Collections.Generic.IEnumerable<int> B() { sortingParameters = SortingParameters.None; yield return 1; }
                    var e = {{statement}}.GetEnumerator();
                    e.MoveNext();
                    e.MoveNext();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Runtime counts retain both prefix effects and possible later elements")]
    [InlineData("Values().Skip(count).First()", 1)]
    [InlineData("Values().Take(count).ToList()", 1)]
    [InlineData("Values().Take(count).FirstOrDefault()", 0)]
    [InlineData("Values().Take(1).ToList()", 0)]
    [InlineData("Values().Skip(1).First()", 1)]
    [InlineData("Values().ToList()", 0)]
    public async Task Analyze_WhenBoundingASequenceAtRuntime_MergesPossibleStops(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int count)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                        sortingParameters = saved;
                        yield return 2;
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A shared buffer is exhausted once for the entire concatenation")]
    [InlineData("_ = e.Current;", 1)]
    [InlineData("sortingParameters = input; e.MoveNext();", 0)]
    [InlineData("sortingParameters = input; e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var other = new[] { 0 }.Concat(new[] { 1 }).Reverse().Where(value => false).GetEnumerator(); other.MoveNext();", 1)]
    public async Task Analyze_WhenReadingACombinedBuffer_DoesNotReplayAnOperand(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var input = sortingParameters;
                    var e = new[] { 0 }.Concat(new[] { 1 }).Reverse().Select(x => { sortingParameters = SortingParameters.None; return x; }).GetEnumerator();
                    e.MoveNext();
                    e.MoveNext();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "LINQ binds the source and limit by parameter after evaluating named arguments")]
    [InlineData("Enumerable.Count(predicate: _ => true, source: Values())", 1)]
    [InlineData("Enumerable.Any(predicate: _ => true, source: Values())", 0)]
    [InlineData("Enumerable.Take(count: 1, source: Values()).ToArray()", 0)]
    [InlineData("Enumerable.Skip(count: 1, source: Values()).First()", 1)]
    public async Task Analyze_WhenUsingNamedArguments_EnumeratesTheBoundSource(string statement, int count)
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
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
