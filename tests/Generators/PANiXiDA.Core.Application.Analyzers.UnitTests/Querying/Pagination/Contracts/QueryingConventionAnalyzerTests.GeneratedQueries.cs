using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Querying;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string GeneratedQueriesDocument = "GeneratedQueries.g.cs";

    [Fact(DisplayName = "Incomplete query and handler contracts are left to compiler diagnostics")]
    public async Task Analyze_UnresolvedPaginationContracts_DoNotReportSecondaryDiagnostics()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(ApplicationProject);
        var document = workspace.AddDocument(project, IncompleteDocument, PaginationUsings + """
            public sealed record Incomplete(PaginationParameters PaginationParameters, SortingParameters SortingParameters)
                : IQuery<Result<MissingPage>>;

            public sealed class MissingResultHandler : IQueryHandler<Incomplete, Result<MissingPage>>
            {
                public Task<Result<MissingPage>> HandleAsync(Incomplete query, CancellationToken token) => throw new NotImplementedException();
            }

            public sealed class MissingQueryHandler : IQueryHandler<MissingQuery, Result<PaginationResult<int>>>
            {
                public Task<Result<PaginationResult<int>>> HandleAsync(MissingQuery query, CancellationToken token) => throw new NotImplementedException();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, new QueryingConventionAnalyzer());

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Generated queries and handlers are checked in the compilation that receives them")]
    public async Task Analyze_GeneratedPagination_ReportsBothContractDiagnostics()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(InfrastructureProject);
        var compilation = (await project.GetCompilationAsync(ApplicationWorkspace.CancellationToken))!;
        var driver = CSharpGeneratorDriver.Create([new PaginationProbeGenerator().AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)project.ParseOptions!);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var generatorDiagnostics, ApplicationWorkspace.CancellationToken);
        var diagnostics = await generated.WithAnalyzers([new QueryingConventionAnalyzer()], project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(ApplicationWorkspace.CancellationToken);

        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);
        diagnostics.Select(item => item.Id).Order().ShouldBe([QueryPagination, HandlerPagination]);
        diagnostics.ShouldAllBe(item => item.Location.SourceTree!.FilePath.EndsWith(GeneratedQueriesDocument, StringComparison.Ordinal));
    }

    private sealed class PaginationProbeGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output => output.AddSource(GeneratedQueriesDocument, PaginationUsings + """
                public sealed class GeneratedQuery : IQuery<Result<PaginationResult<int>>>;
                public sealed class GeneratedHandler : IQueryHandler<GeneratedQuery, Result<PaginationResult<int>>>
                {
                    public Task<Result<PaginationResult<int>>> HandleAsync(GeneratedQuery query, CancellationToken token) => throw new NotImplementedException();
                }
                """));
        }
    }
}
