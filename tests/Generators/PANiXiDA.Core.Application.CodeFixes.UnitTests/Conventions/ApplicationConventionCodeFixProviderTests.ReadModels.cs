using Microsoft.CodeAnalysis.CodeFixes;

using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Fact(DisplayName = "Read model namespace fixes leave misplaced partial declarations for a manual file move")]
    public async Task FixAll_UpdatesSafeReadModelNamespaces_When_PartialModelsNeedManualMoves()
    {
        const string layoutId = "PAPPLICATION010";
        const string modelNamespace = "Example.Application.Things.Read.Get";
        const string modelPart = $"namespace {modelNamespace}; public sealed partial record PartialReadModel;";
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Things/Read/Get/PartialReadModel.cs", $$"""
            using PANiXiDA.Core.Application.Querying;
            namespace {{modelNamespace}};
            public sealed partial record PartialReadModel : IReadModel;
            """);
        var misplaced = workspace.AddDocument(project, "Things/Read/Other/PartialReadModel.cs", modelPart);
        var standalone = workspace.AddDocument(project, "Things/Read/Get/StandaloneReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application.Legacy;
            public sealed record StandaloneReadModel : IReadModel;
            """);
        misplaced = workspace.Current.GetDocument(misplaced.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(standalone.Project);
        var provider = new ApplicationConventionCodeFixProvider();
        var partialDiagnostic = diagnostics.Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == misplaced.FilePath);
        var safeDiagnostic = diagnostics.Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == standalone.FilePath);

        var partialActions = await ApplicationWorkspace.ActionsAsync(misplaced, partialDiagnostic, provider);
        var safeActions = await ApplicationWorkspace.ActionsAsync(standalone, safeDiagnostic, provider);
        var context = new FixAllContext(standalone, provider, FixAllScope.Project, safeActions.ShouldHaveSingleItem().EquivalenceKey,
            [layoutId], new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);
        var fixAll = await provider.GetFixAllProvider().GetFixAsync(context);
        fixAll.ShouldNotBeNull();
        var updated = await ApplicationWorkspace.ApplyAsync(fixAll);

        partialActions.ShouldBeEmpty();
        (await ApplicationWorkspace.TextAsync(updated, misplaced)).ShouldBe(modelPart);
        (await ApplicationWorkspace.TextAsync(updated, standalone)).ShouldContain($"namespace {modelNamespace};");
        var remaining = (await ApplicationWorkspace.DiagnosticsAsync(updated.GetProject(project.Id)!)).ShouldHaveSingleItem();
        remaining.Id.ShouldBe(layoutId);
        remaining.Location.SourceTree!.FilePath.ShouldBe(misplaced.FilePath);
    }
}
