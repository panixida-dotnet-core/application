namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Evaluated predicates and projections update captured paging inputs")]
    [InlineData("Any(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("Count(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("LongCount(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("Count(value => true)", 0)]
    [InlineData("Count()", 0)]
    [InlineData("ToDictionary(value => value, value => { sortingParameters = SortingParameters.None; return value; })", 1)]
    [InlineData("ToDictionary(value => { sortingParameters = SortingParameters.None; return value; }, value => { sortingParameters = saved; return value; })", 0)]
    [InlineData("ToDictionary(value => { sortingParameters = SortingParameters.None; return value; })", 1)]
    [InlineData("All(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("FirstOrDefault(value => { sortingParameters = SortingParameters.None; return false; })", 1)]
    [InlineData("First(value => { sortingParameters = saved; return true; })", 0)]
    [InlineData("Where(value => { sortingParameters = SortingParameters.None; return false; }).Any()", 1)]
    [InlineData("Where(value => false).Any(value => { sortingParameters = SortingParameters.None; return true; })", 0)]
    [InlineData("Select(value => { sortingParameters = SortingParameters.None; return value; }).ToArray()", 1)]
    [InlineData("DistinctBy(value => { sortingParameters = SortingParameters.None; return value; }).ToArray()", 1)]
    [InlineData("Select(value => { sortingParameters = SortingParameters.None; return value; })", 0)]
    public async Task Analyze_WhenEvaluatingPipelineCallbacks_AppliesWritesInOrder(string pipeline, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Values() { yield return 0; }
                    _ = Values().{{pipeline}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Paging calls inside a predicate observe iterator writes before the predicate runs")]
    [InlineData("", 0)]
    [InlineData("sortingParameters = SortingParameters.None;", 1)]
    public async Task Analyze_WhenAPredicateForwardsInputs_UsesTheStateAtEnumeration(string update, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public bool Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values() { {{update}} yield return 0; }
                    return Values().Any(value =>
                    {
                        _ = new PageQuery(paginationParameters, sortingParameters);
                        return true;
                    });
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Recursive LINQ callbacks summarize repeated entry without exhausting the stack")]
    [InlineData("int Project(int value) => value == 0 ? 0 : new[] { 0 }.Select(Project).First();", 0)]
    [InlineData("int Project(int value) { sortingParameters = SortingParameters.None; return value == 0 ? 0 : new[] { 0 }.Select(Project).First(); }", 1)]
    [InlineData("int Project(int value) => new[] { value }.Select(Next).First(); int Next(int value) => value == 0 ? 0 : new[] { 0 }.Select(Project).First();", 0)]
    public async Task Analyze_WhenInvokingARecursiveProjection_BoundsReentry(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                    _ = new[] { 1 }.Select(Project).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Deferred LINQ callbacks observe values when the consumer invokes them")]
    [InlineData("sortingParameters = saved; pending.ToArray();", 0)]
    [InlineData("pending.ToArray(); sortingParameters = saved;", 1)]
    [InlineData("sortingParameters = saved; pending.First(); sortingParameters = SortingParameters.None; pending.ToArray();", 1)]
    [InlineData("sortingParameters = saved; pending.GetEnumerator().MoveNext();", 0)]
    public async Task Analyze_WhenEnumeratingALaterProjection_ReadsTheClosureAtExecution(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var pending = new[] { 0 }.Select(_ => new PageQuery(paginationParameters, sortingParameters));
                    {{statement}}
                    sortingParameters = saved;
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
