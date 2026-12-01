using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.UnitTests.Architecture;

public sealed class ApplicationArchitectureAnalyzerTests
{
    [Fact(DisplayName = "Read contracts distinguish primitive inputs, repository outputs and query payloads")]
    public async Task Analyze_ReportsUnsupportedLeafTypes_When_ReadContractsAreDeclared()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Token.cs", "namespace Example.Domain; public readonly record struct Token(int Value);");
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "ReadContracts.cs", """
            using System;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Example.Domain;
            using FluentValidation;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Persistence;
            using PANiXiDA.Core.Application.Querying;
            using PANiXiDA.Core.Application.Querying.Pagination;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;

            namespace Example.Application;

            public sealed record ItemReadModel(int Id) : IReadModel;
            public sealed record CleanInput(Guid[] Ids, CleanInput? Parent, CancellationToken Token);
            public sealed record BadInput(IReadOnlyList<Token> Values);
            public interface IBadRepository : IReadRepository<Token>;
            public interface IInheritedMethods
            {
                Task<Token> Legacy(Token id);
            }

            public interface IItemsReadRepository : IReadRepository<Guid>, IInheritedMethods
            {
                ValueTask<Result<PaginationResult<ItemReadModel>>> List(CleanInput input, PaginationParameters options);
                Task<List<Guid?>> Identifiers();
                Task<bool> Match();
                bool? BadMatch();
                ValueTask<Guid> BadIdentifier();
                Task<FileMetadata> BadCoreResult();
                Task<Guid> AcceptDomain(BadInput input);
                Task<Guid> AcceptReadModel(ItemReadModel item);
            }

            public sealed record Query : IQuery<Result<FileMetadata>>, IQuery<Result<IReadOnlyList<Token>>>;
            public abstract class HandlerBase;
            public sealed class Handler : HandlerBase, IQueryHandler<Query, Result<FileMetadata>>,
                IQueryHandler<Query, Result<IReadOnlyList<Token>>>
            {
                Task<Result<FileMetadata>> IRequestHandler<Query, Result<FileMetadata>>.HandleAsync(Query query, CancellationToken token) => throw new NotImplementedException();
                Task<Result<IReadOnlyList<Token>>> IRequestHandler<Query, Result<IReadOnlyList<Token>>>.HandleAsync(Query query, CancellationToken token) => throw new NotImplementedException();
            }
            public sealed class QueryValidator : AbstractValidator<Query>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Where(diagnostic => diagnostic.Id is "PANAPP006" or "PANAPP007" or "PANAPP008" or "PANAPP009")
            .GroupBy(diagnostic => diagnostic.Id).OrderBy(group => group.Key).ToDictionary(group => group.Key, group => group.Count())
            .ShouldBe(new Dictionary<string, int> { ["PANAPP006"] = 1, ["PANAPP007"] = 3, ["PANAPP008"] = 4, ["PANAPP009"] = 1 });
        diagnostics.Single(diagnostic => diagnostic.Id == "PANAPP006").GetMessage().ShouldContain("Example.Domain.Token");
        diagnostics.Single(diagnostic => diagnostic.Id == "PANAPP009").GetMessage().ShouldContain("Example.Domain.Token");
        diagnostics.First(diagnostic => diagnostic.Id == "PANAPP007").Location.SourceSpan.Length.ShouldBeGreaterThan(0);
    }

    [Fact(DisplayName = "Layout rules use the Application path and Humanizer aggregate names")]
    public async Task Analyze_ReportsLocationAndPluralization_When_ConventionsAreEnabled()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", """
            namespace Example.Domain;
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;
            public sealed class Person : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }
            """);
        var project = workspace.AddProject("Example.Application", true,
            "panixida_application.feature_layout = true", "panixida_application.abstractions = true");
        workspace.AddReference(project, domain);
        workspace.AddDocument(project, "People/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People.Abstractions;
            public interface IPersonReadRepository : IReadRepository<System.Guid>;
            """);
        workspace.AddDocument(project, "People/Abstractions/Helper.cs", """
            namespace Example.Application.People;
            public sealed class Helper;
            """);
        var document = workspace.AddDocument(project, "People/Common/Options/ExampleOptions.cs", """
            namespace Example.Application.People;
            public sealed class ExampleOptions;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANAPP010", "PANAPP012", "PANAPP012", "PANAPP013", "PANAPP014"]);
        diagnostics.Single(diagnostic => diagnostic.Id == "PANAPP014").GetMessage().ShouldContain("IPeopleReadRepository");
    }

    [Fact(DisplayName = "Architecture opt-in and local participant multiplicity are enforced")]
    public async Task Analyze_DistinguishesDisabledProjectAndMissingOrDuplicateParts_When_RequestsAreDeclared()
    {
        using var workspace = new ApplicationWorkspace();
        var disabled = workspace.AddProject("Disabled.Application", enable: false);
        var document = workspace.AddDocument(disabled, "BadReadModel.cs", "public class BadReadModel;");
        (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldBeEmpty();

        var project = workspace.AddProject("Example.Application", true, "panixida_application.public_validators = true");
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
        document = workspace.AddDocument(project, "AlternateHandler.cs", """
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

        diagnostics.Count(diagnostic => diagnostic.Id == "PANAPP016").ShouldBe(2);
        diagnostics.Count(diagnostic => diagnostic.Id == "PANAPP002").ShouldBe(1);
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PANAPP011" && diagnostic.GetMessage().Contains("exactly one handler; found 2", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PANAPP011" && diagnostic.GetMessage().Contains("exactly one validator; found 0", StringComparison.Ordinal));
        diagnostics.ShouldNotContain(diagnostic => diagnostic.Id == "AD0001" || diagnostic.Severity == DiagnosticSeverity.Error);
    }
}
