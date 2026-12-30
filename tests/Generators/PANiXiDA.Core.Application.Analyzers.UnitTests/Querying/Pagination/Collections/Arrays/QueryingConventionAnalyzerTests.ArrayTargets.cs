namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "The assignment destination is fixed before evaluating the right-hand side")]
    [InlineData("values[0] = Switch(); sortingParameters = values[0];", 1)]
    [InlineData("values[0] = Switch(); sortingParameters = original[0];", 0)]
    [InlineData("values[0] = flag ? Switch() : input; sortingParameters = values[0];", 1)]
    [InlineData("values[0] = flag ? Switch() : input; sortingParameters = original[0];", 0)]
    [InlineData("values[0] = SortingParameters.None; values[0] = Switch(); sortingParameters = original[0];", 0)]
    [InlineData("values[0] = Switch(); values[0] = input; sortingParameters = values[0];", 0)]
    public async Task Analyze_WhenReassigningAnArrayDuringAWrite_UsesTheOriginalTarget(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = sortingParameters;
                    var values = new[] { input };
                    var original = values;
                    SortingParameters Switch()
                    {
                        values = new[] { SortingParameters.None };
                        return input;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
