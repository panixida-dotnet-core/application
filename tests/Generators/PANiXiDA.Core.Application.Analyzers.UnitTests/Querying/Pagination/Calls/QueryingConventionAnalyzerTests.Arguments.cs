namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Ref and out arguments in analyzed functions refer to the caller's storage")]
    [InlineData("Trace(__arglist(sortingParameters));", "sortingParameters", 0)]
    [InlineData("Restore(out sortingParameters);", "sortingParameters", 0)]
    [InlineData("Restore(out var copy);", "copy", 0)]
    [InlineData("Restore(out _);", "sortingParameters", 0)]
    [InlineData("void Drop(out SortingParameters value) => value = SortingParameters.None; Drop(out sortingParameters);", "sortingParameters", 1)]
    [InlineData("void Keep(ref SortingParameters value) => value = value.WithDefault(SortingParameters.None); Keep(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("sortingParameters = SortingParameters.None; void Set(ref SortingParameters value) => value = saved; Set(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("void Copy(ref SortingParameters value) => Restore(out value); Copy(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("ref var alias = ref sortingParameters; Reset(ref alias);", "sortingParameters", 1)]
    [InlineData("var pair = (paginationParameters, sortingParameters); Reset(ref pair.Item2);", "pair.Item2", 1)]
    [InlineData("var pair = (paginationParameters, sortingParameters); void Keep(ref SortingParameters value) => value = value.WithDefault(SortingParameters.None); Keep(ref pair.Item2);", "pair.Item2", 0)]
    [InlineData("Change callback = Reset; callback(ref sortingParameters);", "sortingParameters", 1)]
    [InlineData("Change callback = (ref SortingParameters value) => value = saved; callback(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("Change callback = External; callback(ref sortingParameters);", "sortingParameters", 1)]
    [InlineData("var other = new Other(out sortingParameters);", "sortingParameters", 1)]
    public async Task Analyze_WhenCallingByReference_PropagatesInputWrites(string statement, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                delegate void Change(ref SortingParameters value);
                static void Trace(__arglist) { }
                static void External(ref SortingParameters value) => value = SortingParameters.None;
                class Other
                {
                    public Other(out SortingParameters value) => value = SortingParameters.None;
                }
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    void Restore(out SortingParameters value) => value = saved;
                    void Reset(ref SortingParameters value) => value = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Constructor outputs take effect after all inputs have been evaluated")]
    [InlineData("return new OutputQuery(out sortingParameters, paginationParameters, sortingParameters);", 0)]
    [InlineData("return new OutputQuery(out sortingParameters, paginationParameters, SortingParameters.None);", 1)]
    [InlineData("_ = new OutputQuery(out sortingParameters, paginationParameters, sortingParameters); return new OutputQuery(out _, paginationParameters, sortingParameters);", 1)]
    [InlineData("var copy = new OutputQuery(out sortingParameters, paginationParameters, sortingParameters); return new OutputQuery(out _, copy.PaginationParameters, copy.SortingParameters);", 0)]
    public async Task Analyze_WhenConstructorArgumentsAlias_AppliesOutputWritesAfterEvaluation(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class OutputQuery : IQuery<Result<PaginationResult<int>>>
            {
                public PaginationParameters PaginationParameters { get; }
                public SortingParameters SortingParameters { get; }
                public OutputQuery(out SortingParameters effective, PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    PaginationParameters = paginationParameters;
                    SortingParameters = sortingParameters;
                    effective = SortingParameters.None;
                }
            }
            public class Mapper
            {
                public OutputQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Local value arguments snapshot the inputs before later arguments write to them")]
    [InlineData("sortingParameters, sortingParameters = SortingParameters.None", 0)]
    [InlineData("sortingParameters = SortingParameters.None, saved", 1)]
    [InlineData("ignored: sortingParameters = SortingParameters.None, value: sortingParameters", 1)]
    [InlineData("value: sortingParameters, ignored: sortingParameters = SortingParameters.None", 0)]
    public async Task Analyze_WhenEvaluatingArguments_RespectsEvaluationOrder(string arguments, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    SortingParameters Keep(SortingParameters value, SortingParameters ignored) => value;
                    var sort = Keep({{arguments}});
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
