namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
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
}
