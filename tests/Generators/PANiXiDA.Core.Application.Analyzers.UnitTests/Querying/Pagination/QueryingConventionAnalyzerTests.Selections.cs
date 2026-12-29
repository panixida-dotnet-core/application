namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Element-returning terminals preserve the selected input instead of the enumerable")]
    [InlineData("Values().First()", 0)]
    [InlineData("new Holder().Result", 1)]
    [InlineData("Values().FirstOrDefault()!", 0)]
    [InlineData("Values().Last()", 1)]
    [InlineData("Values().Select(value => value).First()", 0)]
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
}
