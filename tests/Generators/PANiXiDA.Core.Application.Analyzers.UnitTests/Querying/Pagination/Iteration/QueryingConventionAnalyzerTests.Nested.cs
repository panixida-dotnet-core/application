namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Nested sequences are consumed lazily and downstream operators receive the inner values")]
    [InlineData("_ = Outer().SelectMany(x => Inner(x)).ToArray();", 1)]
    [InlineData("_ = Outer().SelectMany(Inner).First();", 0)]
    [InlineData("_ = Outer().SelectMany(Inner).Last();", 1)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x)).Take(1).ToArray();", 0)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x).Skip(1)).First();", 1)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).First();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).Reverse().First();", 1)]
    [InlineData("sortingParameters = Outer().SelectMany(x => new[] { sortingParameters }).Single();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => new[] { SortingParameters.None }).Single();", 1)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).ToArray()[0];", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x)).ToArray()[1];", 1)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x));", 0)]
    [InlineData("_ = Outer().SelectMany(x => Inner(x).Concat(Inner(x))).Last();", 1)]
    [InlineData("System.Collections.Generic.IEnumerable<SortingParameters> Repeat() { while (true) yield return sortingParameters; } sortingParameters = Repeat().Skip(1).First();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Repeat() { while (true) yield return 0; } _ = Repeat().Take(3).ToList();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x), (x, y) => y).First();", 0)]
    [InlineData("sortingParameters = Outer().SelectMany(x => Inner(x), (x, y) => SortingParameters.None).First();", 1)]
    [InlineData("var pending = Outer(); pending = Outer().SelectMany(x => pending); _ = pending.ToArray();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Loop() { for (int i = 0; i < 3; i++) yield return i; } _ = Loop().ToList();", 0)]
    public async Task Analyze_WhenFlatteningIterators_ComposesTheInnerStream(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Outer() { yield return 0; }
                    System.Collections.Generic.IEnumerable<SortingParameters> Inner(int number)
                    {
                        yield return sortingParameters;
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

    [Theory(DisplayName = "Explicit SelectMany cursors publish inner elements one at a time")]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    [InlineData("using var e = query.GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 1)]
    [InlineData("var e = query.Where(x => false).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = query.TakeWhile(x => false).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = query.Skip(1).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = Outer().SelectMany(x => Inner().Concat(Inner())).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = query.Take(1).GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Repeat() { while (true) yield return 0; } var e = Outer().SelectMany(x => Repeat()).Where(x => false).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = Outer().SelectMany(x => Inner(), (x, y) => y).GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 1)]
    [InlineData("var e = Outer().SelectMany(x => new[] { sortingParameters }).GetEnumerator(); e.MoveNext(); sortingParameters = e.Current;", 0)]
    [InlineData("var e = query.GetEnumerator(); e.MoveNext(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var pending = Outer(); pending = Outer().SelectMany(x => pending); var e = pending.GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("System.Collections.Generic.IEnumerable<int> Repeat() { while (true) yield return 0; } var e = Repeat().SelectMany(x => Enumerable.Empty<int>()).GetEnumerator(); e.MoveNext();", 0)]
    public async Task Analyze_WhenAdvancingANestedSequence_ResumesItsInnerCursor(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Outer() { yield return 0; }
                    System.Collections.Generic.IEnumerable<SortingParameters> Inner()
                    {
                        var saved = sortingParameters;
                        sortingParameters = SortingParameters.None;
                        yield return sortingParameters;
                        sortingParameters = saved;
                        yield return saved;
                    }
                    var query = Outer().SelectMany(x => Inner());
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "SelectMany enumerators own independent inner positions and frames")]
    [InlineData("second.MoveNext(); sortingParameters = second.Current;", 1)]
    [InlineData("second.MoveNext(); first.MoveNext(); sortingParameters = first.Current;", 0)]
    [InlineData("second.MoveNext(); first.Dispose(); second.MoveNext(); sortingParameters = second.Current;", 0)]
    [InlineData("first.Dispose(); second.MoveNext(); sortingParameters = second.Current;", 1)]
    public async Task Analyze_WhenAdvancingAnotherEnumerator_PreservesInnerState(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var sequence = new[] { 0 }.SelectMany(_ => new[] { SortingParameters.None, sortingParameters });
                    var first = sequence.GetEnumerator();
                    var second = sequence.GetEnumerator();
                    first.MoveNext();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Array-backed SelectMany enumerators expose the actual inner expression")]
    [InlineData("x => x != 1", 0)]
    [InlineData("x => x == 1", 1)]
    [InlineData("x => x == 0", 0)]
    public async Task Analyze_WhenFilteringFlattenedElements_RetainsLiteralValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var e = new[] { 0 }.SelectMany(_ => new[] { 1 }).Where({{statement}})
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).GetEnumerator();
                    e.MoveNext();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
