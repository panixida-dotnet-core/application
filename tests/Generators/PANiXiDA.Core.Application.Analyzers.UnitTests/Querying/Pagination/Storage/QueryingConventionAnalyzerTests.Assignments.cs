namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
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

    [Theory(DisplayName = "Record copies retain each unchanged member separately")]
    [InlineData("query with { }", 0)]
    [InlineData("query with { Filter = 1 }", 0)]
    [InlineData("query with { SortingParameters = SortingParameters.None }", 1)]
    [InlineData("query with { PaginationParameters = new(1, 20) }", 1)]
    [InlineData("query with { SortingParameters = query.SortingParameters.WithDefault(SortingParameters.None) }", 0)]
    [InlineData("flag ? query : query with { Filter = 1 }", 0)]
    [InlineData("flag ? query with { SortingParameters = SortingParameters.None } : query", 1)]
    [InlineData("other with { }", 2)]
    [InlineData("(query with { SortingParameters = SortingParameters.None }) with { SortingParameters = query.SortingParameters }", 0)]
    [InlineData("(query with { SortingParameters = SortingParameters.None }) with { Filter = 2 }", 1)]
    [InlineData("other with { SortingParameters = query.SortingParameters }", 1)]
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

    [Theory(DisplayName = "Unmodified copies of the paging values preserve the input")]
    [InlineData("paginationParameters with { }", "sortingParameters with { }", 0)]
    [InlineData("paginationParameters with { PageNumber = 1, PageSize = 2 }", "sortingParameters with { Fields = [] }", 2)]
    public async Task Analyze_WhenCloningPageInputs_RejectsReplacedMembers(string page, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public static PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => new({{page}}, {{sort}});
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Asynchronous factories pair and forward pagination and sorting")]
    [InlineData("Task<PageQuery>")]
    [InlineData("ValueTask<PageQuery>")]
    [InlineData("Task<Result<PageQuery>>")]
    public async Task Analyze_WhenAFactoryWrapsItsQuery_ChecksTheUnwrappedResult(string type)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public abstract class Mapper
            {
                public abstract {{type}} Missing(PaginationParameters paginationParameters);
                public abstract {{type}} Create(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                public {{type}} Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => Create(paginationParameters, sortingParameters);
                public {{type}} Lost(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => Create(paginationParameters, SortingParameters.None);
            }
            """);

        diagnostics.Count(item => item.Id == MethodSorting).ShouldBe(1);
        diagnostics.Count(item => item.Id == Forwarding).ShouldBe(1);
    }

    [Theory(DisplayName = "Awaited transformations preserve only their incoming inputs")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenAwaitingPageInputs_ChecksAwaitedValues(string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var page = await Task.FromResult(paginationParameters);
                    return new PageQuery(page, await Task.FromResult({{sort}}));
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
