namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string MutableSource = PageSource + """
        public class Mutable : IQuery<Result<PaginationResult<int>>>
        {
            public PaginationParameters PaginationParameters { get; set; } = new(1, 10);
            public SortingParameters SortingParameters { get; set; } = SortingParameters.None;
        }

        """;

    [Theory(DisplayName = "Value type queries are independent copies unless explicitly aliased by reference")]
    [InlineData("var copy = query; copy.SortingParameters = SortingParameters.None;", "query", 0)]
    [InlineData("var copy = query; copy.SortingParameters = SortingParameters.None;", "copy", 1)]
    [InlineData("var copy = query; query.SortingParameters = SortingParameters.None;", "copy", 0)]
    [InlineData("var copy = query with { SortingParameters = SortingParameters.None };", "query", 0)]
    [InlineData("var copy = query with { SortingParameters = SortingParameters.None };", "copy", 1)]
    [InlineData("ref var copy = ref query; copy.SortingParameters = SortingParameters.None;", "query", 1)]
    [InlineData("var copy = default(StructQuery);", "copy", 2)]
    [InlineData("var copy = (query, 1); copy.Item1.SortingParameters = SortingParameters.None;", "query", 0)]
    [InlineData("var values = (query, 1); var copy = values; copy.Item1.SortingParameters = SortingParameters.None;", "values.Item1", 0)]
    [InlineData("var values = (query, 1); var copy = values; copy.Item1.SortingParameters = SortingParameters.None;", "copy.Item1", 1)]
    [InlineData("var values = ((query, 1), 2); var copy = values; copy.Item1.Item1.SortingParameters = SortingParameters.None;", "values.Item1.Item1", 0)]
    public async Task Analyze_WhenCopyingAStructQuery_RespectsValueSemantics(string update, string result, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public record struct StructQuery(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
                : IQuery<Result<PaginationResult<int>>>;
            public class Mapper
            {
                public PageQuery Map(StructQuery query)
                {
                    {{update}}
                    return new PageQuery({{result}}.PaginationParameters, {{result}}.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Wrappers retain the struct member values at the instant of capture")]
    [InlineData("Task.FromResult(query)", "await pending")]
    [InlineData("ValueTask.FromResult(query)", "await pending")]
    [InlineData("new ValueTask<StructQuery>(query)", "await pending")]
    [InlineData("Result.Success(query)", "pending.Value")]
    [InlineData("Task.FromResult(Result.Success(query))", "(await pending).Value")]
    [InlineData("(object)query", "(StructQuery)pending")]
    public async Task Analyze_WhenWrappingAStructQuery_DoesNotAliasTheSource(string capture, string unwrap)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public record struct StructQuery(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
                : IQuery<Result<PaginationResult<int>>>;
            public class Mapper
            {
                public async Task<PageQuery> Map(StructQuery query)
                {
                    var pending = {{capture}};
                    query.SortingParameters = SortingParameters.None;
                    var copy = {{unwrap}};
                    return new PageQuery(copy.PaginationParameters, copy.SortingParameters);
                }
            }
            """);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Runtime task wrappers preserve the identity of a mutable query")]
    [InlineData("await Task.FromResult(query)", 1)]
    [InlineData("((query, 1), 2).Item1.Item1", 1)]
    [InlineData("await ValueTask.FromResult(query)", 1)]
    [InlineData("await new ValueTask<Mutable>(query)", 1)]
    [InlineData("await Task.FromResult(query).ConfigureAwait(false)", 1)]
    [InlineData("await ValueTask.FromResult(query).AsTask()", 1)]
    [InlineData("Task.FromResult(query).Result", 1)]
    [InlineData("await FromResult()", 0)]
    [InlineData("await new ValueTask<Mutable>()", 0)]
    public async Task Analyze_WhenUnwrappingAQuery_TracksAliasedWrites(string expression, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public abstract class Mapper
            {
                public abstract Task<Mutable> FromResult();

                public async Task<PageQuery> Map(Mutable query)
                {
                    var request = {{expression}};
                    request.SortingParameters = SortingParameters.None;
                    return new PageQuery(query.PaginationParameters, query.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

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

    [Theory(DisplayName = "Merged tuples preserve known values and reject any alternative replacement")]
    [InlineData("second.SortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenCombiningTupleAlternatives_MergesEachSlot(string alternative, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Mapper(bool flag)
            {
                public PageQuery Map(Mutable first, Mutable second)
                {
                    var values = (first, first.SortingParameters);
                    if (flag) values = (second, {{alternative}});
                    return new PageQuery(values.Item1.PaginationParameters, values.Item2);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A tuple preserves the identity of the restored query even when another element changes")]
    [InlineData("", "values.Item1", 0)]
    [InlineData("values.Item2 = 42;", "values.Item1", 0)]
    [InlineData("var copy = values;", "copy.Item1", 0)]
    [InlineData("var other = (test ? first : second, 0);", "other.Item1", 1)]
    [InlineData("values.Item1.SortingParameters = SortingParameters.None;", "values.Item1", 1)]
    [InlineData("", "first", 1)]
    public async Task Analyze_WhenRestoringATupleMember_RemembersTheSelectedReceiver(string statement, string target, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Mapper(bool flag, bool test)
            {
                public PageQuery Map(Mutable first, Mutable second)
                {
                    var saved = first.SortingParameters;
                    first.SortingParameters = SortingParameters.None;
                    var values = (flag ? first : second, 0);
                    values.Item1.SortingParameters = saved;
                    {{statement}}
                    return new PageQuery(first.PaginationParameters, {{target}}.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Restoring a conditional receiver only proves that receiver valid")]
    [InlineData("first", "", 1)]
    [InlineData("request", "", 0)]
    [InlineData("request", "first.SortingParameters = SortingParameters.None;", 1)]
    [InlineData("request", "if (flag) request.SortingParameters = SortingParameters.None;", 1)]
    public async Task Analyze_WhenTheReceiverMayAliasSeveralQueries_RestoresOnlyTheKnownTarget(string result, string update, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Mapper(bool flag)
            {
                public PageQuery Map(Mutable first, Mutable second)
                {
                    var saved = first.SortingParameters;
                    first.SortingParameters = SortingParameters.None;
                    var request = flag ? first : second;
                    request.SortingParameters = saved;
                    {{update}}
                    return new PageQuery(first.PaginationParameters, {{result}}.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
