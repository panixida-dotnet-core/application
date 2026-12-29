namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Writes through an array alias change the corresponding element of the original allocation")]
    [InlineData("values[0] = SortingParameters.None;", 1)]
    [InlineData("alias[0] = SortingParameters.None;", 1)]
    [InlineData("alias[1] = SortingParameters.None;", 0)]
    [InlineData("alias[0] = SortingParameters.None; values[0] = sortingParameters;", 0)]
    [InlineData("alias[index] = SortingParameters.None;", 1)]
    [InlineData("alias[index] = sortingParameters;", 0)]
    [InlineData("if (index == 0) alias[0] = SortingParameters.None;", 1)]
    [InlineData("if (index == 0) alias = new[] { sortingParameters }; alias[0] = SortingParameters.None;", 1)]
    [InlineData("if (index == 0) values = new[] { sortingParameters };", 0)]
    [InlineData("if (index == 0) values = new[] { SortingParameters.None };", 1)]
    [InlineData("values = new SortingParameters[1]; values[0] = sortingParameters;", 0)]
    [InlineData("values = [sortingParameters];", 0)]
    [InlineData("ref var element = ref values[0]; element = SortingParameters.None;", 1)]
    [InlineData("ref var element = ref alias[0]; alias = [SortingParameters.None]; values[0] = element;", 0)]
    [InlineData("ref var element = ref alias[index]; values[0] = element;", 1)]
    [InlineData("var grid = new SortingParameters[1, 1]; grid[0, 0] = sortingParameters;", 0)]
    [InlineData("void Reset(SortingParameters[] input) => input[0] = SortingParameters.None; Reset(alias);", 1)]
    [InlineData("void Reset(ref SortingParameters input) => input = SortingParameters.None; Reset(ref alias[0]);", 1)]
    public async Task Analyze_WhenUpdatingAnArray_TracksStorageAcrossAliases(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index)
                {
                    var values = new[] { sortingParameters, SortingParameters.None };
                    var alias = values;
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An array supplied by the caller has no known input provenance")]
    [InlineData("values[0] = SortingParameters.None;", 1)]
    [InlineData("values = [sortingParameters];", 0)]
    public async Task Analyze_WhenReadingAnExternalArray_RequiresKnownElements(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, SortingParameters[] values)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, values[0]);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
