using Microsoft.CodeAnalysis;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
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
        var project = workspace.AddProject("Example.Application",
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

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION010", "PAPPLICATION012", "PAPPLICATION012", "PAPPLICATION013", "PAPPLICATION014"]);
        diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION014").GetMessage().ShouldContain("IPeopleReadRepository");
    }

    [Theory(DisplayName = "Feature layout distinguishes read, write, recurring, deferred and common folders")]
    [InlineData("IQuery<Result>", "Things/Read/Get", true)]
    [InlineData("IQuery<Result>", "Things/Write/Get", false)]
    [InlineData("ICommand<Result>", "Things/Write/Change", true)]
    [InlineData("ICommand<Result>", "Things/Recurring/Change", true)]
    [InlineData("ICommand<Result>", "Things/Deferred/Change", true)]
    [InlineData("ICommand<Result>", "Things/Read/Change", false)]
    [InlineData("ICommand<Result>", "Things/Write", false)]
    [InlineData("IReadModel", "Things/Common/ReadModels", true)]
    [InlineData("IReadModel", "Things/Common/Models", false)]
    [InlineData("IReadModel", "Things/Read/Get/Responses", true)]
    [InlineData("IReadModel", "Things/Recurring/Run", true)]
    public async Task Analyze_ValidatesRoleSpecificFolders_When_FeatureLayoutIsEnabled(string contract, string folder, bool valid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.feature_layout = true");
        var name = contract switch
        {
            "IReadModel" => "SampleReadModel",
            "IQuery<Result>" => "SampleQuery",
            _ => "SampleCommand"
        };
        var document = workspace.AddDocument(project, $"{folder}/{name}.cs", $$"""
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Querying;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.{{folder.Replace('/', '.')}};
            public sealed record {{name}} : {{contract}};
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Any(diagnostic => diagnostic.Id == "PAPPLICATION010").ShouldBe(!valid);
    }

    [Theory(DisplayName = "Support type locations use the configured feature namespace and source file")]
    [InlineData("ThingPolicy", "Things/Policies", true)]
    [InlineData("ThingPolicy", "Things/Services", false)]
    [InlineData("ThingService", "Things/Services", true)]
    [InlineData("ThingFactory", "Things/Common/Factories", true)]
    [InlineData("ThingOptions", "Things/Common/Options", true)]
    public async Task Analyze_ValidatesSupportFolders_When_ConventionsMatchTypeSuffixes(string name, string folder, bool valid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.feature_layout = true");
        var document = workspace.AddDocument(project, $"{folder}/{name}.cs", $$"""
            namespace Example.Application.{{folder.Replace('/', '.')}};
            public sealed class {{name}};
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Any(diagnostic => diagnostic.Id == "PAPPLICATION010").ShouldBe(!valid);
    }

    [Fact(DisplayName = "Event handlers use the Events folder and must be sealed")]
    public async Task Analyze_ReportsUnsealedAndMisplacedEventHandler_When_ItUsesTheEventContract()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.feature_layout = true");
        var document = workspace.AddDocument(project, "Things/Events/Observer.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.EventBus.Handlers;
            using PANiXiDA.Core.Domain.DomainEvents;
            namespace Example.Application.Things.Services;
            public class Observer : IEventHandler<DomainEvent>
            {
                public Task HandleAsync(DomainEvent domainEvent, CancellationToken cancellationToken) => Task.CompletedTask;
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION002", "PAPPLICATION010"]);
        diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION010").GetMessage().ShouldContain("<Feature>/Events");
    }
}
