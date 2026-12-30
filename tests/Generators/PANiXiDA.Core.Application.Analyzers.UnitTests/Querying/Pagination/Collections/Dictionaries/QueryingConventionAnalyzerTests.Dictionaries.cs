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

    [Theory(DisplayName = "Dictionary writes update the selected key and preserve unrelated entries")]
    [InlineData("byId[42] = sortingParameters; sortingParameters = byId.GetValueOrDefault(42)!;", 0)]
    [InlineData("byId[42] = SortingParameters.None; sortingParameters = byId.GetValueOrDefault(42)!;", 1)]
    [InlineData("byId[42] = SortingParameters.None; sortingParameters = byId[17];", 0)]
    [InlineData("byId[0] = SortingParameters.None; sortingParameters = byId[42];", 0)]
    [InlineData("byId[0] = sortingParameters; sortingParameters = byId.GetValueOrDefault(0)!;", 0)]
    [InlineData("byId[0] = SortingParameters.None; sortingParameters = byId[0];", 1)]
    [InlineData("byId[key] = SortingParameters.None; sortingParameters = byId[17];", 1)]
    [InlineData("byId[key] = sortingParameters; sortingParameters = byId[42];", 0)]
    [InlineData("var other = new[] { 42 }.ToDictionary(x => x, x => sortingParameters); var alias = flag ? other : byId; alias[42] = SortingParameters.None; sortingParameters = byId[42];", 1)]
    [InlineData("var map = new[] { \"A\" }.ToDictionary(x => x, x => SortingParameters.None, StringComparer.OrdinalIgnoreCase); map[\"a\"] = sortingParameters; sortingParameters = map[\"A\"];", 0)]
    [InlineData("byId.Clear(); sortingParameters = byId.GetValueOrDefault(42, SortingParameters.None);", 1)]
    [InlineData("var alias = byId; alias.Clear(); sortingParameters = byId.GetValueOrDefault(42, sortingParameters);", 0)]
    [InlineData("byId.Remove(42); sortingParameters = byId.GetValueOrDefault(42, SortingParameters.None);", 1)]
    [InlineData("byId.Remove(42); sortingParameters = byId[17];", 0)]
    [InlineData("byId.Remove(1); sortingParameters = byId[42];", 0)]
    [InlineData("byId.Remove(key); sortingParameters = byId.GetValueOrDefault(42, SortingParameters.None);", 1)]
    [InlineData("byId.Remove(key); sortingParameters = byId.GetValueOrDefault(42, sortingParameters);", 0)]
    [InlineData("byId.Remove(42, out var saved); sortingParameters = saved!;", 0)]
    [InlineData("byId.Remove(42, out var saved); sortingParameters = byId.GetValueOrDefault(42, SortingParameters.None);", 1)]
    [InlineData("byId.Add(8, sortingParameters); sortingParameters = byId.GetValueOrDefault(8)!;", 0)]
    [InlineData("byId.Clear(); byId[42] = sortingParameters; sortingParameters = byId[42];", 0)]
    [InlineData("byId.Remove(42); byId.TryAdd(42, SortingParameters.None); sortingParameters = byId[42];", 1)]
    [InlineData("byId.TryAdd(42, SortingParameters.None); sortingParameters = byId[42];", 0)]
    [InlineData("byId.TryAdd(43, sortingParameters); sortingParameters = byId[43];", 0)]
    [InlineData("byId.TryGetValue(42, out var saved); sortingParameters = saved!;", 0)]
    [InlineData("byId.TryGetValue(3, out var saved); sortingParameters = saved!;", 1)]
    [InlineData("if (flag) byId.Clear(); sortingParameters = byId.GetValueOrDefault(42)!;", 1)]
    [InlineData("var other = new[] { 42 }.ToDictionary(x => x, x => sortingParameters); var alias = flag ? other : byId; alias.Remove(42); sortingParameters = byId.GetValueOrDefault(42, SortingParameters.None);", 1)]
    [InlineData("IDictionary<int, SortingParameters> alias = byId; alias.Remove(42); sortingParameters = byId.GetValueOrDefault(42)!;", 1)]
    [InlineData("byId[key] = sortingParameters; byId.Remove(42); sortingParameters = byId.GetValueOrDefault(42)!;", 1)]
    [InlineData("byId[key] = sortingParameters; byId.Remove(key); sortingParameters = byId.GetValueOrDefault(42)!;", 1)]
    [InlineData("byId.Remove(42); byId.Remove(17); sortingParameters = byId.GetValueOrDefault(17)!;", 1)]
    [InlineData("ICollection<KeyValuePair<int, SortingParameters>> alias = byId; alias.Add(KeyValuePair.Create(0, sortingParameters)); sortingParameters = byId[42];", 0)]
    [InlineData("byId[key] = SortingParameters.None; byId[secondKey] = sortingParameters; sortingParameters = byId[42];", 1)]
    [InlineData("byId[key] = sortingParameters; byId[secondKey] = sortingParameters; sortingParameters = byId[42];", 0)]
    [InlineData("byId[key] = sortingParameters; byId[secondKey] = SortingParameters.None; sortingParameters = byId[17];", 1)]
    [InlineData("byId[key] = SortingParameters.None; byId.Clear(); byId[secondKey] = sortingParameters; sortingParameters = byId.GetValueOrDefault(42, sortingParameters);", 0)]
    [InlineData("sortingParameters = external.GetValueOrDefault(42, sortingParameters);", 1)]
    [InlineData("var local = new Dictionary<int, SortingParameters> { [42] = SortingParameters.None }; sortingParameters = local.GetValueOrDefault(42, sortingParameters);", 1)]
    [InlineData("sortingParameters = byId.GetValueOrDefault(111, sortingParameters);", 0)]
    [InlineData("IDictionary<int, SortingParameters> map = byId; map.TryAdd(1, sortingParameters); sortingParameters = map[1];", 0)]
    [InlineData("IDictionary<int, SortingParameters> map = byId; map.TryAdd(1, SortingParameters.None); sortingParameters = map[1];", 1)]
    [InlineData("IDictionary<int, SortingParameters> map = byId; map.TryAdd(42, SortingParameters.None); sortingParameters = map[42];", 0)]
    [InlineData("IDictionary<int, SortingParameters> map = byId; map.Remove(42, out var saved); sortingParameters = saved!;", 0)]
    [InlineData("IDictionary<int, SortingParameters> map = byId; map.Remove(42, out var saved); sortingParameters = byId.GetValueOrDefault(42)!;", 1)]
    public async Task Analyze_WhenChangingDictionaryEntries_UsesKeysInsteadOfPositions(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync("using System.Collections.Generic;\n" + PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key, int secondKey, bool flag, IReadOnlyDictionary<int, SortingParameters> external)
                {
                    var byId = new[] { 42, 17 }.ToDictionary(x => x, x => sortingParameters);
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Unknown comparers keep both a possible match and fallback")]
    [InlineData("sortingParameters = stored.GetValueOrDefault(\"a\", input);", 1)]
    [InlineData("sortingParameters = new[] { input }.ToDictionary(_ => \"A\", comparer).GetValueOrDefault(\"a\", input);", 0)]
    [InlineData("sortingParameters = new[] { input }.ToDictionary(_ => \"A\", comparer).GetValueOrDefault(\"a\", other);", 1)]
    [InlineData("sortingParameters = new[] { other }.ToDictionary(_ => \"A\", StringComparer.Ordinal).GetValueOrDefault(\"a\", input);", 0)]
    [InlineData("sortingParameters = new[] { other }.ToDictionary(_ => \"A\", StringComparer.OrdinalIgnoreCase).GetValueOrDefault(\"a\", input);", 1)]
    public async Task Analyze_WhenReadingWithAnExternalComparer_ConsidersPossibleMatches(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync("using System.Collections.Generic;\n" + PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IEqualityComparer<string> comparer)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var stored = new[] { other }.ToDictionary(_ => "A", comparer);
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
