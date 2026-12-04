using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.CodeFixes.Conventions.Edits;
using PANiXiDA.Core.Application.CodeFixes.Conventions;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ConventionEditsTests
{
    [Fact(DisplayName = "A namespace move is skipped when its declaration can no longer be bound")]
    public async Task RepairMovedReferences_WhenTrackedDeclarationIsAbsent_RejectsTheMove()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Item.cs", "namespace Example.Application.Items; public class Item;");
        var references = new NamespaceReferenceEdits(document.Project.Solution, new Dictionary<DocumentId, SyntaxAnnotation>());

        var updated = await ConventionEdits.RepairMovedReferencesAsync(references, document, new SyntaxAnnotation(),
            "Example.Application.Items", ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Fact(DisplayName = "A namespace move is skipped when Roslyn leaves a cross-project linked file unchanged")]
    public async Task Apply_WhenRoslynDoesNotMoveTheNamespace_OffersNoEdit()
    {
        using var workspace = new ApplicationWorkspace();
        var first = workspace.AddProject("Example.Application");
        var second = workspace.AddProject("Linked.Application");
        const string code = "namespace Example.Application.Legacy; public interface IItem;";
        var original = workspace.AddDocument(first, "Items/Abstractions/IItem.cs", code);
        var linked = workspace.Current.GetProject(second.Id)!.AddDocument("IItem.cs", code, filePath: original.FilePath);
        var solution = linked.Project.Solution
            .WithProjectFilePath(first.Id, Path.Combine(Path.GetTempPath(), "Example.Application.csproj"))
            .WithProjectFilePath(second.Id, Path.Combine(Path.GetTempPath(), "Linked.Application.csproj"));
        var document = solution.GetDocument(original.Id)!;
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var node = root!.DescendantNodes().OfType<InterfaceDeclarationSyntax>().ShouldHaveSingleItem();
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == "PAPPLICATION012");
        var properties = ImmutableDictionary<string, string?>.Empty.Add("ExpectedNamespace", "Example.Application.Items.Abstractions");
        ConventionEdit.TryCreate(Diagnostic.Create(rule, node.GetLocation(), properties, "IItem"), out var edit).ShouldBeTrue();

        var updated = await ConventionEdits.ApplyAsync(document, node, edit, ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Theory(DisplayName = "Tracked namespace edits recheck file and type boundaries before moving declarations")]
    [InlineData("namespace Example.Application; public interface IItem;", "Other.Items.Abstractions")]
    [InlineData("namespace Example.Application; public interface IItem;", "Example.Application.bad-name")]
    [InlineData("namespace Example.Application; public class Outer { public interface IItem; }", "Example.Application.Items.Abstractions")]
    [InlineData("namespace Example.Application { namespace Legacy { public interface IItem; } }", "Example.Application.Items.Abstractions")]
    [InlineData("namespace Example.Application; public interface IItem;", "Example.Application")]
    public async Task Apply_WhenNamespaceEditIsNoLongerValid_LeavesTheDeclarationInPlace(string source, string destination)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Items/Abstractions/IItem.cs", source);
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var node = root!.DescendantNodes().OfType<InterfaceDeclarationSyntax>().ShouldHaveSingleItem();
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == "PAPPLICATION012");
        var properties = ImmutableDictionary<string, string?>.Empty.Add("ExpectedNamespace", destination);
        ConventionEdit.TryCreate(Diagnostic.Create(rule, node.GetLocation(), properties, "IItem"), out var edit).ShouldBeTrue();

        var updated = await ConventionEdits.ApplyAsync(document, node, edit, ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }
}
