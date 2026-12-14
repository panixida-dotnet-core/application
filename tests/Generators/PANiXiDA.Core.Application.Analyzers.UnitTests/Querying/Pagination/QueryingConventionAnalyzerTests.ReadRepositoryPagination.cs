using System.Reflection;
using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Application.Persistence;
using PANiXiDA.Core.Application.Querying.Pagination;
using PANiXiDA.Core.ResultPattern;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string RepositoryUsings = QueryingUsings + """
        using System.Threading;
        using System.Threading.Tasks;
        using PANiXiDA.Core.Application.Persistence;
        using PANiXiDA.Core.Application.Querying;

        """;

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
            """, projectName: "Example.Infrastructure", assertCompilation: compilation => reflected = ReflectUnpairedReadRepositories(compilation));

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

    [Fact(DisplayName = "The read repository rule checks generated and partial methods once")]
    public async Task Analyze_ReadRepositoryPagination_ChecksGeneratedAndPartialMethods()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Infrastructure");
        var document = workspace.AddDocument(project, "ManualRepository.cs", RepositoryUsings + """
            public sealed partial class ManualRepository : IReadRepository<Guid>
            {
                public Task<bool> ExistsByIdAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(false);
                public Task<bool> AnyAsync(CancellationToken cancellationToken) => Task.FromResult(false);
                public partial PaginationResult<int> PartialWithoutParameters();
            }
            """);
        var compilation = (await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken))!;
        var driver = CSharpGeneratorDriver.Create([new RepositoryPaginationGenerator().AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)document.Project.ParseOptions!);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var generatorDiagnostics, ApplicationWorkspace.CancellationToken);

        var diagnostics = await generated.WithAnalyzers([new QueryingConventionAnalyzer()], document.Project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(ApplicationWorkspace.CancellationToken);

        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);
        diagnostics.ShouldAllBe(item => item.Id == ReadRepositoryPagination);
        diagnostics.Select(item => item.Location.SourceTree!.GetRoot(ApplicationWorkspace.CancellationToken)
            .FindToken(item.Location.SourceSpan.Start).ValueText).Order(StringComparer.Ordinal)
            .ShouldBe(["GeneratedWithoutParameters", "PartialWithoutParameters"]);
    }

    [Fact(DisplayName = "An unresolved repository return type is left to the compiler")]
    public async Task Analyze_ReadRepositoryPagination_SkipsIncompleteResultTypes()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Incomplete.cs", RepositoryUsings + """
            public interface IIncompleteRepository : IReadRepository<Guid>
            {
                Task<MissingResult> Find(PaginationParameters paginationParameters, SortingParameters sortingParameters);
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, new QueryingConventionAnalyzer());

        diagnostics.ShouldBeEmpty();
    }

    private static string[] ReflectUnpairedReadRepositories(Compilation compilation)
    {
        using var stream = new MemoryStream();
        compilation.Emit(stream, cancellationToken: ApplicationWorkspace.CancellationToken).Success.ShouldBeTrue();
        return
        [
            .. Assembly.Load(stream.ToArray()).GetTypes()
                .Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                    && type.GetInterfaces().Append(type).Any(contract => contract.IsGenericType
                        && contract.GetGenericTypeDefinition() == typeof(IReadRepository<>)))
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                .Where(method => (method.IsPublic || method.IsPrivate && method.IsFinal) && !method.IsSpecialName
                    && !method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                .Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(PaginationParameters))
                    != IsReflectedPaginationResult(method.ReturnType))
                .Select(method => method.Name.Split('.').Last()).Order(StringComparer.Ordinal)
        ];
    }

    private static bool IsReflectedPaginationResult(Type type)
    {
        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(PaginationResult<>)
            || ((definition == typeof(Task<>) || definition == typeof(ValueTask<>) || definition == typeof(Result<>))
                && IsReflectedPaginationResult(type.GetGenericArguments()[0]));
    }

    private sealed class RepositoryPaginationGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output => output.AddSource("Repository.g.cs", RepositoryUsings + """
                public sealed partial class ManualRepository
                {
                    public partial PaginationResult<int> PartialWithoutParameters() => throw new NotSupportedException();
                }

                public interface IGeneratedRepository : IReadRepository<Guid>
                {
                    PaginationResult<int> GeneratedWithoutParameters();
                    [CompilerGenerated] PaginationResult<int> IgnoredGeneratedMethod();
                }
                """));
        }
    }
}
