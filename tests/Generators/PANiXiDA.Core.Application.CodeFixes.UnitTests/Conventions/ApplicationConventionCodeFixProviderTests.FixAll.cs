using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Fact(DisplayName = "Fix All ignores read-only source generator documents and edits normal source")]
    public async Task FixAll_WhenTheGeneratorEmitsAnInvalidValidator_ExcludesItsSyntaxTree()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ManualValidator.cs", """
            using FluentValidation;
            internal sealed class ManualValidator : AbstractValidator<int>;
            """);
        var withGenerator = document.Project.AddAnalyzerReference(new ValidatorGeneratorReference());
        document = withGenerator.GetDocument(document.Id)!;
        var generated = (await withGenerator.GetSourceGeneratedDocumentsAsync(ApplicationWorkspace.CancellationToken)).ShouldHaveSingleItem();
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(withGenerator);
        var generatedDiagnostic = diagnostics.Single(item => item.GetMessage().Contains("GeneratedValidator", StringComparison.Ordinal) && item.Id == "PAPPLICATION018");
        var provider = new ApplicationConventionCodeFixProvider();
        var context = new FixAllContext(document, provider, FixAllScope.Solution, null, provider.FixableDiagnosticIds,
            new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var generatedRoot = await generated.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var declaration = generatedRoot!.DescendantNodes().OfType<RecordDeclarationSyntax>().ShouldHaveSingleItem();
        var recordProvider = new RecordKeywordCodeFixProvider();
        var recordRule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(rule => rule.Id == "PAPPLICATION017");
        var recordDiagnostic = Diagnostic.Create(recordRule, declaration.ClassOrStructKeyword.GetLocation(), "GeneratedFilter");

        var actions = await ApplicationWorkspace.ActionsAsync(generated, generatedDiagnostic, provider);
        var recordActions = await ApplicationWorkspace.ActionsAsync(generated, recordDiagnostic, recordProvider);
        var fixAll = await provider.GetFixAllProvider().GetFixAsync(context);

        actions.ShouldBeEmpty();
        recordActions.ShouldBeEmpty();
        fixAll.ShouldNotBeNull();
        var solution = await ApplicationWorkspace.ApplyAsync(fixAll);
        (await ApplicationWorkspace.TextAsync(solution, document)).ShouldContain("public sealed class ManualValidator");
        (await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!)).ShouldAllBe(item => item.Properties.ContainsKey("GeneratedCode"));
    }

    [Theory(DisplayName = "Fix All skips unsupported equivalence keys and diagnostics requiring manual changes")]
    [InlineData(null)]
    [InlineData("DifferentAction")]
    public async Task FixAll_WhenNoSafeEditExists_OffersNoAction(string? equivalenceKey)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "SampleFilter.cs", "public class SampleFilter;");
        var provider = new ApplicationConventionCodeFixProvider();
        provider.FixableDiagnosticIds.ShouldContain("PAPPLICATION005");
        var context = new FixAllContext(document, provider, FixAllScope.Document, equivalenceKey,
            provider.FixableDiagnosticIds, new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);

        action.ShouldBeNull();
    }

    [Theory(DisplayName = "Fix All respects the document and project boundaries for selected diagnostics")]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    public async Task FixAll_UpdatesOnlySelectedProjectsAndDocuments_When_ScopeIsNarrowerThanSolution(FixAllScope scope)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var otherProject = workspace.AddProject("Other.Application");
        var firstDocument = AddRepositoryConsumer(workspace, project, "Example");
        var secondDocument = workspace.AddDocument(project, "Second.cs", """
            using Example.Application.Example.Abstractions;
            namespace Example.Application;
            public sealed class Second(IExampleReadRepository repo)
            {
                public object Repository { get; } = repo;
            }
            """);
        var otherDocument = AddRepositoryConsumer(workspace, otherProject, "Other");
        firstDocument = workspace.Current.GetDocument(firstDocument.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var firstDiagnostic = (await ApplicationWorkspace.DiagnosticsAsync(firstDocument.Project))
            .Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == firstDocument.FilePath);
        var single = (await ApplicationWorkspace.ActionsAsync(firstDocument, firstDiagnostic, provider)).ShouldHaveSingleItem();
        var context = new FixAllContext(firstDocument, provider, scope, single.EquivalenceKey,
            ["PAPPLICATION015"], new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        action.ShouldNotBeNull();
        var updated = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(updated, firstDocument)).ShouldContain("= exampleReadRepository;");
        var expected = scope == FixAllScope.Project ? "= exampleReadRepository;" : "= repo;";
        (await ApplicationWorkspace.TextAsync(updated, secondDocument)).ShouldContain(expected);
        (await ApplicationWorkspace.TextAsync(updated, otherDocument)).ShouldContain("= repo;");
    }

    [Fact(DisplayName = "Generated validator diagnostics are fixed in their generator")]
    public async Task Fix_LeavesGeneratedValidatorSourceUntouched_When_ItViolatesVisibilityAndSealing()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "HiddenValidator.g.cs", """
            using FluentValidation;
            namespace Example.Application;
            internal class HiddenValidator : AbstractValidator<int>;
            """);
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);
        var provider = new ApplicationConventionCodeFixProvider();

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION001", "PAPPLICATION018"]);
        foreach (var diagnostic in diagnostics)
        {
            (await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider)).ShouldBeEmpty();
        }
    }

    private static Document AddRepositoryConsumer(ApplicationWorkspace workspace, Project project, string prefix)
    {
        workspace.AddDocument(project, $"{prefix}/Abstractions/I{prefix}ReadRepository.cs", $$"""
            using PANiXiDA.Core.Application.Persistence;
            namespace {{prefix}}.Application.{{prefix}}.Abstractions;
            public interface I{{prefix}}ReadRepository : IReadRepository<System.Guid>;
            """);
        return workspace.AddDocument(project, "Consumer.cs", $$"""
            using {{prefix}}.Application.{{prefix}}.Abstractions;
            namespace {{prefix}}.Application;
            public sealed class Consumer(I{{prefix}}ReadRepository repo)
            {
                public object? Repo { get; } = repo;
            }
            """);
    }

    private sealed class ValidatorGeneratorReference : AnalyzerReference
    {
        private static readonly ImmutableArray<ISourceGenerator> Generators = [new ValidatorGenerator().AsSourceGenerator()];

        public override string? FullPath => null;

        public override object Id => typeof(ValidatorGenerator);

        public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzersForAllLanguages() => [];

        public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(string language) => [];

        public override ImmutableArray<ISourceGenerator> GetGeneratorsForAllLanguages() => Generators;

        public override ImmutableArray<ISourceGenerator> GetGenerators(string language) => Generators;
    }

    private sealed class ValidatorGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(static output => output.AddSource("GeneratedValidator.g.cs", """
                using FluentValidation;
                internal class GeneratedValidator : AbstractValidator<int>;
                public sealed record class GeneratedFilter;
                """));
        }
    }
}
