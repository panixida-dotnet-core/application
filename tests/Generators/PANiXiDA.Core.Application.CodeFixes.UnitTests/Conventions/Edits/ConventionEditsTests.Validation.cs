using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.Host.Mef;

using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;
using PANiXiDA.Core.Application.Tests.Shared;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ConventionEditsTests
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
}
