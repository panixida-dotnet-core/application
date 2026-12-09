using Microsoft.CodeAnalysis.CodeFixes;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Fact(DisplayName = "A constructor parameter fix escapes a target name that is a C# keyword")]
    public async Task Fix_WhenRepositoryNameProducesAKeyword_EscapesTheNameAndItsReferences()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Abstractions/IClass.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public interface IClass : IReadRepository<System.Guid>;
            """);
        var document = workspace.AddDocument(project, "Consumer.cs", """
            using Example.Application.Items.Abstractions;
            namespace Example.Application;
            public sealed class Consumer(IClass repo)
            {
                public IClass Repository { get; } = repo;
                public static Consumer Create(IClass repository) => new(repo: repository);
            }
            """);
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider)).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        diagnostic.Id.ShouldBe("PAPPLICATION015");
        var updated = await ApplicationWorkspace.TextAsync(solution, document);
        updated.ShouldContain("IClass @class");
        updated.ShouldContain("= @class;");
        updated.ShouldContain("new(@class: repository)");
    }

    [Fact(DisplayName = "Fix All uses the renamed repository type when fixing injected parameter names")]
    public async Task FixAll_WhenARepositoryAndItsParameterAreRenamed_UsesTheFinalRepositoryName()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;
            namespace Example.Domain;
            public sealed class Person : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }
            """);
        var application = workspace.AddProject("Example.Application");
        var host = workspace.AddProject("Example.Host");
        workspace.AddReference(application, domain);
        workspace.AddReference(host, application);
        var repository = workspace.AddDocument(application, "People/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People.Abstractions;
            public interface IPersonReadRepository : IReadRepository<System.Guid>;
            """);
        var consumer = workspace.AddDocument(application, "Consumer.cs", """
            using Example.Application.People.Abstractions;
            namespace Example.Application;
            public sealed class Consumer(IPersonReadRepository repo)
            {
                public object Repository { get; } = repo;
            }
            """);
        var usage = workspace.AddDocument(host, "Factory.cs", """
            using Example.Application;
            using Example.Application.People.Abstractions;
            public sealed class Factory
            {
                public Consumer Create(IPersonReadRepository repository) => new(repo: repository);
            }
            """);
        repository = workspace.Current.GetDocument(repository.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var context = new FixAllContext(repository, provider, FixAllScope.Solution, null, ["PAPPLICATION014", "PAPPLICATION015"],
            new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        action.ShouldNotBeNull();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(solution, repository)).ShouldContain("interface IPeopleReadRepository");
        var consumerText = await ApplicationWorkspace.TextAsync(solution, consumer);
        consumerText.ShouldContain("IPeopleReadRepository peopleReadRepository");
        consumerText.ShouldContain("= peopleReadRepository;");
        (await ApplicationWorkspace.TextAsync(solution, usage)).ShouldContain("new(peopleReadRepository: repository)");
        (await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(application.Id)!)).ShouldNotContain(item => item.Id != "PAPPLICATION026");
    }

    [Theory(DisplayName = "Fix All composes constructor parameter renames across the solution")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixAll_UpdatesReferencesAndNamedArguments_When_EligibleParametersSpanProjects(bool withoutKey)
    {
        using var workspace = new ApplicationWorkspace();
        var first = workspace.AddProject("First.Application");
        var second = workspace.AddProject("Second.Application");
        var caller = workspace.AddProject("Caller");
        workspace.AddReference(caller, first);
        workspace.AddReference(caller, second);

        var firstConstructor = AddRepositoryConsumer(workspace, first, "First");
        var secondConstructor = AddRepositoryConsumer(workspace, second, "Second");
        var manual = workspace.AddDocument(second, "Conflict.cs", """
            using Second.Application.Second.Abstractions;
            namespace Second.Application;
            public sealed class Conflict(ISecondReadRepository repo, string secondReadRepository)
            {
                public object? Repo { get; } = repo;
                public string Name { get; } = secondReadRepository;
            }
            """);
        var usage = workspace.AddDocument(caller, "Caller.cs", """
            class Caller
            {
                object First(First.Application.First.Abstractions.IFirstReadRepository source) => new First.Application.Consumer(repo: source);
                object Second(Second.Application.Second.Abstractions.ISecondReadRepository source) => new Second.Application.Consumer(repo: source);
            }
            """);
        firstConstructor = workspace.Current.GetDocument(firstConstructor.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(firstConstructor.Project))
            .Single(diagnostic => diagnostic.Id == "PAPPLICATION015");
        var single = (await ApplicationWorkspace.ActionsAsync(firstConstructor, diagnostic, provider)).ShouldHaveSingleItem();

        var context = new FixAllContext(firstConstructor, provider, FixAllScope.Solution, withoutKey ? null : single.EquivalenceKey,
            ["PAPPLICATION015"], new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);
        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        action.ShouldNotBeNull();
        var fixedSolution = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(fixedSolution, firstConstructor)).ShouldContain("= firstReadRepository;");
        (await ApplicationWorkspace.TextAsync(fixedSolution, secondConstructor)).ShouldContain("= secondReadRepository;");
        var usageText = await ApplicationWorkspace.TextAsync(fixedSolution, usage);
        usageText.ShouldContain("firstReadRepository: source");
        usageText.ShouldContain("secondReadRepository: source");
        (await ApplicationWorkspace.TextAsync(fixedSolution, manual)).ShouldContain("ISecondReadRepository repo");
        var remaining = await ApplicationWorkspace.DiagnosticsAsync(fixedSolution.GetProject(second.Id)!);
        remaining.Single(diagnostic => diagnostic.Id == "PAPPLICATION015").GetMessage().ShouldContain("'repo'");
    }

    [Theory(DisplayName = "Repository rename also renames injected constructor parameters and named arguments")]
    [InlineData("Example.Application.People.Abstractions")]
    [InlineData("Example.Application.Misplaced")]
    public async Task Fix_UpdatesRepositoryReferencesAndArgumentNames_When_TheFeatureMatchesOneAggregate(string repositoryNamespace)
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;
            namespace Example.Domain;
            public sealed class Person : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }
            """);
        var application = workspace.AddProject("Example.Application");
        var caller = workspace.AddProject("Example.Host");
        workspace.AddReference(application, domain);
        workspace.AddReference(caller, application);
        var repository = workspace.AddDocument(application, "People/Abstractions/IPeopleReadRepository.cs", $$"""
            using PANiXiDA.Core.Application.Persistence;
            namespace {{repositoryNamespace}};
            public interface IPersonReadRepository : IReadRepository<System.Guid>;
            """);
        var consumer = workspace.AddDocument(application, "Consumer.cs", $$"""
            using {{repositoryNamespace}};
            namespace Example.Application;
            public sealed class Consumer(IPersonReadRepository personReadRepository)
            {
                public object Repository { get; } = personReadRepository;
            }
            """);
        var callSite = workspace.AddDocument(caller, "Factory.cs", $$"""
            using Example.Application;
            using {{repositoryNamespace}};
            public static class Factory
            {
                public static Consumer Make(IPersonReadRepository repository) => new(personReadRepository: repository);
            }
            """);
        repository = workspace.Current.GetDocument(repository.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(repository.Project)).Single(diagnostic => diagnostic.Id == "PAPPLICATION014");
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(repository, diagnostic, provider)).ShouldHaveSingleItem();
        var updated = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(updated, repository)).ShouldContain("interface IPeopleReadRepository");
        (await ApplicationWorkspace.TextAsync(updated, consumer)).ShouldContain("IPeopleReadRepository peopleReadRepository");
        (await ApplicationWorkspace.TextAsync(updated, callSite)).ShouldContain("new(peopleReadRepository: repository)");
        (await ApplicationWorkspace.DiagnosticsAsync(updated.GetProject(application.Id)!)).ShouldNotContain(item => item.Id != "PAPPLICATION026");
    }
}
