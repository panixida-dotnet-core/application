using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    private const string FeatureVisibilityRule = "PAPPLICATION033";

    [Theory(DisplayName = "Application feature classes must be publicly accessible")]
    [InlineData("internal sealed record SaveCommand;")]
    [InlineData("sealed record FetchQuery;")]
    [InlineData("file sealed class FetchHandler;")]
    [InlineData("internal sealed record ItemReadModel;")]
    [InlineData("internal sealed record ItemReadModel : PANiXiDA.Core.Application.Querying.IReadModel;")]
    [InlineData("internal static class Container { public sealed class FetchHandler<T>; }")]
    [InlineData("public static class Container { private sealed record SaveCommand; }")]
    public async Task Analyze_WhenAFeatureIsHidden_ReportsOneVisibilityWarning(string source)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Sample.cs", source);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var warning = diagnostics.Single(diagnostic => diagnostic.Id == FeatureVisibilityRule);
        warning.GetMessage().ShouldContain("public");
    }

    [Fact(DisplayName = "Application contracts remain public even when the role suffix is missing")]
    public async Task Analyze_WhenContractsAreMisnamed_IdentifiesTheirRolesBySymbol()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Items.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.EventBus.Handlers;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Querying;
            using PANiXiDA.Core.Domain.DomainEvents;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items;
            internal sealed record Save : ICommand<Result>;
            internal sealed record Fetch : IQuery<Result>;
            internal sealed record Item : IReadModel;
            internal sealed class Notify : IEventHandler<DomainEvent>
            {
                public Task HandleAsync(DomainEvent message, CancellationToken token) => Task.CompletedTask;
            }
            internal sealed class Process : ICommandHandler<Save, Result>
            {
                public Task<Result> HandleAsync(Save request, CancellationToken token) => throw new System.NotImplementedException();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var text = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        diagnostics.Where(item => item.Id == FeatureVisibilityRule).Select(item => text.ToString(item.Location.SourceSpan)).Order()
            .ShouldBe(["Fetch", "Item", "Notify", "Process", "Save"]);
    }

    [Theory(DisplayName = "Visibility diagnostics target only Application feature classes")]
    [InlineData("Example.Domain", "internal sealed record SaveCommand;")]
    [InlineData("Example.Application", "public sealed record SaveCommand; public sealed record FetchQuery;")]
    [InlineData("Example.Application", "public static class Container { public sealed class FetchHandler<T>; }")]
    [InlineData("Example.Application", "internal interface ISaveCommand; internal readonly record struct FetchQuery;")]
    [InlineData("Example.Application", "internal sealed class SaveCommandBuilder; internal sealed class Fetchhandler;")]
    [InlineData("Example.Application", "[System.Runtime.CompilerServices.CompilerGenerated] internal sealed class FetchHandler;")]
    public async Task Analyze_WhenAClassIsPublicOrOutOfScope_DoesNotReportVisibility(string assembly, string source)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(assembly);
        var document = workspace.AddDocument(project, "Sample.cs", source);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "A validator with a feature suffix receives only the validator visibility diagnostic")]
    public async Task Analyze_WhenAValidatorAlsoLooksLikeAHandler_ReportsOnlyValidatorVisibility()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ValidateHandler.cs",
            "internal sealed class ValidateHandler : FluentValidation.AbstractValidator<string>;");

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PAPPLICATION001");
    }

    [Fact(DisplayName = "Partial Application features report visibility once on the authored declaration")]
    public async Task Analyze_WhenAFeatureHasGeneratedMembers_PrefersTheAuthoredDeclaration()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        const string source = "internal sealed partial class FetchHandler;";
        workspace.AddDocument(project, "FetchHandler.g.cs", source);
        var document = workspace.AddDocument(project, "FetchHandler.cs", source);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var issue = diagnostics.ShouldHaveSingleItem();
        issue.Id.ShouldBe(FeatureVisibilityRule);
        issue.Location.SourceTree!.FilePath.ShouldBe(document.FilePath);
    }

    [Fact(DisplayName = "Visibility checks skip test projects with an Application assembly suffix")]
    public async Task Analyze_WhenTheApplicationIsATestProject_SkipsFeatureVisibility()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "FetchHandler.cs", "internal sealed class FetchHandler;");
        var tests = document.Project.AddAnalyzerConfigDocument("Test.globalconfig",
            SourceText.From("is_global = true\nbuild_property.IsTestProject = true"), filePath: "/Test.globalconfig").Project;

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(tests);

        diagnostics.ShouldBeEmpty();
    }
}
