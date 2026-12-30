namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Ref locals read and update the referenced storage")]
    [InlineData("ref var sort = ref sortingParameters; sort = SortingParameters.None;", "sortingParameters", 1)]
    [InlineData("ref var sort = ref sortingParameters; sortingParameters = SortingParameters.None;", "sort", 1)]
    [InlineData("ref var sort = ref sortingParameters; ref var next = ref sort; next = SortingParameters.None;", "sortingParameters", 1)]
    [InlineData("ref var sort = ref sortingParameters; sort = sort.WithDefault(SortingParameters.None);", "sort", 0)]
    [InlineData("var copy = sortingParameters; ref var sort = ref copy; sort = SortingParameters.None;", "copy", 1)]
    [InlineData("var copy = sortingParameters; ref var sort = ref copy; sort = ref sortingParameters; sort = SortingParameters.None;", "copy", 0)]
    [InlineData("var values = new[] { SortingParameters.None }; ref var sort = ref values[0];", "sort", 1)]
    [InlineData("ref var sort = ref sortingParameters; var values = new[] { SortingParameters.None }; sort = ref values[0];", "sortingParameters", 0)]
    [InlineData("scoped Holder holder = default; holder.Sort = ref sortingParameters;", "sortingParameters", 0)]
    public async Task Analyze_WhenRefLocalsAreUpdated_TracksStorage(string statement, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public ref struct Holder
            {
                public ref SortingParameters Sort;
            }
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Conditional ref assignment only restores the selected location")]
    [InlineData("sort = saved;", "sortingParameters", 1)]
    [InlineData("sort = saved;", "sort", 0)]
    [InlineData("sort = saved; other = SortingParameters.None;", "sort", 1)]
    [InlineData("sort = SortingParameters.None;", "other", 1)]
    public async Task Analyze_WhenRefCanHaveMultipleTargets_PreservesPossibleReplacements(string change, string result, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(bool flag)
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    var other = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    ref var sort = ref sortingParameters;
                    if (flag)
                    {
                        sort = ref other;
                    }
                    {{change}}
                    return new PageQuery(paginationParameters, {{result}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Ref returns preserve their original storage, including chained calls")]
    [InlineData("ref var alias = ref Alias(ref sortingParameters); alias = SortingParameters.None;", 1)]
    [InlineData("Alias(ref sortingParameters) = SortingParameters.None;", 1)]
    [InlineData("var values = new[] { sortingParameters }; First(values) = SortingParameters.None;", 0)]
    [InlineData("var copy = Alias(ref sortingParameters); copy = SortingParameters.None;", 0)]
    [InlineData("var saved = sortingParameters; ref var alias = ref Alias(ref sortingParameters); alias = SortingParameters.None; alias = saved;", 0)]
    [InlineData("ref var alias = ref Alias(ref Alias(ref sortingParameters)); alias = SortingParameters.None;", 1)]
    [InlineData("var values = new[] { sortingParameters }; ref var alias = ref Alias(ref values[0]); alias = SortingParameters.None; sortingParameters = values[0];", 1)]
    [InlineData("static ref SortingParameters Nested(ref SortingParameters value) => ref Alias(ref value); ref var alias = ref Nested(ref sortingParameters); alias = SortingParameters.None;", 1)]
    public async Task Analyze_WhenWritingThroughARefReturn_UpdatesTheOriginalSlot(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private static ref SortingParameters First(SortingParameters[] values) => ref values[0];
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    static ref SortingParameters Alias(ref SortingParameters value) => ref value;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Rebinding a ref parameter to its own storage preserves its value and terminates")]
    [InlineData("sortingParameters = ref alias;", 0)]
    [InlineData("sortingParameters = ref sortingParameters;", 0)]
    [InlineData("sortingParameters = ref alias; alias = SortingParameters.None;", 1)]
    [InlineData("sortingParameters = SortingParameters.None; ref var other = ref alias; sortingParameters = ref other;", 1)]
    [InlineData("sortingParameters = ref alias; sortingParameters = SortingParameters.None;", 1)]
    public async Task Analyze_WhenRebindingARefParameter_ReadsUnderlyingStorage(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, ref SortingParameters sortingParameters)
                {
                    ref var alias = ref sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).Order().ShouldBe(Enumerable.Repeat(Forwarding, count).Prepend(MethodSorting));
    }

    [Theory(DisplayName = "A ref readonly return preserves the underlying storage")]
    [InlineData("ref readonly var alias = ref Alias(values); values[0] = SortingParameters.None;", 1)]
    [InlineData("var alias = Alias(values); values[0] = SortingParameters.None;", 0)]
    [InlineData("values[0] = SortingParameters.None; ref readonly var alias = ref Alias(values); values[0] = sortingParameters;", 0)]
    public async Task Analyze_WhenReadingAReadonlyReturn_ObservesLaterChanges(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    static ref readonly SortingParameters Alias(SortingParameters[] values) => ref values[0];
                    var values = new[] { sortingParameters };
                    {{statement}}
                    return new PageQuery(paginationParameters, alias);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "References to unknown array storage cannot establish incoming provenance")]
    [InlineData("alias = SortingParameters.None;", 1)]
    [InlineData("alias = sortingParameters;", 0)]
    [InlineData("", 1)]
    [InlineData("alias = sortingParameters; alias = SortingParameters.None;", 1)]
    public async Task Analyze_WhenBindingExternalArrayElements_DistinguishesUntrackedStorage(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, SortingParameters[] values)
                {
                    ref var alias = ref values[0];
                    {{statement}}
                    return new PageQuery(paginationParameters, alias);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
