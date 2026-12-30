using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Fact(DisplayName = "Architecture rules share the Application diagnostic category and numbering")]
    public void SupportedDiagnostics_WhenAnalyzerIsLoaded_ExposeApplicationWarnings()
    {
        var analyzer = new ApplicationArchitectureAnalyzer();

        var rules = analyzer.SupportedDiagnostics;

        rules.Select(rule => rule.Id).Order().ShouldBe(Enumerable.Range(1, 18).Concat(Enumerable.Range(25, 3)).Append(33)
            .Select(number => $"PAPPLICATION{number:D3}"));
        rules.ShouldAllBe(rule => rule.Category == "PApplication" && rule.DefaultSeverity == DiagnosticSeverity.Warning && rule.IsEnabledByDefault);
    }

    [Fact(DisplayName = "An Application assembly without the package contracts is left alone")]
    public async Task Analyze_WhenTheApplicationContractIsAbsent_DoesNotReportRules()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "SampleFilter.cs", "public class SampleFilter;");
        var references = document.Project.MetadataReferences
            .Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll");
        var withoutContracts = document.Project.WithMetadataReferences(references);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(withoutContracts);

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "The read model marker declaration is exempt from concrete layout rules")]
    public async Task Analyze_WhenTheProjectDeclaresTheReadModelMarker_DoesNotReportLayout()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Querying/IReadModel.cs", """
            namespace PANiXiDA.Core.Application.Querying;
            public interface IReadModel;
            """);
        var references = document.Project.MetadataReferences
            .Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll");
        var contracts = document.Project.WithMetadataReferences(references);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(contracts);

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Implicit top-level program symbols do not hide diagnostics on explicit Application types")]
    public async Task Analyze_WhenApplicationHasTopLevelStatements_OnlyReportsExplicitTypes()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Program.cs", """
            System.Console.WriteLine("Ready");
            public class ItemFilter;
            """);
        var options = ((CSharpCompilationOptions)document.Project.CompilationOptions!).WithOutputKind(OutputKind.ConsoleApplication);
        var application = document.Project.WithCompilationOptions(options);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(application)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION005");
        diagnostic.GetMessage().ShouldContain("ItemFilter");
    }

    [Fact(DisplayName = "Generated validators are checked for visibility and sealing without applying source layout rules")]
    public async Task Analyze_WhenSourceIsGenerated_OnlyChecksConcreteGeneratedConventions()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Code.g.cs", """
            using FluentValidation;
            namespace Example.Application;
            public sealed class Container
            {
                internal class HiddenValidator : AbstractValidator<string>;
                public sealed class VisibleValidator : AbstractValidator<string>;
            }
            public class GeneratedFilter;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(item => item.Id).Order().ShouldBe(["PAPPLICATION001", "PAPPLICATION018"]);
        diagnostics.ShouldAllBe(item => item.Properties.ContainsKey("GeneratedCode")
            && item.GetMessage().Contains("HiddenValidator", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Unresolved request and repository identifiers do not produce secondary diagnostics")]
    public async Task Analyze_WhenAContractContainsMissingTypes_WaitsForTheCompiler()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Incomplete.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed class IncompleteHandler : IQueryHandler<MissingQuery, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(MissingQuery query, CancellationToken token) =>
                    Task.FromResult(Result.Success<FileMetadata>(null!));
            }
            """);
        var document = workspace.AddDocument(project, "Items/Abstractions/IIncompleteReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public interface IIncompleteReadRepository : IReadRepository<MissingIdentifier>
            {
                bool Exists();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Architecture diagnostics are warnings by default in Application assemblies")]
    [InlineData("Example.Application", true)]
    [InlineData("Example.Domain", false)]
    public async Task Analyze_UsesDefaultAssemblyScope_When_NoConventionOptionsAreConfigured(string assemblyName, bool analyzes)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(assemblyName);
        var document = workspace.AddDocument(project, "BadFilter.cs", "public class BadFilter;");

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        if (analyzes)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Id.ShouldBe("PAPPLICATION005");
            diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }
}
