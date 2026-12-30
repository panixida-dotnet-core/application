namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Lookup construction consumes every source element and selector immediately")]
    [InlineData("new[] { 0 }.ToLookup(x => { sortingParameters = SortingParameters.None; return x; })", 1)]
    [InlineData("new[] { 0 }.ToLookup(x => x, x => { sortingParameters = SortingParameters.None; return x; })", 1)]
    [InlineData("Values().ToLookup(x => x)", 1)]
    [InlineData("new int[0].ToLookup(x => { sortingParameters = SortingParameters.None; return x; })", 0)]
    public async Task Analyze_WhenCreatingALookup_ExecutesSelectorsAtTheCall(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 1;
                        sortingParameters = SortingParameters.None;
                        yield return 2;
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Lookups store groups and project their elements at construction")]
    [InlineData("sortingParameters = values.ToLookup(_ => 0)[0].First();", 0)]
    [InlineData("sortingParameters = values.ToLookup(_ => 0, _ => other)[0].First();", 1)]
    [InlineData("sortingParameters = values.ToLookup(_ => 0)[1].FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = values.ToLookup(_ => 0)[1].FirstOrDefault(other);", 1)]
    [InlineData("sortingParameters = values.ToLookup(_ => 0).First().First();", 0)]
    [InlineData("sortingParameters = values.ToLookup(x => x).First().Key;", 0)]
    [InlineData("sortingParameters = new[] { input, other }.ToLookup(_ => 1)[1].Last();", 1)]
    [InlineData("sortingParameters = new[] { input, other }.ToLookup(_ => 1)[1].First();", 0)]
    [InlineData("sortingParameters = values.ToLookup(_ => \"a\", StringComparer.OrdinalIgnoreCase)[\"A\"].First();", 0)]
    [InlineData("sortingParameters = values.ToLookup(_ => (string?)null)[null].First();", 0)]
    [InlineData("sortingParameters = values.ToLookup(_ => key)[1].FirstOrDefault(other);", 1)]
    [InlineData("sortingParameters = values.ToLookup(selector)[1].FirstOrDefault(other);", 1)]
    [InlineData("sortingParameters = values.Where(x => flag).ToLookup(_ => 0)[0].FirstOrDefault(other);", 1)]
    [InlineData("sortingParameters = Array.Empty<SortingParameters>().ToLookup(_ => 0)[0].FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = new[] { 0, 1 }.ToLookup(x => x, _ => input)[1].Single();", 0)]
    [InlineData("var lookup = values.ToLookup(_ => 0); values[0] = other; sortingParameters = lookup[0].First();", 0)]
    public async Task Analyze_WhenReadingAMaterializedLookup_UsesTheRequestedGroup(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, int key, Func<SortingParameters, int> selector)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { input };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
