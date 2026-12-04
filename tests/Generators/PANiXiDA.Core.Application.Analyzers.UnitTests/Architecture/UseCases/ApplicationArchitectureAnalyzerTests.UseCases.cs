using Microsoft.CodeAnalysis;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Theory(DisplayName = "A misplaced use case participant gets a rename only when its file gives the expected name")]
    [InlineData("LoadHandler.cs", "LoadHandler")]
    [InlineData("Evidence.cs", null)]
    public async Task Analyze_WhenAHandlerHasNoRoleSuffix_UsesItsFileToDecideAName(string file, string? expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "LoadCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public readonly record struct LoadCommand : ICommand<Result>;
            """);
        var document = workspace.AddDocument(project, file, """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed class Evidence : ICommandHandler<LoadCommand, Result>
            {
                public Task<Result> HandleAsync(LoadCommand command, CancellationToken token) => Task.FromResult(Result.Success());
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION003");
        diagnostic.Properties["ExpectedName"].ShouldBe(expected);
    }

    [Fact(DisplayName = "Abstract requests and derived request interfaces do not need their own use case parts")]
    public async Task Analyze_RequiresParticipantsOnlyForConcreteRequests_When_RequestsShareAnAbstraction()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Read/Get/ISharedQuery.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Read.Get;
            public interface ISharedQuery : IQuery<Result<FileMetadata>>;
            """);
        workspace.AddDocument(project, "Items/Read/Get/BaseQuery.cs", """
            namespace Example.Application.Items.Read.Get;
            public abstract record BaseQuery : ISharedQuery;
            """);
        workspace.AddDocument(project, "Items/Read/Get/GetQuery.cs", """
            namespace Example.Application.Items.Read.Get;
            public sealed record GetQuery : BaseQuery;
            """);
        workspace.AddDocument(project, "Items/Read/Get/GetHandler.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Read.Get;
            public sealed class GetHandler : IQueryHandler<GetQuery, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(GetQuery request, CancellationToken cancellationToken) => throw new NotImplementedException();
            }
            """);
        var document = workspace.AddDocument(project, "Items/Read/Get/GetQueryValidator.cs", """
            using FluentValidation;
            namespace Example.Application.Items.Read.Get;
            public sealed class GetQueryValidator : AbstractValidator<GetQuery>;
            """);

        (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Local use case participants must have a single handler and validator")]
    public async Task Analyze_ReportsMissingOrDuplicateParts_When_RequestsAreDeclared()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "OpenCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            namespace Example.Application;
            public sealed record OpenCommand : ICommand<PANiXiDA.Core.ResultPattern.Result>;
            """);
        workspace.AddDocument(project, "OpenHandler.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            namespace Example.Application;
            public interface ICommandContract : ICommandHandler<OpenCommand, PANiXiDA.Core.ResultPattern.Result>;
            public abstract class BaseHandler : ICommandContract
            {
                public Task<PANiXiDA.Core.ResultPattern.Result> HandleAsync(OpenCommand command, CancellationToken token) => throw new System.NotImplementedException();
            }
            public class OpenHandler : BaseHandler;
            """);
        var document = workspace.AddDocument(project, "AlternateHandler.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            namespace Example.Application;
            public sealed class AlternateHandler : ICommandHandler<OpenCommand, PANiXiDA.Core.ResultPattern.Result>
            {
                public Task<PANiXiDA.Core.ResultPattern.Result> HandleAsync(OpenCommand command, CancellationToken token) => throw new System.NotImplementedException();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Count(diagnostic => diagnostic.Id == "PAPPLICATION016").ShouldBe(2);
        diagnostics.Count(diagnostic => diagnostic.Id == "PAPPLICATION002").ShouldBe(1);
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION011" && diagnostic.GetMessage().Contains("exactly one handler; found 2", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION011" && diagnostic.GetMessage().Contains("exactly one validator; found 0", StringComparison.Ordinal));
        diagnostics.ShouldNotContain(diagnostic => diagnostic.Id == "AD0001" || diagnostic.Severity == DiagnosticSeverity.Error);
    }
}
