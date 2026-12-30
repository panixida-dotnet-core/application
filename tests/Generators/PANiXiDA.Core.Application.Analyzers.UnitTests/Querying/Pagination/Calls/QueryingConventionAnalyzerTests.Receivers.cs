namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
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

    [Theory(DisplayName = "Paging helpers consume the current member of the incoming query")]
    [InlineData("", "GetSorting(query)", 0)]
    [InlineData("", "query.GetSorting()", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "GetSorting(query)", 1)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "query.GetSorting()", 1)]
    [InlineData("query.PaginationParameters = new(2, 10);", "GetSorting(query)", 1)]
    public async Task Analyze_WhenAHelperConsumesAQuery_TracksIndividualMembers(string update, string sorting, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public sealed class Request : Mutable
            {
                public SortingParameters GetSorting() => SortingParameters;
            }
            public class Mapper
            {
                static SortingParameters GetSorting(Mutable request) => request.SortingParameters;
                static PaginationParameters GetPagination(Mutable request) => request.PaginationParameters;

                public PageQuery Map(Request query)
                {
                    {{update}}
                    return new PageQuery(GetPagination(query), {{sorting}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A method group retains its receiver and observes later writes to that receiver")]
    [InlineData("", "sort()", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "sort()", 1)]
    [InlineData("query = new Request();", "sort()", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None; query = new Request();", "sort()", 1)]
    [InlineData("", "copy().SortingParameters", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "copy().SortingParameters", 1)]
    public async Task Analyze_WhenBindingAMethodGroup_PreservesTheReceiver(string update, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public sealed class Request : Mutable
            {
                public SortingParameters GetSorting() => SortingParameters;
                public Request Copy() => (Request)MemberwiseClone();
            }
            public class Mapper
            {
                public PageQuery Map(Request query)
                {
                    var page = query.PaginationParameters;
                    Func<SortingParameters> sort = query.GetSorting;
                    Func<Request> copy = query.Copy;
                    {{update}}
                    return new PageQuery(page, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Struct method groups capture a boxed copy of the receiver")]
    [InlineData("", "query.SortingParameters = SortingParameters.None;", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "query.SortingParameters = original;", 1)]
    public async Task Analyze_WhenBindingAStructMethod_CopiesTheReceiver(string before, string after, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public struct Request : IQuery<Result<PaginationResult<int>>>
            {
                public PaginationParameters PaginationParameters { get; set; }
                public SortingParameters SortingParameters { get; set; }
                public SortingParameters Read() => SortingParameters;
            }
            public class Mapper
            {
                public PageQuery Map(Request query)
                {
                    var original = query.SortingParameters;
                    {{before}}
                    Func<SortingParameters> read = query.Read;
                    {{after}}
                    return new PageQuery(query.PaginationParameters, read());
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
