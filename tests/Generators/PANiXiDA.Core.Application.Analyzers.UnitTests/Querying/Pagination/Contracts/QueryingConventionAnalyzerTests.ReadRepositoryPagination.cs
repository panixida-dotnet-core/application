using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Fact(DisplayName = "Read repository pagination matches emitted method scope in both directions")]
    public async Task Analyze_ReadRepositoryPagination_MatchesReflectionForRepositoryDeclarations()
    {
        string[] reflected = [];
        var diagnostics = await AnalyzeAsync("#nullable enable\n" + RepositoryUsings + """
            public sealed record Envelope(PaginationResult<int> Page) : IReadModel;

            public interface IItemRepository : IReadRepository<Guid>
            {
                PaginationResult<int> MissingParameters();
                Task<ValueTask<Result<PaginationResult<int>>>> MissingWrappedParameters();
                Task<ValueTask<Result<PaginationResult<int>>>> Paired(PaginationParameters? paginationParameters, SortingParameters sortingParameters);
                Result<int> MissingResult(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                ValueTask<PaginationResult<int>>? NullableWrapper(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                Result<Envelope> UnsupportedEnvelope(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                PaginationResult<int> ByReferenceParameter(in PaginationParameters paginationParameters);
                ref readonly PaginationResult<int> ByReferenceResult(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                PaginationResult<int> Page { get; }
                [SpecialName] PaginationResult<int> Special();
                [CompilerGenerated] PaginationResult<int> CompilerGeneratedMethod();
                private PaginationResult<int> PrivateDefault() => throw new NotSupportedException();
                static PaginationResult<int> StaticPage() => throw new NotSupportedException();
            }

            public interface IExplicitContract
            {
                PaginationResult<int> ExplicitPage();
            }

            public interface IDefaultRepository : IReadRepository<Guid>, IExplicitContract
            {
                PaginationResult<int> IExplicitContract.ExplicitPage() => throw new NotSupportedException();
            }

            public interface IReabstractRepository : IReadRepository<Guid>, IExplicitContract
            {
                abstract PaginationResult<int> IExplicitContract.ExplicitPage();
            }

            public class Implementation : IReadRepository<Guid>, IExplicitContract
            {
                public Task<bool> ExistsByIdAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(false);
                public Task<bool> AnyAsync(CancellationToken cancellationToken) => Task.FromResult(false);
                public Task<PaginationResult<int>> ImplementationPage() => throw new NotSupportedException();
                PaginationResult<int> IExplicitContract.ExplicitPage() => throw new NotSupportedException();
                protected PaginationResult<int> ProtectedPage() => throw new NotSupportedException();
                internal PaginationResult<int> InternalPage() => throw new NotSupportedException();
            }

            public sealed class Derived : Implementation;

            [CompilerGenerated]
            public interface ICompilerGeneratedRepository : IReadRepository<Guid>
            {
                PaginationResult<int> CompilerGeneratedType();
            }

            public sealed class Mapper
            {
                public PaginationResult<int> Map() => throw new NotSupportedException();
            }
            """, projectName: InfrastructureProject, assertCompilation: compilation => reflected = ReflectUnpairedReadRepositories(compilation));

        diagnostics.ShouldAllBe(item => item.Id == ReadRepositoryPagination);
        var names = diagnostics.Select(item => item.Location.SourceTree!.GetRoot(ApplicationWorkspace.CancellationToken)
            .FindToken(item.Location.SourceSpan.Start).ValueText).Order(StringComparer.Ordinal);
        names.ShouldBe(reflected);
        reflected.ShouldBe(["ByReferenceParameter", "ByReferenceResult", "ExplicitPage", "ExplicitPage", "ExplicitPage",
            "ImplementationPage", "MissingParameters", "MissingResult", "MissingWrappedParameters", "NullableWrapper", "UnsupportedEnvelope"]);
    }

    [Fact(DisplayName = "Read repository pagination resolves the actual repository, parameter and page types")]
    public async Task Analyze_ReadRepositoryPagination_IgnoresLookalikeSymbols()
    {
        var diagnostics = await AnalyzeAsync(RepositoryUsings + """
            namespace Other
            {
                public sealed class PaginationParameters;
                public sealed class PaginationResult<T>;
                public sealed class Task<T>;
                public interface IReadRepository<T>;
                public interface IFakeRepository : IReadRepository<Guid>
                {
                    PANiXiDA.Core.Application.Querying.Pagination.PaginationResult<int> NotARepository();
                }
            }

            public interface IRealRepository : IReadRepository<Guid>
            {
                PaginationResult<int> FakeParameter(Other.PaginationParameters paginationParameters);
                Other.PaginationResult<int> FakeResult(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                Other.Task<PaginationResult<int>> FakeWrapper(PaginationParameters paginationParameters, SortingParameters sortingParameters);
            }

            namespace System.Threading.Tasks
            {
                public sealed class Task<T>;
                public readonly struct ValueTask<T>;
            }

            namespace PANiXiDA.Core.ResultPattern
            {
                public sealed class Result<T>;
            }

            public interface IShadowedWrapperRepository : IReadRepository<Guid>
            {
                Task<PaginationResult<int>> FakePlatformTask(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                ValueTask<PaginationResult<int>> FakePlatformValueTask(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                Result<PaginationResult<int>> FakeResultPattern(PaginationParameters paginationParameters, SortingParameters sortingParameters);
            }
            """);

        diagnostics.ShouldAllBe(item => item.Id == ReadRepositoryPagination);
        diagnostics.Select(item => item.Location.SourceTree!.GetRoot(ApplicationWorkspace.CancellationToken)
            .FindToken(item.Location.SourceSpan.Start).ValueText).Order(StringComparer.Ordinal).ShouldBe(
                ["FakeParameter", "FakePlatformTask", "FakePlatformValueTask", "FakeResult", "FakeResultPattern", "FakeWrapper"]);
    }
}
