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

    [Theory(DisplayName = "Closures inherit the enclosing state at lambda creation and local function calls")]
    [InlineData("var sort = query.SortingParameters;", 0)]
    [InlineData("var sort = query.SortingParameters; sort = SortingParameters.None;", 2)]
    [InlineData("var sort = SortingParameters.None;", 2)]
    public async Task Analyze_WhenAFunctionCapturesAnAlias_UsesTheEnclosingState(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Handler(IProducts products)
            {
                public Task<PaginationResult<int>> Handle(PageQuery query)
                {
                    var request = query;
                    {{statement}}
                    Task<PaginationResult<int>> Local() => products.Read(request.PaginationParameters, sort);
                    Func<Task<PaginationResult<int>>> callback = Local;
                    _ = Local();
                    return Task.Run(() => products.Read(request.PaginationParameters, sort));
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A stored delegate reads captured variables at invocation")]
    [InlineData("sortingParameters = SortingParameters.None; return create();", 1)]
    [InlineData("var callback = create; sortingParameters = SortingParameters.None; return callback();", 1)]
    [InlineData("var saved = sortingParameters; sortingParameters = SortingParameters.None; sortingParameters = saved; return create();", 0)]
    [InlineData("var result = create(); sortingParameters = SortingParameters.None; return result;", 0)]
    [InlineData("_ = create(); sortingParameters = SortingParameters.None; return create();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; return Invoke(create);", 1)]
    [InlineData("return create();", 0)]
    public async Task Analyze_WhenInvokingAStoredDelegate_UsesReachableValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public static PageQuery Invoke(Func<PageQuery> callback) => callback();
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    Func<PageQuery> create = () => new PageQuery(paginationParameters, sortingParameters);
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Returning a delegate exposes the captured values at the return site")]
    [InlineData("return create;", 0)]
    [InlineData("sortingParameters = SortingParameters.None; return create;", 1)]
    [InlineData("var copy = create; sortingParameters = SortingParameters.None; return copy;", 1)]
    [InlineData("var saved = sortingParameters; sortingParameters = SortingParameters.None; sortingParameters = saved; return create;", 0)]
    public async Task Analyze_WhenReturningADelegate_TracksCapturedValues(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public Func<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    Func<PageQuery> create = () => new PageQuery(paginationParameters, sortingParameters);
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Closures must forward outer query inputs unless the function is static")]
    [InlineData("query.SortingParameters", 0)]
    [InlineData("SortingParameters.None", 2)]
    public async Task Analyze_WhenAFunctionCapturesAQuery_TracksTheOuterInputs(string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Handler(IProducts products)
            {
                public Task<PaginationResult<int>> Handle(PageQuery query)
                {
                    static PageQuery Cached() => new(new PaginationParameters(1, 10), SortingParameters.None);
                    Task<PaginationResult<int>> Local() => products.Read(query.PaginationParameters, {{sort}});
                    return Task.Run(() => products.Read(query.PaginationParameters, {{sort}}));
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
