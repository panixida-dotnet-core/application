namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Materialized dictionaries keep element projections apart from source origins")]
    [InlineData("var byId = input.ToDictionary(_ => 0, _ => SortingParameters.None); sortingParameters = byId.GetValueOrDefault(0)!;", 1)]
    [InlineData("var byId = input.ToDictionary(_ => 0); sortingParameters = byId.GetValueOrDefault(0)!;", 0)]
    [InlineData("var byId = input.ToDictionary(selector); sortingParameters = byId.GetValueOrDefault(0)!;", 1)]
    [InlineData("var byId = new[] { (0, sortingParameters) }.ToDictionary(); sortingParameters = byId.GetValueOrDefault(0)!;", 0)]
    [InlineData("var byId = new[] { (0, SortingParameters.None) }.ToDictionary(); sortingParameters = byId.GetValueOrDefault(0)!;", 1)]
    [InlineData("var byId = new[] { KeyValuePair.Create(0, sortingParameters) }.ToDictionary(); sortingParameters = byId[0];", 0)]
    [InlineData("var byId = input.Select(pair).ToDictionary(); sortingParameters = byId.GetValueOrDefault(0)!;", 1)]
    [InlineData("var byId = input.ToDictionary(_ => 0, x => x); sortingParameters = byId[0];", 0)]
    [InlineData("var byId = input.ToDictionary(_ => \"key\", _ => SortingParameters.None); sortingParameters = byId[\"key\"];", 1)]
    [InlineData("var byId = input.ToDictionary(_ => 0); sortingParameters = byId.GetValueOrDefault(1, sortingParameters);", 0)]
    [InlineData("var byId = input.ToDictionary(_ => 0); sortingParameters = byId.GetValueOrDefault(1)!;", 1)]
    [InlineData("var byId = input.ToDictionary(_ => 0); sortingParameters = byId.GetValueOrDefault(key)!;", 1)]
    [InlineData("var byId = input.ToDictionary(_ => key); sortingParameters = byId.GetValueOrDefault(1)!;", 1)]
    [InlineData("var byId = new[] { 0, 1 }.ToDictionary(x => x, x => sortingParameters); sortingParameters = byId[1];", 0)]
    [InlineData("var byId = input.Where(_ => flag).ToDictionary(_ => 0); sortingParameters = byId.GetValueOrDefault(0)!;", 1)]
    [InlineData("var byId = input.ToDictionary(_ => \"A\", StringComparer.OrdinalIgnoreCase); sortingParameters = byId.GetValueOrDefault(\"a\")!;", 0)]
    [InlineData("var byId = input.ToDictionary(_ => 0, _ => sortingParameters); sortingParameters = byId.GetValueOrDefault(0, SortingParameters.None);", 0)]
    public async Task Analyze_WhenReadingProjectedDictionaryValues_UsesTheStoredElement(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync("using System.Collections.Generic;\n" + PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key, bool flag, Func<SortingParameters, int> selector,
                    Func<SortingParameters, KeyValuePair<int, SortingParameters>> pair)
                {
                    var input = new[] { sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
