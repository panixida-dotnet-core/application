namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Only ordinal comparers allow deterministic folding of string keys")]
    [InlineData("StringComparer.Ordinal", 1)]
    [InlineData("StringComparer.OrdinalIgnoreCase", 0)]
    [InlineData("StringComparer.CurrentCultureIgnoreCase", 1)]
    [InlineData("StringComparer.CurrentCulture", 1)]
    [InlineData("StringComparer.InvariantCultureIgnoreCase", 1)]
    public async Task Analyze_WhenUsingCultureComparers_PreservesRuntimeAlternatives(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var source = new[] { "i", "I" };
                    _ = source.Distinct({{statement}}).Skip(1).Select(value => sortingParameters = SortingParameters.None).ToList();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
