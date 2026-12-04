using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.CodeFixes.Conventions;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ConventionEditsTests
{
    [Fact(DisplayName = "Fix All skips an edit after its tracked declaration was removed")]
    public async Task ApplyEdits_WhenTrackedDeclarationDisappears_SkipsTheEdit()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Item.cs", "public class Replacement;");
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == "PAPPLICATION002");
        ConventionEdit.TryCreate(Diagnostic.Create(rule, Location.None, "Item"), out var edit).ShouldBeTrue();
        var tracked = new ApplicationConventionCodeFixProvider.TrackedEdit(document.Id, new SyntaxAnnotation(), edit);

        var updated = await ApplicationConventionCodeFixProvider.ApplyEditsAsync(document.Project.Solution, [tracked],
            ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Fact(DisplayName = "A marker fix leaves an unsealed base record with descendants unchanged")]
    public async Task Apply_WhenTheRecordHasDerivedTypes_DoesNotAddTheMarker()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemReadModel.cs", """
            public record ItemReadModel;
            public sealed record Derived : ItemReadModel;
            """);
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var node = root!.DescendantNodes().OfType<RecordDeclarationSyntax>().Single(record => record.Identifier.ValueText == "ItemReadModel");
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == "PAPPLICATION004");
        ConventionEdit.TryCreate(Diagnostic.Create(rule, node.GetLocation(), "ItemReadModel"), out var edit).ShouldBeTrue();

        var updated = await ConventionEdits.ApplyAsync(document, node, edit, ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Fact(DisplayName = "An outstanding marker fix requires the marker to remain referenced")]
    public async Task Apply_WhenTheMarkerReferenceDisappears_RejectsTheEdit()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemReadModel.cs", "public sealed record ItemReadModel;");
        var references = document.Project.MetadataReferences
            .Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll");
        document = document.Project.WithMetadataReferences(references).GetDocument(document.Id)!;
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var node = root!.DescendantNodes().OfType<RecordDeclarationSyntax>().ShouldHaveSingleItem();
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == "PAPPLICATION004");
        ConventionEdit.TryCreate(Diagnostic.Create(rule, node.GetLocation(), "ItemReadModel"), out var edit).ShouldBeTrue();

        var updated = await ConventionEdits.ApplyAsync(document, node, edit, ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Theory(DisplayName = "Tracked modifier edits revalidate the declaration against the updated snapshot")]
    [InlineData("PAPPLICATION002", "public sealed class ItemHandler;", "type")]
    [InlineData("PAPPLICATION001", "public class ItemValidator;", "type")]
    [InlineData("PAPPLICATION001", "internal /**/ sealed class ItemValidator;", "type")]
    [InlineData("PAPPLICATION002", "public enum Item { One }", "type")]
    [InlineData("PAPPLICATION002", "namespace Example.Application; public class ItemHandler;", "namespace")]
    [InlineData("PAPPLICATION002", "public class ItemHandler;", "root")]
    [InlineData("PAPPLICATION004", "public sealed record ItemReadModel : PANiXiDA.Core.Application.Querying.IReadModel;", "type")]
    public async Task Apply_WhenTrackedDeclarationNoLongerNeedsAModifier_LeavesTheSolutionUnchanged(string id, string source, string nodeKind)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Item.cs", source);
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var node = nodeKind switch
        {
            "namespace" => root!.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().ShouldHaveSingleItem(),
            "type" => root!.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().ShouldHaveSingleItem(),
            _ => root!
        };
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == id);
        ConventionEdit.TryCreate(Diagnostic.Create(rule, node.GetLocation(), "Item"), out var edit).ShouldBeTrue();

        var updated = await ConventionEdits.ApplyAsync(document, node, edit, ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }
}
