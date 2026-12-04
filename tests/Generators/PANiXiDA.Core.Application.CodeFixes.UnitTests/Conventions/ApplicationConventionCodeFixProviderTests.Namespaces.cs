using Microsoft.CodeAnalysis;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Fact(DisplayName = "A namespace fix updates qualified type and static member references in consuming projects")]
    public async Task Fix_WhenServiceMovesFromAnotherNamespace_RebindsQualifiedReferences()
    {
        using var workspace = new ApplicationWorkspace();
        var application = workspace.AddProject("Example.Application", "panixida_application.feature_layout = true");
        var host = workspace.AddProject("Example.Host");
        workspace.AddReference(host, application);
        var service = workspace.AddDocument(application, "Items/Services/LookupService.cs", """
            namespace Example.Application.Legacy;
            public sealed class LookupService
            {
                public static LookupService Create() => new();
            }
            """);
        workspace.AddDocument(application, "Legacy/Sentinel.cs", "namespace Example.Application.Legacy; public sealed class Sentinel;");
        var caller = workspace.AddDocument(host, "Caller.cs", """
            using Legacy = Example.Application.Legacy;
            public class Caller
            {
                public Legacy.Sentinel Sentinel { get; } = new();
                public Legacy.LookupService Service { get; } = global::Example.Application.Legacy.LookupService.Create();
            }
            """);
        service = workspace.Current.GetDocument(service.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(service.Project);
        var diagnostic = diagnostics.ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(service, diagnostic, provider)).ShouldHaveSingleItem();
        var updated = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(updated, service)).ShouldContain("namespace Example.Application.Items.Services;");
        var callerText = await ApplicationWorkspace.TextAsync(updated, caller);
        callerText.ShouldContain("Legacy.Sentinel");
        callerText.ShouldNotContain("Legacy.LookupService");
        var compilation = await updated.GetProject(host.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        compilation!.GetDiagnostics(ApplicationWorkspace.CancellationToken)
            .ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);
    }

    [Theory(DisplayName = "A type rename respects namespaces and types of other generic arity")]
    [InlineData("namespace Example.Application.ItemReadModel { public sealed class Existing; }", false)]
    [InlineData("namespace Example.Application { public sealed class ItemReadModel<T>; }", true)]
    public async Task Fix_WhenTheDestinationNameIsUsed_OnlyMovesIfTheNameIsAvailable(string conflict, bool expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var readModel = workspace.AddDocument(project, "ItemReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public sealed record Item : IReadModel;
            """);
        workspace.AddDocument(project, "Existing.cs", conflict);
        readModel = workspace.Current.GetDocument(readModel.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(readModel.Project);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION003");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(readModel, diagnostic, provider);

        if (expected)
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, readModel)).ShouldContain("sealed record ItemReadModel");
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "A namespace fix is skipped when the destination already contains the type name")]
    public async Task Fix_WhenDestinationContainsACompetingType_LeavesTheServiceInPlace()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.feature_layout = true");
        var service = workspace.AddDocument(project, "Items/Services/LookupService.cs", """
            namespace Example.Application.Legacy;
            public sealed class LookupService;
            """);
        workspace.AddDocument(project, "Items/Services/Existing.cs", """
            namespace Example.Application.Items.Services;
            public sealed class LookupService;
            """);
        service = workspace.Current.GetDocument(service.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(service.Project))
            .Single(item => item.Location.SourceTree!.FilePath == service.FilePath);
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(service, diagnostic, provider);

        actions.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Moving a namespace is declined when the source file also contains an unrelated declaration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_PreservesUnrelatedTypes_When_TheFileGivesAPossibleNamespace(bool multipleMembers)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.abstractions = true");
        var suffix = multipleMembers ? "public interface IOther;" : "";
        var document = workspace.AddDocument(project, "People/Abstractions/IMember.cs", $$"""
            namespace Example.Application.People;
            public interface IMember;
            {{suffix}}
            """);
        var provider = new ApplicationConventionCodeFixProvider();
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project))
            .Single(item => item.GetMessage().Contains("IMember", StringComparison.Ordinal));

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        if (multipleMembers)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, document)).ShouldContain("namespace Example.Application.People.Abstractions;");
            updated.GetDocument(document.Id)!.FilePath.ShouldBe(document.FilePath);
        }
    }
}
