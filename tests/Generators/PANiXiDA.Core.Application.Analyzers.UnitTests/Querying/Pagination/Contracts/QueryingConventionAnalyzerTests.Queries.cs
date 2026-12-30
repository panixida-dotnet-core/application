namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "A positional query preserves the incoming paging members individually")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 2)]
    public async Task Analyze_WhenConstructingARequest_TracksItsMembers(string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var request = new PageQuery(SortingParameters: {{sort}}, PaginationParameters: paginationParameters);
                    return new PageQuery(request.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Each query factory result has its own mutable paging members")]
    [InlineData("Create(query.PaginationParameters, query.SortingParameters)", "", 0)]
    [InlineData("Create(query.PaginationParameters, query.SortingParameters)", "request.SortingParameters = SortingParameters.None;", 1)]
    [InlineData("await CreateAsync(query.PaginationParameters, query.SortingParameters)", "request.PaginationParameters = new(1, 3);", 1)]
    [InlineData("await Task.FromResult(query)", "", 0)]
    [InlineData("new Mutable { PaginationParameters = query.PaginationParameters, SortingParameters = query.SortingParameters }", "", 0)]
    public async Task Analyze_WhenUsingAFactory_TracksUpdatesOnItsResult(string expression, string update, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public abstract class Mapper
            {
                public abstract Mutable Create(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                public abstract Task<Mutable> CreateAsync(PaginationParameters paginationParameters, SortingParameters sortingParameters);

                public async Task<PageQuery> Map(Mutable query)
                {
                    var request = {{expression}};
                    {{update}}
                    return new PageQuery(request.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Interface-constrained paging sources include inherited properties")]
    [InlineData("IPagedQuery", "query.SortingParameters", 0)]
    [InlineData("IPagedQuery", "SortingParameters.None", 1)]
    [InlineData("IDerivedQuery", "query.SortingParameters", 0)]
    [InlineData("IDerivedQuery", "SortingParameters.None", 1)]
    public async Task Analyze_WhenQueryHasInterfaceConstraints_TracksPagingProperties(string contract, string sorting, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public interface IPagedQuery : IQuery<Result<PaginationResult<int>>>
            {
                PaginationParameters PaginationParameters { get; }
                SortingParameters SortingParameters { get; }
            }
            public interface IDerivedQuery : IPagedQuery;
            public class Mapper
            {
                public PageQuery Map<T>(T query) where T : {{contract}}
                    => new(query.PaginationParameters, {{sorting}});
            }
            """);

        diagnostics.Count(item => item.Id == Forwarding).ShouldBe(count);
    }

    [Fact(DisplayName = "Repeated constraints through two type parameters preserve query inputs")]
    public async Task Analyze_WhenConstraintsShareAContract_TraversesEachConstraintOnce()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public interface IPaged : IQuery<Result<PaginationResult<int>>>
            {
                PaginationParameters PaginationParameters { get; }
                SortingParameters SortingParameters { get; }
            }
            public class Mapper
            {
                public void Unrelated<T, TLeft, TRight>(T value)
                    where T : TLeft, TRight
                    where TLeft : IDisposable
                    where TRight : IDisposable
                {
                    _ = new PageQuery(new PaginationParameters(1, 5), SortingParameters.None);
                }

                public PageQuery Map<T, TLeft, TRight>(T query)
                    where T : TLeft, TRight
                    where TLeft : IPaged
                    where TRight : IPaged
                    => new(query.PaginationParameters, SortingParameters.None);
            }
            """);

        diagnostics.Count(item => item.Id == Forwarding).ShouldBe(1);
    }
}
