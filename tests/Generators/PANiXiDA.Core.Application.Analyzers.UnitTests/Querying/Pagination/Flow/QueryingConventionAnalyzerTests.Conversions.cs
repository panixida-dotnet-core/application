namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Throwing conversions preserve the current arguments for exception handlers")]
    [InlineData("_ = (string)value;", 1)]
    [InlineData("_ = (IDisposable)value;", 1)]
    [InlineData("_ = (int)value;", 1)]
    [InlineData("_ = (int?)value;", 1)]
    [InlineData("_ = (int)number!;", 1)]
    [InlineData("_ = value as string;", 0)]
    [InlineData("_ = value as int?;", 0)]
    [InlineData("_ = (object)number!;", 0)]
    [InlineData("_ = (object)text;", 0)]
    [InlineData("sortingParameters = input; _ = (string)value;", 0)]
    public async Task Analyze_WhenACastMayThrow_TracksTheStateAtConversion(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters,
                    object value, int? number, string text)
                {
                    var input = sortingParameters;
                    try
                    {
                        sortingParameters = SortingParameters.None;
                        {{statement}}
                    }
                    catch (Exception)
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
