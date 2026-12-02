using System.Collections.Immutable;
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Host;
using Microsoft.CodeAnalysis.Host.Mef;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Tests.Shared;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed class ConventionEditsTests
{
    [Fact(DisplayName = "Compiler validation tolerates projects without compiler services")]
    public async Task IsValid_WhenAnAffectedProjectHasNoCompilation_ValidatesTheAvailableProjects()
    {
        using var workspace = new AdhocWorkspace(MefHostServices.Create(
            MefHostServices.DefaultAssemblies.Add(typeof(TextProjectLanguageService).Assembly)));
        var application = workspace.AddProject("Example.Application", LanguageNames.CSharp);
        var textProject = workspace.AddProject("Example.Text", TextProjectLanguageService.LanguageName);
        var reference = textProject.AddProjectReference(new ProjectReference(application.Id));
        var source = reference.Solution.GetProject(application.Id)!.AddDocument("Item.cs", "public sealed class Item;");
        var text = source.Project.Solution.GetProject(textProject.Id)!.AddDocument("readme", "Item");
        var original = text.Project.Solution;
        var updated = original.WithDocumentText(source.Id, SourceText.From("public sealed class Other;"))
            .WithDocumentText(text.Id, SourceText.From("Other"));

        var valid = await ConventionEdits.IsValidAsync(original, updated, ApplicationWorkspace.CancellationToken);

        reference.SupportsCompilation.ShouldBeFalse();
        valid.ShouldBeTrue();
    }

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

    [Fact(DisplayName = "Repository migration skips a declaration that is no longer tracked")]
    public async Task RenameRepositoryParameters_WhenDeclarationIsMissing_RejectsTheEdit()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Repository.cs", "public interface IRepository;");

        var updated = await ConventionEdits.RenameRepositoryParametersAsync(document, new SyntaxAnnotation(),
            "repository", ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Theory(DisplayName = "Repository migration rejects missing parameter anchors and conflicting names")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenameParameters_WhenPreconditionsFail_RejectsTheEdit(bool trackParameter)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Consumer.cs", """
            public class Consumer(object oldRepository, object repository)
            {
                public object Old { get; } = oldRepository;
                public object Current { get; } = repository;
            }
            """);
        var annotation = new SyntaxAnnotation();
        if (trackParameter)
        {
            var root = (await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken))!;
            var parameter = root.DescendantNodes().OfType<ParameterSyntax>().Single(node => node.Identifier.ValueText == "oldRepository");
            document = document.WithSyntaxRoot(root.ReplaceNode(parameter, parameter.WithAdditionalAnnotations(annotation)));
        }

        var updated = await ConventionEdits.RenameParametersAsync(document.Project.Solution, [(document.Id, annotation)],
            "repository", ApplicationWorkspace.CancellationToken);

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

    [Theory(DisplayName = "A type rename requires a type declaration with a valid name and matching file")]
    [InlineData("namespace Example.Application; public class Item;", "Expected", "Expected.cs", true)]
    [InlineData("namespace Example.Application; public class Item;", "bad-name", "bad-name.cs", false)]
    [InlineData("namespace Example.Application; public class Item;", "Expected", "Different.cs", false)]
    public async Task Apply_WhenRenameTargetIsInvalid_RejectsTheEdit(string source, string name, string file, bool isNamespace)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, file, source);
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var node = isNamespace
            ? (SyntaxNode)root!.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().ShouldHaveSingleItem()
            : root!.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().ShouldHaveSingleItem();
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == "PAPPLICATION003");
        var properties = ImmutableDictionary<string, string?>.Empty.Add("ExpectedName", name);
        ConventionEdit.TryCreate(Diagnostic.Create(rule, node.GetLocation(), properties, "Item", "Command"), out var edit).ShouldBeTrue();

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

    [Fact(DisplayName = "Compiler validation rejects an unchanged solution and annotations reporting a rename conflict")]
    public async Task IsValid_WhenThereIsNoEditOrRenameIsConflicted_RejectsTheAction()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Item.cs", "public sealed class Item;");
        var text = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        var changed = document.WithText(SourceText.From(text.ToString() + "public sealed class Other;"));
        var changedRoot = await changed.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var annotated = changed.WithSyntaxRoot(changedRoot!.WithAdditionalAnnotations(ConflictAnnotation.Create("Rename conflict")));
        var original = document.Project.Solution;

        (await ConventionEdits.IsValidAsync(original, original, ApplicationWorkspace.CancellationToken)).ShouldBeFalse();
        (await ConventionEdits.IsValidAsync(original, annotated.Project.Solution, ApplicationWorkspace.CancellationToken)).ShouldBeFalse();
    }

    [Theory(DisplayName = "Compiler validation rejects extra occurrences of a pre-existing error")]
    [InlineData("public Missing Second;", false)]
    [InlineData("public string? Second;", true)]
    public async Task IsValid_WhenAPreExistingCompilerErrorIsRepeated_CountsItsOccurrences(string ending, bool isValid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        const string first = "public class Item { public Missing First; ";
        var document = workspace.AddDocument(project, "Item.cs", first + "}");
        var updated = document.WithText(SourceText.From(first + ending + " }"));

        var actual = await ConventionEdits.IsValidAsync(document.Project.Solution, updated.Project.Solution,
            ApplicationWorkspace.CancellationToken);

        actual.ShouldBe(isValid);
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


[ExportLanguageService(typeof(TextProjectLanguageService), LanguageName), Shared]
internal sealed class TextProjectLanguageService : ILanguageService
{
    internal const string LanguageName = "Application.Tests.Text";
}
