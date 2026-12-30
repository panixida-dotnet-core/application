namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Arithmetic failures expose the paging values present when the operation can throw")]
    [InlineData("_ = 1 / divisor;", 1)]
    [InlineData("_ = 1 % divisor;", 1)]
    [InlineData("_ = (int?)1 / divisor;", 1)]
    [InlineData("_ = checked(divisor + 1);", 1)]
    [InlineData("_ = checked(divisor - 1);", 1)]
    [InlineData("_ = checked(divisor * divisor);", 1)]
    [InlineData("_ = checked(-divisor);", 1)]
    [InlineData("_ = checked((byte)divisor);", 1)]
    [InlineData("checked { divisor++; }", 1)]
    [InlineData("checked { divisor -= 1; }", 1)]
    [InlineData("divisor /= divisor - 1;", 1)]
    [InlineData("decimal amount = divisor; amount++;", 1)]
    [InlineData("_ = decimal.MaxValue + divisor;", 1)]
    [InlineData("_ = unchecked(divisor + 1);", 0)]
    [InlineData("divisor++;", 0)]
    [InlineData("_ = divisor == 0;", 0)]
    [InlineData("_ = 1d / divisor;", 0)]
    [InlineData("_ = 1f % divisor;", 0)]
    [InlineData("sortingParameters = input; _ = 1 / divisor;", 0)]
    public async Task Analyze_WhenArithmeticMayThrow_TracksInputsAtTheOperation(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int divisor)
                {
                    var input = sortingParameters;
                    try
                    {
                        sortingParameters = SortingParameters.None;
                        {{statement}}
                    }
                    catch (ArithmeticException)
                    {
                        return new PageQuery(paginationParameters, sortingParameters);
                    }

                    return null!;
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
