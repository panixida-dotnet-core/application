using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.CodeFixes;
using PANiXiDA.Core.Application.Generators.Querying.Sorting;

namespace PANiXiDA.Core.Application.UnitTests.Architecture;

public sealed class ApplicationConventionCodeFixTests
{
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
                object First(First.Application.IFirstReadRepository source) => new First.Application.Consumer(repo: source);
                object Second(Second.Application.ISecondReadRepository source) => new Second.Application.Consumer(repo: source);
            }
            """);
        firstConstructor = workspace.Current.GetDocument(firstConstructor.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(firstConstructor.Project))
            .Single(diagnostic => diagnostic.Id == "PANAPP015");
        var single = (await ApplicationWorkspace.ActionsAsync(firstConstructor, diagnostic, provider)).ShouldHaveSingleItem();

        var context = new FixAllContext(firstConstructor, provider, FixAllScope.Solution, withoutKey ? null : single.EquivalenceKey,
            ["PANAPP015"], new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);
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
        remaining.Single(diagnostic => diagnostic.Id == "PANAPP015").GetMessage().ShouldContain("'repo'");
    }

    [Fact(DisplayName = "Use case fix renames a participant and updates its namespace and references")]
    public async Task Fix_UpdatesExistingParticipant_When_TheFileGivesOneDestination()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", true, "panixida_application.feature_layout = true");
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
            }
            """);
        var caller = workspace.AddDocument(project, "Caller.cs", """
            namespace Example.Application;
            public sealed class Caller
            {
                public Misplaced.Wrong Make() => new Misplaced.Wrong();
            }
            """);
        handler = workspace.Current.GetDocument(handler.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(handler.Project))
            .Single(diagnostic => diagnostic.Id == "PANAPP011" && diagnostic.GetMessage().Contains("'Example.Application.Misplaced.Wrong'", StringComparison.Ordinal));

        var action = (await ApplicationWorkspace.ActionsAsync(handler, diagnostic, new ApplicationConventionCodeFixProvider())).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        var text = await ApplicationWorkspace.TextAsync(solution, handler);
        text.ShouldContain("namespace Example.Application.Items.Read.Get;");
        text.ShouldContain("class GetItemsHandler");
        (await ApplicationWorkspace.TextAsync(solution, caller)).ShouldContain("GetItemsHandler");
        (await ApplicationWorkspace.TextAsync(solution, caller)).ShouldNotContain("Misplaced.");
    }

    [Fact(DisplayName = "Read model marker generates a sorting validator while conflicts stay manual")]
    public async Task Fix_AddsMarkerOnly_When_SortingGenerationIsUnambiguous()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var good = workspace.AddDocument(project, "ItemReadModel.cs", "namespace Example.Application; public sealed record ItemReadModel(int Number);");
        var bad = workspace.AddDocument(project, "WrongReadModel.cs", "namespace Example.Application; public sealed record WrongReadModel<T>(T Number);");
        var conflict = workspace.AddDocument(project, "OtherReadModel.cs", """
            namespace Example.Application;
            public sealed record OtherReadModel(int Value, int value);
            """);
        var manual = workspace.AddDocument(project, "ClassReadModel.cs", "namespace Example.Application; public class ClassReadModel;");
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(manual.Project);
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(good.Id)!,
            diagnostics.Single(diagnostic => diagnostic.Id == "PANAPP004" && diagnostic.Location.SourceTree!.FilePath == good.FilePath),
            provider)).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(action);
        var compilation = await solution.GetProject(project.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        CSharpGeneratorDriver.Create(new SortingValidatorGenerator()).RunGeneratorsAndUpdateCompilation(compilation!,
            out var generated, out var generatorDiagnostics, ApplicationWorkspace.CancellationToken);

        generated.GetTypeByMetadataName("Example.Application.ItemReadModelSortingValidator").ShouldNotBeNull();
        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        foreach (var document in new[] { bad, conflict, manual })
        {
            foreach (var diagnostic in diagnostics.Where(diagnostic => diagnostic.Location.SourceTree!.FilePath == document.FilePath))
            {
                (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(document.Id)!, diagnostic, provider)).ShouldBeEmpty();
            }
        }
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
        var application = workspace.AddProject("Example.Application", true, "panixida_application.abstractions = true");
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
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(repository.Project)).Single(diagnostic => diagnostic.Id == "PANAPP014");
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(repository, diagnostic, provider)).ShouldHaveSingleItem();
        var updated = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(updated, repository)).ShouldContain("interface IPeopleReadRepository");
        (await ApplicationWorkspace.TextAsync(updated, consumer)).ShouldContain("IPeopleReadRepository peopleReadRepository");
        (await ApplicationWorkspace.TextAsync(updated, callSite)).ShouldContain("new(peopleReadRepository: repository)");
        (await ApplicationWorkspace.DiagnosticsAsync(updated.GetProject(application.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A read model rename stays manual when sorting validator names collide")]
    public async Task Fix_LeavesReadModelRenameManual_When_TheNewSortingValidatorWouldCollide()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var model = workspace.AddDocument(project, "SampleReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public sealed record Sample : IReadModel;
            public sealed class SampleReadModelSortingValidator;
            """);
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(model.Project)).Single();

        var actions = await ApplicationWorkspace.ActionsAsync(model, diagnostic, new ApplicationConventionCodeFixProvider());

        diagnostic.Id.ShouldBe("PANAPP003");
        actions.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Validator visibility and sealing fixes preserve compilability and inheritance")]
    public async Task Fix_ChangesSafeModifiers_When_ValidatorHasNoAccessibilityOrInheritanceConflicts()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", true, "panixida_application.public_validators = true");
        var good = workspace.AddDocument(project, "GoodValidator.cs", """
            using FluentValidation;
            namespace Example.Application;
            internal class GoodValidator : AbstractValidator<string>;
            """);
        var bad = workspace.AddDocument(project, "BadValidator.cs", """
            using FluentValidation;
            namespace Example.Application;
            internal class BadValidator : AbstractValidator<string>;
            internal sealed class DerivedValidator : BadValidator;
            internal static class Container
            {
                public sealed class HiddenValidator : AbstractValidator<string>;
            }
            """);
        good = workspace.Current.GetDocument(good.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(good.Project);
        var provider = new ApplicationConventionCodeFixProvider();
        var visibility = diagnostics.Single(diagnostic => diagnostic.Id == "PANAPP001" && diagnostic.Location.SourceTree!.FilePath == good.FilePath);
        var makePublic = (await ApplicationWorkspace.ActionsAsync(good, visibility, provider)).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(makePublic);

        var publicDocument = solution.GetDocument(good.Id)!;
        var sealing = (await ApplicationWorkspace.DiagnosticsAsync(publicDocument.Project))
            .Single(diagnostic => diagnostic.Id == "PANAPP018" && diagnostic.Location.SourceTree!.FilePath == good.FilePath);
        var seal = (await ApplicationWorkspace.ActionsAsync(publicDocument, sealing, provider)).ShouldHaveSingleItem();
        var fixedSolution = await ApplicationWorkspace.ApplyAsync(seal);

        (await ApplicationWorkspace.TextAsync(fixedSolution, good)).ShouldContain("public sealed class GoodValidator");
        foreach (var diagnostic in diagnostics.Where(diagnostic => diagnostic.Location.SourceTree!.FilePath == bad.FilePath
            && (diagnostic.Id == "PANAPP018" || diagnostic.GetMessage().Contains("HiddenValidator", StringComparison.Ordinal))))
        {
            (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(bad.Id)!, diagnostic, provider)).ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Host visibility opt-in makes generated validators public for internal models")]
    public async Task Generate_ExposesSortingValidator_When_HostVisibilityIsEnabled()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", true, "panixida_application.public_validators = true");
        var document = workspace.AddDocument(project, "ItemReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            internal sealed record ItemReadModel(int Id) : IReadModel;
            """);
        var compilation = await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var driver = CSharpGeneratorDriver.Create([new SortingValidatorGenerator().AsSourceGenerator()],
            optionsProvider: document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider);

        driver.RunGeneratorsAndUpdateCompilation(compilation!, out var generated, out var diagnostics, ApplicationWorkspace.CancellationToken);

        var validator = generated.GetTypeByMetadataName("Example.Application.ItemReadModelSortingValidator");
        validator.ShouldNotBeNull();
        validator.DeclaredAccessibility.ShouldBe(Accessibility.Public);
        validator.IsSealed.ShouldBeTrue();
        diagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static Document AddRepositoryConsumer(ApplicationWorkspace workspace, Project project, string prefix)
    {
        return workspace.AddDocument(project, "Consumer.cs", $$"""
            using PANiXiDA.Core.Application.Persistence;
            namespace {{prefix}}.Application;
            public interface I{{prefix}}ReadRepository : IReadRepository<System.Guid>;
            public sealed class Consumer(I{{prefix}}ReadRepository repo)
            {
                public object? Repo { get; } = repo;
            }
            """);
    }
}
