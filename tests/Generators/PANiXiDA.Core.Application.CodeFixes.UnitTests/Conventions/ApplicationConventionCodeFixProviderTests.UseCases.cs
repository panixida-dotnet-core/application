using Microsoft.CodeAnalysis.CodeFixes;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Theory(DisplayName = "Fix All applies eligible participant renames and skips missing participants")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixAll_WhenUseCaseHasOnlySomeParticipants_RenamesOnlyExistingDeclarations(bool hasHandler)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var query = workspace.AddDocument(project, "LoadQuery.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed record LoadQuery : IQuery<Result<FileMetadata>>;
            """);
        var handler = hasHandler ? workspace.AddDocument(project, "LoadHandler.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed class Existing : IQueryHandler<LoadQuery, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(LoadQuery query, CancellationToken token) =>
                    throw new NotImplementedException();
            }
            """) : null;
        query = workspace.Current.GetDocument(query.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var context = new FixAllContext(query, provider, FixAllScope.Solution, null, ["PAPPLICATION003", "PAPPLICATION011"],
            new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);

        if (handler is not null)
        {
            action.ShouldNotBeNull();
            var solution = await ApplicationWorkspace.ApplyAsync(action);
            (await ApplicationWorkspace.TextAsync(solution, handler)).ShouldContain("sealed class LoadHandler");
            (await ApplicationWorkspace.TextAsync(solution, query)).ShouldContain("sealed record LoadQuery");
        }
        else
        {
            action.ShouldBeNull();
        }
    }

    [Fact(DisplayName = "Use case fix renames a participant and updates its namespace and references")]
    public async Task Fix_UpdatesExistingParticipant_When_TheFileGivesOneDestination()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.feature_layout = true");
        workspace.AddDocument(project, "Items/Read/Get/GetItemsQuery.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Read.Get;
            public sealed record GetItemsQuery : IQuery<Result<FileMetadata>>;
            """);
        var handler = workspace.AddDocument(project, "Items/Read/Get/GetItemsHandler.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Example.Application.Items.Read.Get;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Misplaced;
            public sealed class Wrong : IQueryHandler<GetItemsQuery, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(GetItemsQuery query, CancellationToken token) => throw new NotImplementedException();
                public static Wrong Create() => new();
            }
            """);
        var caller = workspace.AddDocument(project, "Caller.cs", """
            namespace Example.Application;
            public sealed class Caller
            {
                public Misplaced.Wrong Make() => Misplaced.Wrong.Create();
            }
            """);
        handler = workspace.Current.GetDocument(handler.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(handler.Project))
            .Single(diagnostic => diagnostic.Id == "PAPPLICATION011" && diagnostic.GetMessage().Contains("'Example.Application.Misplaced.Wrong'", StringComparison.Ordinal));

        var action = (await ApplicationWorkspace.ActionsAsync(handler, diagnostic, new ApplicationConventionCodeFixProvider())).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        var text = await ApplicationWorkspace.TextAsync(solution, handler);
        text.ShouldContain("namespace Example.Application.Items.Read.Get;");
        text.ShouldContain("class GetItemsHandler");
        (await ApplicationWorkspace.TextAsync(solution, caller)).ShouldContain("GetItemsHandler");
        (await ApplicationWorkspace.TextAsync(solution, caller)).ShouldNotContain("Misplaced.");
    }
}
