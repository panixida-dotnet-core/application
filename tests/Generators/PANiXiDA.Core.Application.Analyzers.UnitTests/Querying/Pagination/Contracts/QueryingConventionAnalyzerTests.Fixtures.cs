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

    private const string PageSource = RepositoryUsings + """
        using System.Linq;
        using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;

        public sealed record PageQuery(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
            : IQuery<Result<PaginationResult<int>>>;

        public interface IProducts : IReadRepository<int>
        {
            Task<PaginationResult<int>> Read(PaginationParameters paginationParameters, SortingParameters sortingParameters);
        }

        """;
}
