namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Set operations discard duplicates and consume the exclusion sequence before yielding")]
    [InlineData("new[] { 0 }.Except(new[] { 0 })", 0)]
    [InlineData("new[] { 0 }.Select(selector).Except(new[] { 0 })", 1)]
    [InlineData("new[] { 0, 0 }.Except(new[] { 1 }).Skip(1)", 0)]
    [InlineData("new[] { 0, 1 }.Except(new[] { 1 })", 1)]
    [InlineData("new[] { \"a\" }.Except(new[] { \"A\" }, StringComparer.OrdinalIgnoreCase)", 0)]
    [InlineData("new[] { 1, 1 }.Intersect(new[] { 1 }).Skip(1)", 0)]
    [InlineData("new[] { 1 }.Intersect(new[] { 1, 2 })", 1)]
    [InlineData("new[] { 0 }.Intersect(new[] { 1 })", 0)]
    [InlineData("new[] { 0 }.Union(new[] { 0 }).Skip(1)", 0)]
    [InlineData("new[] { 0 }.Union(new[] { 1 }).Skip(1)", 1)]
    [InlineData("new[] { 0 }.Except(new[] { seen })", 1)]
    [InlineData("new[] { seen }.Except(new[] { 0 })", 1)]
    [InlineData("Enumerable.Except(second: new[] { 1 }, first: new[] { 1 })", 0)]
    public async Task Analyze_WhenCombiningSets_PreservesDifferencesAndIntersections(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<int, int> selector)
                {
                    var seen = 0;
                    _ = {{statement}}.Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Explicit enumerators and terminal operators consume set operands in order")]
    [InlineData("var e = new[] { 0 }.Except(new[] { 0 }).Select(x => { sortingParameters = SortingParameters.None; return x; }).GetEnumerator(); e.MoveNext();", 0)]
    [InlineData("var e = new[] { 0 }.Except(Other()).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = new[] { 0 }.Except(Other()).GetEnumerator(); e.Dispose();", 0)]
    [InlineData("_ = new[] { 1 }.Except(Other()).First();", 1)]
    [InlineData("_ = new[] { 1 }.Union(Other()).First();", 0)]
    [InlineData("_ = new[] { 1 }.Except(Other());", 0)]
    public async Task Analyze_WhenEnumeratingADifference_FiltersBeforeTheConsumer(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Other()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Unknown equality keeps both possible intersection outcomes")]
    [InlineData("comparer", 1)]
    [InlineData("external", 1)]
    [InlineData("StringComparer.Ordinal", 0)]
    [InlineData("StringComparer.OrdinalIgnoreCase", 1)]
    public async Task Analyze_WhenIntersectingWithAnUnknownComparer_ConsidersPossibleMatches(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IEqualityComparer<string> external)
                {
                    var comparer = StringComparer.OrdinalIgnoreCase;
                    _ = new[] { "A" }.Intersect(new[] { "a" }, {{statement}})
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An optional key cannot establish membership in the second operand")]
    [InlineData("input.Except(optional)", 1)]
    [InlineData("input.Except(input.Concat(optional))", 0)]
    [InlineData("input.Except(optional.Concat(input))", 0)]
    [InlineData("input.Intersect(optional)", 1)]
    [InlineData("input.Except(optional.Concat(new[] { 1 }))", 1)]
    [InlineData("input.Intersect(optional.Concat(new[] { 1 }))", 1)]
    public async Task Analyze_WhenBuildingAFilteredSet_KeepsPossibleMembership(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var input = new[] { 0 };
                    var optional = input.Where(_ => flag);
                    _ = {{statement}}.Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "DistinctBy keeps the first element for each projected key")]
    [InlineData("new[] { 0, 1 }.DistinctBy(_ => 0)", 0)]
    [InlineData("new[] { 0, 1 }.DistinctBy(x => x)", 1)]
    [InlineData("new[] { 0, 0 }.DistinctBy(x => x)", 0)]
    [InlineData("new[] { \"A\", \"a\" }.DistinctBy(x => x, StringComparer.OrdinalIgnoreCase)", 0)]
    [InlineData("new[] { \"A\", \"a\" }.DistinctBy(x => x, StringComparer.Ordinal)", 1)]
    [InlineData("new[] { 1, 2 }.DistinctBy(x => x.ToString())", 1)]
    [InlineData("new[] { 0, 0 }.DistinctBy(x => { sortingParameters = SortingParameters.None; return 0; })", 1)]
    public async Task Analyze_WhenDeduplicatingSelectedKeys_EmitsTheOriginalValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    _ = {{statement}}.Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A guaranteed duplicate still produces an effect if the earlier key was optional")]
    [InlineData("optional.Concat(input).Distinct()", 0)]
    [InlineData("input.Concat(optional).Distinct()", 0)]
    [InlineData("optional.Concat(optional).Distinct()", 1)]
    [InlineData("optional.Concat(input).DistinctBy(x => x)", 0)]
    [InlineData("optional.Distinct()", 1)]
    public async Task Analyze_WhenDeduplicatingOptionalKeys_PreservesGuaranteedEffects(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var input = new[] { 0 };
                    var optional = input.Where(_ => flag);
                    _ = {{statement}}.Select(x => { sortingParameters = saved; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Hash sets retain source origins without depending on enumeration order")]
    [InlineData("sortingParameters = new[] { input }.ToHashSet().First();", 0)]
    [InlineData("sortingParameters = new[] { other }.ToHashSet().First();", 1)]
    [InlineData("sortingParameters = new[] { input, input }.ToHashSet().First();", 0)]
    [InlineData("sortingParameters = new[] { input, other }.ToHashSet().First();", 1)]
    [InlineData("sortingParameters = new[] { input, other }.ToHashSet().Last();", 1)]
    [InlineData("sortingParameters = new[] { input }.Where(x => flag).ToHashSet().FirstOrDefault(other);", 1)]
    [InlineData("sortingParameters = new[] { input }.Where(x => flag).ToHashSet().FirstOrDefault(input);", 0)]
    [InlineData("sortingParameters = Array.Empty<SortingParameters>().ToHashSet().FirstOrDefault(input);", 0)]
    [InlineData("new[] { 1, 1 }.ToHashSet().Skip(1).Select(x => { sortingParameters = other; return x; }).ToList();", 0)]
    [InlineData("new[] { 1, 2 }.ToHashSet().Skip(1).Select(x => { sortingParameters = other; return x; }).ToList();", 1)]
    [InlineData("new[] { \"A\", \"a\" }.ToHashSet(StringComparer.OrdinalIgnoreCase).Skip(1).Select(x => { sortingParameters = other; return x; }).ToList();", 0)]
    [InlineData("new[] { \"A\", \"a\" }.ToHashSet(StringComparer.Ordinal).Skip(1).Select(x => { sortingParameters = other; return x; }).ToList();", 1)]
    [InlineData("var values = new[] { input }.ToList(); var set = values.ToHashSet(); values[0] = other; sortingParameters = set.First();", 0)]
    [InlineData("new[] { input }.Select(selector).ToHashSet().Select(x => { sortingParameters = other; return x; }).ToList();", 1)]
    public async Task Analyze_WhenMaterializingHashSets_AccountsForDuplicateAndUnorderedValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, Func<SortingParameters, int> selector)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An unresolved distinct key can suppress a downstream callback")]
    [InlineData("values.DistinctBy(_ => key)", 1)]
    [InlineData("values.DistinctBy(selector)", 1)]
    [InlineData("values.DistinctBy(x => x)", 0)]
    [InlineData("values.Distinct(comparer)", 1)]
    [InlineData("values.Distinct()", 0)]
    [InlineData("new[] { key, 1 }.Distinct()", 1)]
    [InlineData("new[] { 1, key }.Distinct()", 1)]
    [InlineData("values.Where(_ => flag).Concat(values).Distinct()", 1)]
    public async Task Analyze_WhenDeduplicatingDynamicKeys_PreservesSkippedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key, bool flag, Func<int, int> selector, System.Collections.Generic.IEqualityComparer<int> comparer)
                {
                    var input = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var values = new[] { 0, 1 };
                    _ = {{statement}}.Skip(1).Select(x => { sortingParameters = input; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
