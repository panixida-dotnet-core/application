namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "GroupBy consumes the entire source before exposing a group")]
    [InlineData("_ = Values().GroupBy(x => x).First();", 1)]
    [InlineData("_ = Values().GroupBy(x => x);", 0)]
    [InlineData("_ = Values().GroupBy(x => 0).Any();", 1)]
    [InlineData("var e = Values().GroupBy(x => x).GetEnumerator(); e.MoveNext();", 1)]
    [InlineData("var e = Values().GroupBy(x => x).GetEnumerator(); e.Dispose();", 0)]
    [InlineData("_ = Values().Take(1).GroupBy(x => x).First();", 0)]
    [InlineData("_ = new[] { 0, 1 }.GroupBy(_ => 0).Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 0)]
    [InlineData("_ = new[] { 0, 1 }.GroupBy(x => x).Skip(1).Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();", 1)]
    [InlineData("_ = new[] { 0, 1 }.GroupBy(x => { sortingParameters = SortingParameters.None; return x; }).First();", 1)]
    public async Task Analyze_WhenConsumingAGroup_BuffersItsSource(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Grouping retains key and element provenance and separates result projection")]
    [InlineData("input.GroupBy(x => x).First().Key", 0)]
    [InlineData("input.GroupBy(x => SortingParameters.None).First().Key", 1)]
    [InlineData("input.GroupBy(x => 0).First().First()", 0)]
    [InlineData("input.GroupBy(x => 0, x => SortingParameters.None).First().First()", 1)]
    [InlineData("input.GroupBy(x => 0, (key, items) => items.First()).First()", 0)]
    [InlineData("input.GroupBy(x => (string)null).First().First()", 0)]
    [InlineData("input.GroupBy(selector).First().First()", 0)]
    [InlineData("input.GroupBy(x => 0, (key, items) => items.First()).Last()", 0)]
    [InlineData("new { Key = SortingParameters.None }.Key", 1)]
    [InlineData("new System.Collections.Generic.KeyValuePair<SortingParameters, int>(SortingParameters.None, 0).Key", 1)]
    public async Task Analyze_WhenProjectingAGroup_RetainsGroupedValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<SortingParameters, int> selector)
                {
                    var input = new[] { sortingParameters };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Captured keys share a group and unresolved keys may coincide")]
    [InlineData("_ => key", 0)]
    [InlineData("_ => local", 0)]
    [InlineData("x => key", 0)]
    [InlineData("x => x", 1)]
    [InlineData("selector", 1)]
    [InlineData("x => x.GetHashCode()", 1)]
    public async Task Analyze_WhenGroupingByACapturedKey_RespectsKnownIdentity(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key, Func<int, int> selector)
                {
                    var local = key;
                    _ = new[] { 0, 1 }.GroupBy({{statement}}).Skip(1)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Individual optional members remain optional in a guaranteed group")]
    [InlineData("optional.Concat(replacement).GroupBy(_ => 0).First().First()", 1)]
    [InlineData("optional.Concat(new[] { sortingParameters }).GroupBy(_ => 0).First().First()", 0)]
    [InlineData("replacement.Concat(optional).GroupBy(_ => 0).First().Last()", 1)]
    [InlineData("optional.Concat(replacement).GroupBy(_ => 0, (key, items) => items.First()).First()", 1)]
    [InlineData("optional.Concat(replacement).ToList().First()", 1)]
    [InlineData("optional.Concat(replacement).ToArray().First()", 1)]
    public async Task Analyze_WhenGroupingFilteredValues_PreservesMemberOptionality(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var optional = new[] { sortingParameters }.Where(_ => flag);
                    var replacement = new[] { SortingParameters.None };
                    sortingParameters = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Writes invalidate captured grouping key identity")]
    [InlineData("x => { key = x; return key; }", 1)]
    [InlineData("x => { parameter = x; return parameter; }", 1)]
    [InlineData("x => { key++; return key; }", 1)]
    [InlineData("x => { key += x; return key; }", 1)]
    [InlineData("x => { values[0]++; return key; }", 0)]
    [InlineData("x => { key = x; return parameter; }", 0)]
    public async Task Analyze_WhenUpdatingCapturedGroupingKeys_AllowsMultipleGroups(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int parameter)
                {
                    var key = 0;
                    var values = new[] { 0 };
                    _ = new[] { 0, 1 }.GroupBy({{statement}}).Skip(1)
                        .Select(x => { sortingParameters = SortingParameters.None; return x; }).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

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

    [Theory(DisplayName = "Unresolved keys may coincide with a previous group")]
    [InlineData("sortingParameters = values.GroupBy(selector).First().Last();", 1)]
    [InlineData("sortingParameters = values.GroupBy(selector).First().First();", 0)]
    [InlineData("sortingParameters = values.GroupBy(selector, x => x).First().Last();", 1)]
    [InlineData("sortingParameters = values.ToLookup(selector).First().Last();", 1)]
    [InlineData("sortingParameters = values.GroupBy(x => key).First().Last();", 1)]
    [InlineData("sortingParameters = new[] { input, input }.GroupBy(selector).First().Last();", 0)]
    [InlineData("sortingParameters = values.GroupBy(x => 1, comparer).First().Last();", 1)]
    [InlineData("sortingParameters = values.GroupBy(x => 1, comparer).First().First();", 0)]
    public async Task Analyze_WhenGroupingUnknownKeys_KeepsPossibleSharedMembership(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int key, Func<SortingParameters, int> selector, System.Collections.Generic.IEqualityComparer<int> comparer)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var values = new[] { input, other };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
