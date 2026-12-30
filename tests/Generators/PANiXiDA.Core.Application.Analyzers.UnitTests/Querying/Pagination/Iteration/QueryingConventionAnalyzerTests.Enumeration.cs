namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Element-returning terminals preserve the selected input instead of the enumerable")]
    [InlineData("Values().First()", 0)]
    [InlineData("Values().Reverse().First()", 1)]
    [InlineData("Values().Reverse().Skip(1).First()", 0)]
    [InlineData("Values().Skip(1).Single()", 1)]
    [InlineData("Values().Reverse().Last()", 0)]
    [InlineData("Values().Reverse().Select(value => value).First()", 1)]
    [InlineData("new Holder().Result", 1)]
    [InlineData("Values().FirstOrDefault()!", 0)]
    [InlineData("Values().Last()", 1)]
    [InlineData("Values().Select(value => value).First()", 0)]
    [InlineData("Values().Select(value => { value = SortingParameters.None; return value; }).First()", 1)]
    [InlineData("Values().Select(value => { var saved = value; value = SortingParameters.None; return saved; }).First()", 0)]
    [InlineData("Values().Select(value => SortingParameters.None).First()", 1)]
    [InlineData("Values().Select(value => sortingParameters).LastOrDefault()!", 0)]
    [InlineData("Values().Where(value => true).First()", 0)]
    public async Task Analyze_WhenSelectingAnElement_ReturnsTheSelectedValue(string expression, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Holder { public SortingParameters Result => SortingParameters.None; }
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Values()
                    {
                        yield return sortingParameters;
                        yield return SortingParameters.None;
                    }
                    var sort = {{expression}};
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Current returns the value of the last successful advance")]
    [InlineData("var e = Values().GetEnumerator(); e.MoveNext(); return Map(e.Current);", 0)]
    [InlineData("var e = Values().Reverse().GetEnumerator(); e.MoveNext(); return Map(e.Current);", 1)]
    [InlineData("var e = Values().Reverse().GetEnumerator(); e.MoveNext(); e.MoveNext(); return Map(e.Current);", 0)]
    [InlineData("var e = Enumerable.Repeat(SortingParameters.None, 1).GetEnumerator(); e.MoveNext(); return Map(e.Current);", 1)]
    [InlineData("var e = new[] { SortingParameters.None }.AsEnumerable().GetEnumerator(); e.MoveNext(); return Map(e.Current);", 1)]
    [InlineData("var e = Values().OrderBy(value => 0).GetEnumerator(); e.MoveNext(); return Map(e.Current);", 0)]
    [InlineData("var e = Values().GetEnumerator(); e.MoveNext(); e.MoveNext(); return Map(e.Current);", 1)]
    [InlineData("var e = Values().Select(value => SortingParameters.None).GetEnumerator(); e.MoveNext(); return Map(e.Current);", 1)]
    [InlineData("var e = Values().Take(1).GetEnumerator(); e.MoveNext(); return Map(e.Current);", 0)]
    [InlineData("foreach (var value in Values()) return Map(value); return null!;", 0)]
    [InlineData("foreach (var value in Values()) _ = Map(value); return null!;", 1)]
    public async Task Analyze_WhenReadingTheEnumerator_UsesTheYieldedOrigin(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Build(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Values()
                    {
                        yield return sortingParameters;
                        yield return SortingParameters.None;
                    }
                    PageQuery Map(SortingParameters value) => new PageQuery(paginationParameters, value);
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Buffering operators consume their source before a short terminal receives an element")]
    [InlineData("Reverse().First()", 1)]
    [InlineData("OrderBy(value => value).First()", 1)]
    [InlineData("OrderByDescending(value => value).First()", 1)]
    [InlineData("Take(1).Reverse().First()", 0)]
    [InlineData("Reverse().Take(1).First()", 1)]
    [InlineData("Reverse().Where(value => value == 1).First()", 1)]
    [InlineData("Reverse().Select(value => 1).First()", 1)]
    [InlineData("Reverse().Reverse().First()", 1)]
    [InlineData("OrderBy(Key).ToList()", 1)]
    [InlineData("OrderBy(value => value).Where(value => false).ToArray()", 1)]
    [InlineData("Reverse()", 0)]
    [InlineData("First()", 0)]
    public async Task Analyze_WhenATerminalFollowsABuffer_ConsumesTheSource(string terminal, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                static int Key(int value) => value;
                public PageQuery Build(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    _ = Values().{{terminal}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Explicit and implicit cursors advance past rejected elements before exposing Current")]
    [InlineData("var e = Values().Where(value => value == 1).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = Values().Skip(1).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("foreach (var value in Values().Skip(1)) break;", 1)]
    [InlineData("var e = Values().Reverse().GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = Values().OrderBy(value => value).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = Values().Take(1).GetEnumerator(); e.MoveNext(); e.MoveNext();", 0)]
    [InlineData("var e = Values().Take(2).GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("var e = Values().Take(1).Where(value => false).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = Values().Take(1).GetEnumerator(); var other = Values().Take(1).GetEnumerator(); e.MoveNext(); other.MoveNext(); other.MoveNext();", 0)]
    [InlineData("var e = Values().Reverse().GetEnumerator(); e.MoveNext(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("using var e = Values().Reverse().GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("foreach (var item in Values().Take(1)) { }", 0)]
    [InlineData("var e = Values().Where(value => value == 0).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = Values().Where(value => false).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("foreach (var value in Values().Where(value => value != 0)) break;", 1)]
    [InlineData("var e = Values().Where(value => true).GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    public async Task Analyze_WhenAdvancingFilteredCursors_ObservesWritesBetweenYields(string statement, int count)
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
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Repeated occurrences of the same enumerable execute independently in source order")]
    [InlineData("values.First()", 0)]
    [InlineData("values.Last()", 0)]
    [InlineData("values.Concat(values).First()", 0)]
    [InlineData("values.Concat(values).Last()", 1)]
    [InlineData("values.Concat(values).Concat(values).Last()", 1)]
    public async Task Analyze_WhenReusingAnIterator_EnumeratesEachOccurrence(string expression, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters> Values()
                    {
                        yield return sortingParameters;
                        sortingParameters = SortingParameters.None;
                    }
                    var values = Values();
                    var sort = {{expression}};
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
