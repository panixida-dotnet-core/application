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

    [Theory(DisplayName = "Pattern variables retain query identity and individual paging members")]
    [InlineData("query", "{ SortingParameters: var sort }", "query.PaginationParameters, sort", 0)]
    [InlineData("query", "{ SortingParameters: var sort }", "query.PaginationParameters, SortingParameters.None", 1)]
    [InlineData("query", "{ PaginationParameters: var page, SortingParameters: var sort }", "page, sort", 0)]
    [InlineData("query", "PageQuery(var page, var sort)", "page, sort", 0)]
    [InlineData("query", "PageQuery(var page, var sort)", "page, SortingParameters.None", 1)]
    [InlineData("other", "PageQuery(var page, var sort)", "page, sort", 2)]
    [InlineData("(query.PaginationParameters, query.SortingParameters)", "(var page, var sort)", "page, sort", 0)]
    [InlineData("query", "not null and { SortingParameters: var sort }", "query.PaginationParameters, sort", 0)]
    [InlineData("query", "{ PaginationParameters: var page } and { SortingParameters: var sort }", "page, sort", 0)]
    [InlineData("other", "not null and { SortingParameters: var sort }", "query.PaginationParameters, sort", 1)]
    [InlineData("query", "{ Field: var index, SortingParameters: var sort }", "query.PaginationParameters, sort", 0)]
    [InlineData("query", "not null", "query.PaginationParameters, query.SortingParameters", 0)]
    [InlineData("query", "{ } request", "request.PaginationParameters, request.SortingParameters", 0)]
    [InlineData("other", "{ SortingParameters: var sort }", "query.PaginationParameters, sort", 1)]
    public async Task Analyze_WhenPatternsBindInputs_FollowsTheMatchedMember(string input, string pattern, string values, int count)
    {
        var source = PageSource.Replace(": IQuery<Result<PaginationResult<int>>>;", ": IQuery<Result<PaginationResult<int>>> { public int Field; }");
        var diagnostics = await AnalyzeAsync(source + $$"""
            public class Mapper(PageQuery other)
            {
                public PageQuery Map(PageQuery query)
                {
                    if ({{input}} is {{pattern}})
                    {
                        return new PageQuery({{values}});
                    }

                    return query;
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Fact(DisplayName = "A guard with a negated pattern exposes the matched value on the continuation")]
    public async Task Analyze_WhenANegatedPatternGuardsTheMapper_TracksTheBoundInput()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public class Mapper
            {
                public PageQuery Map(PageQuery query)
                {
                    if (query is not { SortingParameters: var sort })
                    {
                        throw new InvalidOperationException();
                    }

                    return new PageQuery(query.PaginationParameters, sort);
                }
            }
            """);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Struct pattern bindings copy the query independently")]
    [InlineData("{ } copy", "query", 0)]
    [InlineData("{ } copy", "copy", 1)]
    [InlineData("StructQuery copy", "query", 0)]
    [InlineData("StructQuery copy", "copy", 1)]
    public async Task Analyze_WhenPatternsCopyStructs_TracksIndependentValues(string pattern, string result, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public record struct StructQuery(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
                : IQuery<Result<PaginationResult<int>>>;
            public class Mapper
            {
                public PageQuery Map(StructQuery query)
                {
                    if (query is {{pattern}})
                    {
                        copy.SortingParameters = SortingParameters.None;
                        return new PageQuery({{result}}.PaginationParameters, {{result}}.SortingParameters);
                    }
                    throw new InvalidOperationException();
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Record deconstruction follows the corresponding query members")]
    [InlineData("query", 0)]
    [InlineData("query with { SortingParameters = SortingParameters.None }", 1)]
    [InlineData("query with { PaginationParameters = new(2, 5) }", 1)]
    [InlineData("other", 2)]
    public async Task Analyze_WhenDeconstructingARecord_TracksItsIndividualMembers(string source, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(PageQuery other)
            {
                public PageQuery Map(PageQuery query)
                {
                    var (page, sort) = {{source}};
                    return new PageQuery(page, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "An instance factory takes the receiver's current paging values")]
    [InlineData("", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", 1)]
    public async Task Analyze_WhenUsingAnInstanceFactory_TracksTheReceiver(string update, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mutable : IQuery<Result<PaginationResult<int>>>
            {
                public PaginationParameters PaginationParameters { get; set; } = new(1, 10);
                public SortingParameters SortingParameters { get; set; } = SortingParameters.None;
                public Mutable Copy() => (Mutable)MemberwiseClone();
            }
            public class Mapper
            {
                public PageQuery Map(Mutable query)
                {
                    {{update}}
                    var copy = query.Copy();
                    return new PageQuery(copy.PaginationParameters, copy.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Extended property patterns follow the receiver of each selected member")]
    [InlineData("SortingParameters: var sort", 0)]
    [InlineData("Other.SortingParameters: var sort", 1)]
    [InlineData("Other: { SortingParameters: var sort }", 1)]
    public async Task Analyze_WhenAPatternReadsANestedQuery_ResolvesEachReceiver(string pattern, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Request : Mutable
            {
                public Mutable Other { get; } = new Mutable();
            }
            public class Mapper
            {
                public PageQuery Map(Request query)
                {
                    if (query is { {{pattern}} }) return new PageQuery(query.PaginationParameters, sort);
                    return null!;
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

    [Theory(DisplayName = "Assignments spanning flow captures update their original target")]
    [InlineData("sortingParameters = new { Key = sortingParameters }.Key;", 0)]
    [InlineData("sortingParameters = new { First = sortingParameters, Key = SortingParameters.None }.Key;", 1)]
    [InlineData("var copy = sortingParameters; copy = new { Key = SortingParameters.None }.Key; sortingParameters = copy;", 1)]
    [InlineData("var copy = SortingParameters.None; copy = new { First = 0, Key = sortingParameters }.Key; sortingParameters = copy;", 0)]
    [InlineData("sortingParameters = flag ? sortingParameters : SortingParameters.None;", 1)]
    [InlineData("sortingParameters = flag ? SortingParameters.None : sortingParameters;", 1)]
    [InlineData("sortingParameters = flag ? sortingParameters : sortingParameters;", 0)]
    public async Task Analyze_WhenCapturingAssignmentTargets_PreservesTheLocation(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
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
