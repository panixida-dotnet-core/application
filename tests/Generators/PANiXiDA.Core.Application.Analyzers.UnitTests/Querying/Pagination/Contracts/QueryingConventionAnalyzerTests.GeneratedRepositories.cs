using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string ManualRepositoryDocument = "ManualRepository.cs";
    private const string GeneratedRepositoryDocument = "Repository.g.cs";

    [Fact(DisplayName = "The read repository rule checks generated and partial methods once")]
    public async Task Analyze_ReadRepositoryPagination_ChecksGeneratedAndPartialMethods()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(InfrastructureProject);
        var document = workspace.AddDocument(project, ManualRepositoryDocument, RepositoryUsings + """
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
        var project = workspace.AddProject(ApplicationProject);
        var document = workspace.AddDocument(project, IncompleteDocument, RepositoryUsings + """
            public interface IIncompleteRepository : IReadRepository<Guid>
            {
                Task<MissingResult> Find(PaginationParameters paginationParameters, SortingParameters sortingParameters);
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, new QueryingConventionAnalyzer());

        diagnostics.ShouldBeEmpty();
    }

    private sealed class RepositoryPaginationGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output => output.AddSource(GeneratedRepositoryDocument, RepositoryUsings + """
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
