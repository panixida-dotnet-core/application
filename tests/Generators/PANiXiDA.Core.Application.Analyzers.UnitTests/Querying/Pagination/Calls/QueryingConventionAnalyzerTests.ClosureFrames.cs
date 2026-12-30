namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Returned closures use the context of the invocation that created them")]
    [InlineData("var first = Wrap(input); _ = Wrap(other); sortingParameters = first();", 0)]
    [InlineData("var first = Wrap(other); _ = Wrap(input); sortingParameters = first();", 1)]
    [InlineData("var first = Wrap(input); var second = Wrap(other); _ = first(); sortingParameters = second();", 1)]
    [InlineData("var first = Wrap(other); var second = Wrap(input); _ = first(); sortingParameters = second();", 0)]
    [InlineData("var first = Wrap(input); _ = Wrap(other); sortingParameters = Task.Run(first).GetAwaiter().GetResult();", 0)]
    [InlineData("var first = Wrap(other); _ = Wrap(input); sortingParameters = Task.Run(first).GetAwaiter().GetResult();", 1)]
    [InlineData("var first = Wrap(input); _ = Wrap(other); sortingParameters = new[] { 1 }.Select(_ => first()).Single();", 0)]
    public async Task Analyze_WhenWrappingClosureFactories_PreservesSeparateFrames(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    Func<SortingParameters> Capture(SortingParameters value) => () => value;
                    Func<SortingParameters> Wrap(SortingParameters value) => Capture(value);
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
