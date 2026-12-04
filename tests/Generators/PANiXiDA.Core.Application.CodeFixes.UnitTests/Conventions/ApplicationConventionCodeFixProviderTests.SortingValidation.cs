using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;
using PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Theory(DisplayName = "The read model marker is skipped when it would generate a colliding validator")]
    [InlineData("public sealed class Outer_ItemReadModelSortingValidator;")]
    [InlineData("public sealed record Outer_ItemReadModel : PANiXiDA.Core.Application.Querying.IReadModel;")]
    public async Task Fix_WhenAnotherTypeOwnsTheSortingValidatorName_LeavesTheReadModelUnchanged(string conflictingType)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Outer.cs", $$"""
            namespace Example.Application;
            public class Outer { public sealed record ItemReadModel(int Id); }
            {{conflictingType}}
            """);
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION004");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        actions.ShouldBeEmpty();
    }

    [Theory(DisplayName = "A read model rename preserves references to its generated sorting validator")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_WhenASortingValidatorHasBeenGenerated_OnlyRenamesUnreferencedModels(bool hasReference)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public sealed record Item(int Id) : IReadModel;
            """);
        if (hasReference)
        {
            workspace.AddDocument(project, "Consumer.cs", """
                namespace Example.Application;
                public sealed class Consumer
                {
                    public object Create() => new ItemSortingValidator();
                }
                """);
        }
        var reference = new AnalyzerFileReference(typeof(SortingValidatorGenerator).Assembly.Location, new SortingAnalyzerLoader());
        var withGenerator = workspace.Current.GetProject(project.Id)!.AddAnalyzerReference(reference);
        document = withGenerator.GetDocument(document.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION003");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        if (hasReference)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            var compilation = await updated.GetProject(project.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
            compilation!.GetTypeByMetadataName("Example.Application.ItemReadModelSortingValidator").ShouldNotBeNull();
        }
    }

    [Theory(DisplayName = "Moving a containing namespace preserves the names of generated sorting validators")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_WhenAServiceContainsANestedReadModel_RejectsSortingNameConflicts(bool hasConflict)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var service = workspace.AddDocument(project, "Items/Services/LookupService.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application.Legacy;
            public sealed class LookupService
            {
                public sealed record HitReadModel : IReadModel;
            }
            """);
        if (hasConflict)
        {
            workspace.AddDocument(project, "Existing.cs", """
                namespace Example.Application.Items.Services;
                public sealed class LookupService_HitReadModelSortingValidator;
                """);
        }
        service = workspace.Current.GetDocument(service.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(service.Project);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION010"
            && item.Properties["ExpectedNamespace"] == "Example.Application.Items.Services");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(service, diagnostic, provider);

        if (hasConflict)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, service)).ShouldContain("namespace Example.Application.Items.Services;");
        }
    }

    [Fact(DisplayName = "Read model marker generates a sorting validator while conflicts stay manual")]
    public async Task Fix_AddsMarkerOnly_When_SortingGenerationIsUnambiguous()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var good = workspace.AddDocument(project, "ItemReadModel.cs", "namespace Example.Application; public sealed record ItemReadModel(int Number);");
        var bad = workspace.AddDocument(project, "WrongReadModel.cs", "namespace Example.Application; public sealed record WrongReadModel<T>(T Number);");
        var conflict = workspace.AddDocument(project, "OtherReadModel.cs", """
            namespace Example.Application;
            public sealed record OtherReadModel(int Value, int value);
            """);
        var manual = workspace.AddDocument(project, "ClassReadModel.cs", "namespace Example.Application; public class ClassReadModel;");
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(manual.Project);
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(good.Id)!,
            diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION004" && diagnostic.Location.SourceTree!.FilePath == good.FilePath),
            provider)).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(action);
        var compilation = await solution.GetProject(project.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        CSharpGeneratorDriver.Create(new SortingValidatorGenerator()).RunGeneratorsAndUpdateCompilation(compilation!,
            out var generated, out var generatorDiagnostics, ApplicationWorkspace.CancellationToken);

        generated.GetTypeByMetadataName("Example.Application.ItemReadModelSortingValidator").ShouldNotBeNull();
        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        foreach (var document in new[] { bad, conflict, manual })
        {
            foreach (var diagnostic in diagnostics.Where(diagnostic => diagnostic.Location.SourceTree!.FilePath == document.FilePath))
            {
                (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(document.Id)!, diagnostic, provider)).ShouldBeEmpty();
            }
        }
    }

    [Theory(DisplayName = "A read model rename checks the sorting validator name before changing references")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_ChecksGeneratedSortingName_When_AReadModelIsRenamed(bool collision)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var possibleConflict = collision ? "public sealed class SampleReadModelSortingValidator;" : "";
        var document = workspace.AddDocument(project, "SampleReadModel.cs", $$"""
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public sealed record Sample : IReadModel;
            {{possibleConflict}}
            """);
        var caller = workspace.AddDocument(project, "Caller.cs", """
            namespace Example.Application;
            public static class Caller
            {
                public static Sample Create() => new();
            }
            """);
        document = workspace.Current.GetDocument(document.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project))
            .Single(item => item.Id == "PAPPLICATION003");

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, new ApplicationConventionCodeFixProvider());

        diagnostic.Id.ShouldBe("PAPPLICATION003");
        if (collision)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, caller)).ShouldContain("SampleReadModel Create()");
        }
    }

    private sealed class SortingAnalyzerLoader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => typeof(SortingValidatorGenerator).Assembly;
    }
}
