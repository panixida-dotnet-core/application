namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "ResultPattern retains the successful query and its mutable paging members")]
    [InlineData("var request = result.Value;", 0)]
    [InlineData("if (result is not { Value: var request }) throw new InvalidOperationException();", 0)]
    [InlineData("if (result is not { ValueOrDefault: { } request }) throw new InvalidOperationException();", 0)]
    [InlineData("if (Task.FromResult(result) is not { Result.Value: var request }) throw new InvalidOperationException();", 0)]
    [InlineData("if (Result.Success(query) is not { Value: var request }) throw new InvalidOperationException(); query.SortingParameters = SortingParameters.None;", 1)]
    [InlineData("var request = result.ValueOrDefault!;", 0)]
    [InlineData("if (!result.TryGetValue(out var request)) throw new InvalidOperationException();", 0)]
    [InlineData("var request = result.Value; request.SortingParameters = SortingParameters.None;", 1)]
    [InlineData("var request = Result.Success(query).Value; query.SortingParameters = SortingParameters.None;", 1)]
    public async Task Analyze_WhenExtractingResultValues_TracksTheReturnedInstance(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public abstract class Mapper
            {
                public abstract Task<Result<Mutable>> CreateAsync(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                public async Task<PageQuery> Map(Mutable query)
                {
                    var result = await CreateAsync(query.PaginationParameters, query.SortingParameters);
                    {{statement}}
                    return new PageQuery(request.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Fact(DisplayName = "Methods sharing ResultPattern names do not unwrap unrelated data")]
    public async Task Analyze_WhenMemberNamesOverlap_UsesTheActualResultContract()
    {
        var diagnostics = await AnalyzeAsync(MutableSource + """
            public abstract class Factory
            {
                public abstract Mutable Value { get; }
                public abstract Result<Mutable> Success();
                public abstract bool TryGetValue(out Mutable request);
                public PageQuery Create(Mutable query)
                {
                    _ = Result.Success();
                    _ = Success();
                    _ = TryGetValue(out var request);
                    return new PageQuery(Value.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding, Forwarding]);
    }

    [Theory(DisplayName = "A query factory inherits valid members of a supplied query")]
    [InlineData("", "Copy(query)", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "Copy(query)", 1)]
    [InlineData("", "Load(() => query)", 2)]
    public async Task Analyze_WhenAFactoryTakesAQuery_ChecksTheCurrentMembers(string update, string expression, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public abstract class Mapper
            {
                public abstract Mutable Copy(Mutable query);
                public abstract Mutable Load(Func<Mutable> source);
                public PageQuery Map(Mutable query)
                {
                    {{update}}
                    var request = {{expression}};
                    return new PageQuery(request.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
