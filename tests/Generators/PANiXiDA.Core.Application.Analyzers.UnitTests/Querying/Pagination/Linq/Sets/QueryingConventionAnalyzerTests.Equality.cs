namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Duplicate removal and unresolved predicates preserve possible later effects")]
    [InlineData("_ = Values().Distinct().Skip(1).First();", 1)]
    [InlineData("_ = Values().Skip(1).First();", 0)]
    [InlineData("_ = Values().Distinct().Take(1).ToList();", 0)]
    [InlineData("var e = Values().Distinct().GetEnumerator(); e.MoveNext(); e.MoveNext();", 1)]
    [InlineData("_ = new[] { sortingParameters, sortingParameters }.Distinct().ToArray();", 0)]
    [InlineData("_ = Values().Select(predicate).Distinct().ToArray();", 1)]
    [InlineData("_ = Values().First(predicate);", 1)]
    [InlineData("_ = Values().Where(predicate).First();", 1)]
    [InlineData("_ = Values().Any(predicate);", 1)]
    [InlineData("_ = Values().First();", 0)]
    public async Task Analyze_WhenFilteringRepeatedValues_TracksDistinctInputsAndUnknownCallbacks(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Func<int, bool> predicate)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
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

    [Theory(DisplayName = "Distinct honors the comparison policy before the next consumer")]
    [InlineData("Values().Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).First()", 1)]
    [InlineData("Values().Distinct(StringComparer.Ordinal).Skip(1).First()", 0)]
    [InlineData("Values().Distinct(external).Skip(1).First()", 1)]
    [InlineData("Values().Distinct(null).Skip(1).First()", 0)]
    [InlineData("Values().Distinct(System.Collections.Generic.EqualityComparer<string>.Default).ToList()", 1)]
    [InlineData("new[] { 0, 0 }.Distinct(System.Collections.Generic.EqualityComparer<int>.Default).ToList()", 0)]
    public async Task Analyze_WhenSupplyingAComparer_TracksKnownAndPossibleDuplicates(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, System.Collections.Generic.IEqualityComparer<string> external)
                {
                    System.Collections.Generic.IEnumerable<string> Values()
                    {
                        yield return "a";
                        yield return "A";
                        sortingParameters = SortingParameters.None;
                        yield return "b";
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Contains stops at the first equal element and preserves captured writes when it continues")]
    [InlineData("Values().Contains(0)", 0)]
    [InlineData("Values().Contains(1)", 1)]
    [InlineData("Values().Contains(2)", 1)]
    [InlineData("Values().Contains(index)", 1)]
    [InlineData("Values().Select(selector).Contains(0)", 1)]
    [InlineData("Values().Take(1).Contains(1)", 0)]
    [InlineData("Names().Contains(\"A\", StringComparer.OrdinalIgnoreCase)", 0)]
    [InlineData("Names().Contains(\"A\", StringComparer.Ordinal)", 1)]
    public async Task Analyze_WhenTestingMembership_RespectsTheEqualityPolicy(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, int index, Func<int, int> selector)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                    }
                    System.Collections.Generic.IEnumerable<string> Names()
                    {
                        yield return "a";
                        sortingParameters = SortingParameters.None;
                        yield return "b";
                    }
                    _ = {{statement}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
