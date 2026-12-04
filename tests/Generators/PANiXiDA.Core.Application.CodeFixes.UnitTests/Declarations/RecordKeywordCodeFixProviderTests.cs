using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests.Declarations;

public sealed class RecordKeywordCodeFixProviderTests
{
    [Fact(DisplayName = "Fix All queries project diagnostics through the original context")]
    public async Task FixAll_WhenTheOriginalProjectHasNoProjectDiagnostics_ReturnsAnEmptySequence()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("First.Application");
        var provider = new RecordKeywordCodeFixProvider();
        var context = new FixAllContext(project, provider, FixAllScope.Project, null, provider.FixableDiagnosticIds,
            new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);
        var diagnostics = new RecordKeywordCodeFixProvider.ContextDiagnostics(context);

        var actual = await diagnostics.GetProjectDiagnosticsAsync(project, ApplicationWorkspace.CancellationToken);

        actual.ShouldBeEmpty();
    }

    [Fact(DisplayName = "The record keyword fix skips diagnostics from an older snapshot")]
    public async Task Fix_WhenDiagnosticIsStale_DoesNotEditTheReplacementDeclaration()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("First.Application");
        var document = workspace.AddDocument(project, "Filter.cs", "public sealed record class FirstFilter;");
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var edited = document.WithText(SourceText.From("public sealed record class OtherFilter;"));
        var provider = new RecordKeywordCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(edited, diagnostic, provider);

        actions.ShouldBeEmpty();
    }

    [Fact(DisplayName = "The record keyword fix leaves preprocessor directives in place")]
    public async Task Fix_WhenClassKeywordContainsADirective_OffersNoAction()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("First.Application");
        var document = workspace.AddDocument(project, "SampleFilter.cs", """
            public sealed record
            #if true
            class
            #endif
            SampleFilter;
            """);
        var provider = new RecordKeywordCodeFixProvider();
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        diagnostic.Id.ShouldBe("PAPPLICATION017");
        actions.ShouldBeEmpty();
    }

    [Theory(DisplayName = "The record keyword fix applies only to the class keyword of a record")]
    [InlineData("public class ItemFilter;", "class")]
    [InlineData("public sealed record class ItemFilter;", "ItemFilter")]
    public async Task Fix_WhenDiagnosticPointsAtAnotherToken_OffersNoAction(string source, string token)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("First.Application");
        var document = workspace.AddDocument(project, "ItemFilter.cs", source);
        var tree = await document.GetSyntaxTreeAsync(ApplicationWorkspace.CancellationToken);
        var descriptor = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(rule => rule.Id == "PAPPLICATION017");
        var span = new TextSpan(source.IndexOf(token, StringComparison.Ordinal), token.Length);
        var diagnostic = Diagnostic.Create(descriptor, Location.Create(tree!, span), "ItemFilter");
        var provider = new RecordKeywordCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        actions.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Batch Fix All respects document and project scope when no action key is given")]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    public async Task FixAll_WhenNarrowScopeHasNoEquivalenceKey_UpdatesOnlySelectedRecords(FixAllScope scope)
    {
        using var workspace = new ApplicationWorkspace();
        var first = workspace.AddProject("First.Application");
        var second = workspace.AddProject("Second.Application");
        var firstDocument = workspace.AddDocument(first, "FirstFilter.cs", "public sealed record class FirstFilter;");
        var sameProject = workspace.AddDocument(first, "LocalFilter.cs", "public sealed record class LocalFilter;");
        var otherProject = workspace.AddDocument(second, "OtherFilter.cs", "public sealed record class OtherFilter;");
        var provider = new RecordKeywordCodeFixProvider();
        var diagnostics = new ApplicationWorkspace.SolutionDiagnostics();
        var cancellationToken = ApplicationWorkspace.CancellationToken;
        var fixAllProvider = provider.GetFixAllProvider();
        var context = scope == FixAllScope.Document
            ? new FixAllContext(workspace.Current.GetDocument(firstDocument.Id)!, provider, scope, null, provider.FixableDiagnosticIds,
                diagnostics, cancellationToken)
            : new FixAllContext(workspace.Current.GetProject(first.Id)!, provider, scope, null, provider.FixableDiagnosticIds,
                diagnostics, cancellationToken);

        var action = await fixAllProvider.GetFixAsync(context);
        action.ShouldNotBeNull();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        fixAllProvider.GetSupportedFixAllScopes().ShouldContain(scope);
        (await ApplicationWorkspace.TextAsync(solution, firstDocument)).ShouldBe("public sealed record FirstFilter;");
        var localText = scope == FixAllScope.Project ? "public sealed record LocalFilter;" : "public sealed record class LocalFilter;";
        (await ApplicationWorkspace.TextAsync(solution, sameProject)).ShouldBe(localText);
        (await ApplicationWorkspace.TextAsync(solution, otherProject)).ShouldBe("public sealed record class OtherFilter;");
    }

    [Theory(DisplayName = "Batch Fix All removes explicit class from every eligible record in the solution")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixAll_RemovesExplicitClassKeyword_When_RecordDeclarationsAreIndependent(bool withoutKey)
    {
        using var workspace = new ApplicationWorkspace();
        var first = workspace.AddProject("First.Application");
        var second = workspace.AddProject("Second.Application");
        var firstDocument = workspace.AddDocument(first, "FirstFilter.cs", "public sealed record class FirstFilter;");
        var secondDocument = workspace.AddDocument(second, "SecondFilter.cs", "public sealed record class SecondFilter;");
        firstDocument = workspace.Current.GetDocument(firstDocument.Id)!;
        var provider = new RecordKeywordCodeFixProvider();
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(firstDocument.Project)).Single();
        var single = (await ApplicationWorkspace.ActionsAsync(firstDocument, diagnostic, provider)).ShouldHaveSingleItem();

        var context = new FixAllContext(firstDocument, provider, FixAllScope.Solution, withoutKey ? null : single.EquivalenceKey,
            provider.FixableDiagnosticIds, new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        action.ShouldNotBeNull();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(solution, firstDocument)).ShouldContain("sealed record FirstFilter");
        (await ApplicationWorkspace.TextAsync(solution, secondDocument)).ShouldContain("sealed record SecondFilter");
    }
}
