using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.Querying;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    private const string ApplicationFileName = ApplicationAssembly + ".dll";
    private const string DefaultDocument = "Sample.cs";
    private const string DiagnosticCategory = "PApplication";
    private const string ParameterName = "PAPPLICATION019";
    private const string PropertyName = "PAPPLICATION020";
    private const string MethodSorting = "PAPPLICATION021";
    private const string QuerySorting = "PAPPLICATION022";
    private const string QueryPagination = "PAPPLICATION029";
    private const string HandlerPagination = "PAPPLICATION030";
    private const string ReadRepositoryPagination = "PAPPLICATION031";
    private const string Forwarding = "PAPPLICATION032";

    private const string QueryingUsings = """
        using System;
        using System.Runtime.CompilerServices;
        using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
        using PANiXiDA.Core.Application.Querying.Pagination;
        using PANiXiDA.Core.Application.Querying.Sorting;
        using PANiXiDA.Core.ResultPattern;

        """;

    [Fact(DisplayName = "Querying rules are enabled Application warnings")]
    public void SupportedDiagnostics_WhenAnalyzerIsLoaded_ExposeQueryingWarnings()
    {
        var analyzer = new QueryingConventionAnalyzer();

        var rules = analyzer.SupportedDiagnostics;

        rules.Select(rule => rule.Id).ShouldBe(
            [ParameterName, PropertyName, MethodSorting, QuerySorting, QueryPagination, HandlerPagination, ReadRepositoryPagination, Forwarding]);
        rules.ShouldAllBe(rule => rule.Category == DiagnosticCategory && rule.DefaultSeverity == DiagnosticSeverity.Warning && rule.IsEnabledByDefault);
    }

    [Fact(DisplayName = "Unrelated assemblies without a Core Application reference are skipped")]
    public async Task Analyze_WhenCoreApplicationIsNotReferenced_DoesNotMatchUnrelatedParameterTypes()
    {
        var diagnostics = await AnalyzeAsync("""
            public sealed class PaginationParameters;
            public sealed class Consumer
            {
                public void Map(PaginationParameters page) { }
            }
            """, includePackage: false);

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "A source type with the package type's metadata name is distinct from the contract")]
    public async Task Analyze_WhenSourceShadowsTheCoreApplicationType_UsesTheReferencedType()
    {
        var diagnostics = await AnalyzeAsync("""
            namespace PANiXiDA.Core.Application.Querying.Pagination
            {
                public sealed class PaginationParameters;
                public sealed class Consumer
                {
                    public void Map(PaginationParameters page) { }
                }
            }
            """);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "MSBuild test project flags exclude test declarations")]
    [InlineData("IsTestProject", "true", true)]
    [InlineData("IsTestingPlatformApplication", "TRUE", true)]
    [InlineData("IsTestProject", "false", false)]
    [InlineData("IsTestingPlatformApplication", "false", false)]
    public async Task Analyze_WhenBuildMarksATestProject_UsesTheCompilerVisibleValue(string property, string value, bool isTest)
    {
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            internal static class TestFixture
            {
                private static PaginationResult<int> Map(PaginationParameters page) => throw new NotSupportedException();
            }
            """, config: $"build_property.{property} = {value}");

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(isTest ? [] : [ParameterName, MethodSorting]);
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, string projectName = ApplicationProject,
        bool includePackage = true, string? config = null, string sourcePath = DefaultDocument, Action<Compilation>? assertCompilation = null)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(projectName);
        var document = workspace.AddDocument(project, sourcePath, source);
        project = document.Project;
        if (!includePackage)
        {
            project = project.WithMetadataReferences(project.MetadataReferences
                .Where(reference => Path.GetFileName(reference.Display) != ApplicationFileName));
        }

        if (config is not null)
        {
            const string configName = "Test.GeneratedMSBuildEditorConfig.editorconfig";
            project = project.AddAnalyzerConfigDocument(configName, SourceText.From("is_global = true\n" + config),
                filePath: Path.Combine(Path.GetTempPath(), projectName, configName)).Project;
        }

        var cancellationToken = ApplicationWorkspace.CancellationToken;
        var compilation = (await project.GetCompilationAsync(cancellationToken))!;
        compilation.GetDiagnostics(cancellationToken).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        assertCompilation?.Invoke(compilation);
        return await compilation.WithAnalyzers([new QueryingConventionAnalyzer()], project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(cancellationToken);
    }
}
