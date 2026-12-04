using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Theory(DisplayName = "A code fix ignores diagnostic spans that do not point at an editable declaration")]
    [InlineData("namespace", false)]
    [InlineData("ItemFilter", true)]
    public async Task Fix_WhenTheDiagnosticNoLongerIdentifiesADeclaration_OffersNoAction(string token, bool outsideFile)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        const string source = "namespace Example.Application; public record ItemFilter;";
        var document = workspace.AddDocument(project, "ItemFilter.cs", source);
        var tree = await document.GetSyntaxTreeAsync(ApplicationWorkspace.CancellationToken);
        var descriptor = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(rule => rule.Id == "PAPPLICATION005");
        var position = outsideFile ? source.Length + 1 : source.IndexOf(token, StringComparison.Ordinal);
        var diagnostic = Diagnostic.Create(descriptor, Location.Create(tree!, new TextSpan(position, token.Length)), "Filter", "ItemFilter");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        actions.ShouldBeEmpty();
    }

    [Fact(DisplayName = "A modifier fix skips diagnostics for an older source snapshot")]
    public async Task Fix_WhenDiagnosticIsStale_DoesNotEditTheReplacementDeclaration()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Filter.cs", "public record FirstFilter;");
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var edited = document.WithText(SourceText.From("public record OtherFilter;"));
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(edited, diagnostic, provider);

        actions.ShouldBeEmpty();
    }

    [Fact(DisplayName = "A safe modifier fix can run while an unrelated source file contains compiler errors")]
    public async Task Fix_WhenAnotherDocumentHasTheSameErrors_AppliesTheLocalEdit()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var filter = workspace.AddDocument(project, "ItemFilter.cs", "public record ItemFilter;");
        var unrelated = workspace.AddDocument(project, "Incomplete.cs", "public sealed class Incomplete { public Unknown Value; }");
        filter = workspace.Current.GetDocument(filter.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(filter.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(filter, diagnostic, provider)).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(solution, filter)).ShouldBe("public sealed record ItemFilter;");
        (await ApplicationWorkspace.TextAsync(solution, unrelated)).ShouldBe("public sealed class Incomplete { public Unknown Value; }");
    }

    [Fact(DisplayName = "Renames and visibility changes stay manual when the compiler or target symbol conflicts")]
    public async Task Fix_LeavesDiagnosticsUnchanged_When_PublicationOrRenameWouldIntroduceConflicts()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var validator = workspace.AddDocument(project, "FirstValidator.cs", """
            using FluentValidation;
            namespace Example.Application;
            internal abstract class HiddenBase : AbstractValidator<int>;
            internal sealed class FirstValidator : HiddenBase;
            """);
        var first = workspace.AddDocument(project, "NameReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public sealed record NameReadModel : IReadModel;
            public sealed record Name : IReadModel;
            """);
        var fileLocal = workspace.AddDocument(project, "PrivateReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            file sealed record Private : IReadModel;
            """);
        var provider = new ApplicationConventionCodeFixProvider();
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(fileLocal.Project);

        foreach (var document in new[] { validator, first, fileLocal })
        {
            var diagnostic = diagnostics.Single(candidate => candidate.Location.SourceTree!.FilePath == document.FilePath
                && candidate.Id is "PAPPLICATION001" or "PAPPLICATION003");
            (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(document.Id)!, diagnostic, provider)).ShouldBeEmpty();
        }
    }
}
