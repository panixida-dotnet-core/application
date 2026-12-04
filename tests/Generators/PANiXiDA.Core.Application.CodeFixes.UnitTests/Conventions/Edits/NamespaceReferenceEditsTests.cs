using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.CodeFixes.Conventions.Edits;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests.Conventions.Edits;

public sealed class NamespaceReferenceEditsTests
{
    [Fact(DisplayName = "Namespace tracking leaves an unqualified outer type for Roslyn to resolve")]
    public async Task Track_WhenTheTypeQualifiesANestedType_LeavesTheOuterNameUnannotated()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var container = workspace.AddDocument(project, "Container.cs", """
            public class Container { public class Nested; }
            public class Consumer { public Container.Nested Value { get; } = new(); }
            """);
        var compilation = await container.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var symbol = compilation!.GetTypeByMetadataName("Container")!;

        var tracked = await NamespaceReferenceEdits.TrackAsync(container.Project.Solution, symbol,
            ApplicationWorkspace.CancellationToken);

        tracked.Solution.ShouldBeSameAs(container.Project.Solution);
    }

    [Theory(DisplayName = "Qualified reference repair rewrites names only when their original binding changed")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateQualifiedReferences_WhenReferencesCanBindToDifferentNamespaces_PreservesTheTarget(bool move)
    {
        using var workspace = new ApplicationWorkspace();
        var application = workspace.AddProject("Example.Application");
        var consumer = workspace.AddProject("Example.Consumer");
        workspace.AddReference(consumer, application);
        var service = workspace.AddDocument(application, "ItemService.cs", """
            namespace Example.Application.Legacy;
            public sealed class ItemService
            {
                public static ItemService Create() => new();
            }
            """);
        var caller = workspace.AddDocument(consumer, "Caller.cs", """
            using Legacy = Example.Application.Legacy;
            public static class Caller
            {
                public static Legacy.ItemService Create()
                    => global::Example.Application.Legacy.ItemService.Create();
            }
            """);
        var compilation = await workspace.Current.GetProject(application.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var type = compilation!.GetTypeByMetadataName("Example.Application.Legacy.ItemService")!;
        var current = await NamespaceReferenceEdits.TrackAsync(workspace.Current, type, ApplicationWorkspace.CancellationToken);
        var solution = current.Solution;
        var targetName = "Example.Application.Legacy.ItemService";
        if (move)
        {
            var source = await solution.GetDocument(service.Id)!.GetTextAsync(ApplicationWorkspace.CancellationToken);
            solution = solution.WithDocumentText(service.Id, SourceText.From(source.ToString()
                .Replace("namespace Example.Application.Legacy;", "namespace Example.Application.Items.Services;", StringComparison.Ordinal)));
            var legacy = solution.GetProject(application.Id)!.AddDocument("Sentinel.cs",
                "namespace Example.Application.Legacy; public sealed class Sentinel;");
            solution = legacy.Project.Solution;
            targetName = "Example.Application.Items.Services.ItemService";
        }
        var updatedCompilation = await solution.GetProject(application.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var target = updatedCompilation!.GetTypeByMetadataName(targetName)!;

        var updated = await current.UpdateQualifiedReferencesAsync(solution, target, ApplicationWorkspace.CancellationToken);

        var originalText = await ApplicationWorkspace.TextAsync(workspace.Current, caller);
        var updatedText = await ApplicationWorkspace.TextAsync(updated, caller);
        if (move)
        {
            updatedText.ShouldContain("global::" + targetName);
            updatedText.ShouldNotContain("Legacy.ItemService");
        }
        else
        {
            updatedText.ShouldBe(originalText);
        }

        var consumerCompilation = await updated.GetProject(consumer.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        consumerCompilation!.GetDiagnostics(ApplicationWorkspace.CancellationToken)
            .ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }
}
