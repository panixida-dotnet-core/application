namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Independent iterator calls retain the storage allocated at their own yields")]
    [InlineData("var first = Wrap(other).First(); _ = Wrap(input).First(); sortingParameters = first[0];", 1)]
    [InlineData("var first = Wrap(input).First(); _ = Wrap(other).First(); sortingParameters = first[0];", 0)]
    [InlineData("var first = Wrap(input).First(); var next = Wrap(input).First(); next[0] = other; sortingParameters = first[0];", 0)]
    [InlineData("var first = Wrap(input).First(); first[0] = other; sortingParameters = first[0];", 1)]
    [InlineData("var e = Wrap(input).GetEnumerator(); e.MoveNext(); var first = e.Current; _ = Wrap(other).First(); sortingParameters = first[0];", 0)]
    [InlineData("var e = Wrap(other).GetEnumerator(); e.MoveNext(); var first = e.Current; _ = Wrap(input).First(); sortingParameters = first[0];", 1)]
    public async Task Analyze_WhenResumingIteratorFactories_PreservesSeparateArrays(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    System.Collections.Generic.IEnumerable<SortingParameters[]> Wrap(SortingParameters x)
                    {
                        yield return new[] { x };
                    }
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
