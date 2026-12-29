namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Each control-flow path reaching the page call must preserve the request")]
    [InlineData("if (flag) sort = SortingParameters.None; else sort = sortingParameters;", 1)]
    [InlineData("if (flag) sort = sortingParameters; else sort = SortingParameters.None;", 1)]
    [InlineData("if (flag) { sort = SortingParameters.None; return null!; }", 0)]
    [InlineData("while (flag) { sort = SortingParameters.None; flag = false; }", 1)]
    [InlineData("if (flag) sort = sort.WithDefault(SortingParameters.None);", 0)]
    [InlineData("sort = flag ? sort : sortingParameters;", 0)]
    public async Task Analyze_WhenBranchesJoin_UsesOnlyReachingInputs(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(bool flag)
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var sort = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Record copies retain each unchanged member separately")]
    [InlineData("query with { }", 0)]
    [InlineData("query with { Filter = 1 }", 0)]
    [InlineData("query with { SortingParameters = SortingParameters.None }", 1)]
    [InlineData("query with { PaginationParameters = new(1, 20) }", 1)]
    [InlineData("query with { SortingParameters = query.SortingParameters.WithDefault(SortingParameters.None) }", 0)]
    [InlineData("flag ? query : query with { Filter = 1 }", 0)]
    [InlineData("flag ? query with { SortingParameters = SortingParameters.None } : query", 1)]
    [InlineData("other with { }", 2)]
    public async Task Analyze_WhenCopyingAQuery_SeparatesTheCloneFromItsSource(string expression, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public record Filtered(PaginationParameters PaginationParameters, SortingParameters SortingParameters, int Filter)
                : IQuery<Result<PaginationResult<int>>>;
            public class Mapper(Filtered other, bool flag)
            {
                public PageQuery Map(Filtered query)
                {
                    var request = {{expression}};
                    _ = new PageQuery(query.PaginationParameters, query.SortingParameters);
                    return new PageQuery(request.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Fact(DisplayName = "Both omitted optional page inputs belong to the same invocation")]
    public async Task Analyze_WhenBothArgumentsAreOmitted_ReportsEachReplacement()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public class Mapper
            {
                private static PageQuery Optional(PaginationParameters paginationParameters = default!, SortingParameters sortingParameters = default!)
                    => new(paginationParameters, sortingParameters);
                public static PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => Optional();
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding, Forwarding]);
    }

    [Fact(DisplayName = "Lambda and local function parameters belong to their own control-flow graphs")]
    public async Task Analyze_WhenTheMapperIsNested_UsesItsOwnInputs()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public class Mapper
            {
                public static readonly Func<PageQuery, PageQuery> Field = query => new PageQuery(query.PaginationParameters, query.SortingParameters);
                public void Register()
                {
                    Func<PageQuery, PageQuery> create = query => new PageQuery(query.PaginationParameters, SortingParameters.None);
                    PageQuery Local(PageQuery query) => new(query.PaginationParameters, SortingParameters.None);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding, Forwarding]);
    }
}
