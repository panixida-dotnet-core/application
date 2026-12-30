namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string ApplicationAssembly = "PANiXiDA.Core.Application";
    private const string ApplicationProject = "Example.Application";
    private const string InfrastructureProject = "Example.Infrastructure";
    private const string PresentationProject = "Example.Presentation";
    private const string IncompleteDocument = "Incomplete.cs";

    private const string PaginationUsings = QueryingUsings + """
        using System.Threading;
        using System.Threading.Tasks;
        using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
        using PANiXiDA.Core.Application.Querying;

        """;

    private const string RepositoryUsings = QueryingUsings + """
        using System.Threading;
        using System.Threading.Tasks;
        using PANiXiDA.Core.Application.Persistence;
        using PANiXiDA.Core.Application.Querying;

        """;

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
