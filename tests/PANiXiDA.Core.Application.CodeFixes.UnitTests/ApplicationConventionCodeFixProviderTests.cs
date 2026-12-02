using System.Collections.Immutable;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;
using PANiXiDA.Core.Application.Tests.Shared;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed class ApplicationConventionCodeFixProviderTests
{
    [Fact(DisplayName = "Fix All ignores read-only source generator documents and edits normal source")]
    public async Task FixAll_WhenTheGeneratorEmitsAnInvalidValidator_ExcludesItsSyntaxTree()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.public_validators = true");
        var document = workspace.AddDocument(project, "ManualValidator.cs", """
            using FluentValidation;
            internal sealed class ManualValidator : AbstractValidator<int>;
            """);
        var withGenerator = document.Project.AddAnalyzerReference(new ValidatorGeneratorReference());
        document = withGenerator.GetDocument(document.Id)!;
        var generated = (await withGenerator.GetSourceGeneratedDocumentsAsync(ApplicationWorkspace.CancellationToken)).ShouldHaveSingleItem();
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(withGenerator);
        var generatedDiagnostic = diagnostics.Single(item => item.GetMessage().Contains("GeneratedValidator", StringComparison.Ordinal) && item.Id == "PAPPLICATION018");
        var provider = new ApplicationConventionCodeFixProvider();
        var context = new FixAllContext(document, provider, FixAllScope.Solution, null, provider.FixableDiagnosticIds,
            new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var generatedRoot = await generated.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var declaration = generatedRoot!.DescendantNodes().OfType<RecordDeclarationSyntax>().ShouldHaveSingleItem();
        var recordProvider = new RecordKeywordCodeFixProvider();
        var recordRule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(rule => rule.Id == "PAPPLICATION017");
        var recordDiagnostic = Diagnostic.Create(recordRule, declaration.ClassOrStructKeyword.GetLocation(), "GeneratedFilter");

        var actions = await ApplicationWorkspace.ActionsAsync(generated, generatedDiagnostic, provider);
        var recordActions = await ApplicationWorkspace.ActionsAsync(generated, recordDiagnostic, recordProvider);
        var fixAll = await provider.GetFixAllProvider().GetFixAsync(context);

        actions.ShouldBeEmpty();
        recordActions.ShouldBeEmpty();
        fixAll.ShouldNotBeNull();
        var solution = await ApplicationWorkspace.ApplyAsync(fixAll);
        (await ApplicationWorkspace.TextAsync(solution, document)).ShouldContain("public sealed class ManualValidator");
        (await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!)).ShouldAllBe(item => item.Properties.ContainsKey("GeneratedCode"));
    }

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

    [Fact(DisplayName = "A constructor parameter fix escapes a target name that is a C# keyword")]
    public async Task Fix_WhenRepositoryNameProducesAKeyword_EscapesTheNameAndItsReferences()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Consumer.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;
            public interface IClass : IReadRepository<System.Guid>;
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

    [Theory(DisplayName = "Fix All skips unsupported equivalence keys and diagnostics requiring manual changes")]
    [InlineData(null)]
    [InlineData("DifferentAction")]
    public async Task FixAll_WhenNoSafeEditExists_OffersNoAction(string? equivalenceKey)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "SampleFilter.cs", "public class SampleFilter;");
        var provider = new ApplicationConventionCodeFixProvider();
        provider.FixableDiagnosticIds.ShouldContain("PAPPLICATION005");
        var context = new FixAllContext(document, provider, FixAllScope.Document, equivalenceKey,
            provider.FixableDiagnosticIds, new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);

        action.ShouldBeNull();
    }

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

    [Fact(DisplayName = "Fix All applies multiple compatible changes to the same declaration")]
    public async Task FixAll_WhenReadModelNeedsSealingAndAMarker_AppliesBothChanges()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var safe = workspace.AddDocument(project, "ItemReadModel.cs", "public record ItemReadModel;");
        var manual = workspace.AddDocument(project, "LegacyReadModel.cs", "public class LegacyReadModel;");
        safe = workspace.Current.GetDocument(safe.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var context = new FixAllContext(safe, provider, FixAllScope.Solution, null, provider.FixableDiagnosticIds,
            new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        action.ShouldNotBeNull();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(solution, safe)).ShouldContain("public sealed record ItemReadModel :");
        (await ApplicationWorkspace.TextAsync(solution, safe)).ShouldContain(".IReadModel");
        (await ApplicationWorkspace.TextAsync(solution, manual)).ShouldBe("public class LegacyReadModel;");
        (await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!))
            .ShouldAllBe(item => item.Location.SourceTree!.FilePath == manual.FilePath);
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
        var repository = workspace.AddDocument(application, "People/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People;
            public interface IPersonReadRepository : IReadRepository<System.Guid>;
            public sealed class Consumer(IPersonReadRepository repo)
            {
                public object Repository { get; } = repo;
            }
            """);
        var usage = workspace.AddDocument(host, "Factory.cs", """
            using Example.Application.People;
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

        var repositoryText = await ApplicationWorkspace.TextAsync(solution, repository);
        repositoryText.ShouldContain("IPeopleReadRepository peopleReadRepository");
        repositoryText.ShouldContain("= peopleReadRepository;");
        (await ApplicationWorkspace.TextAsync(solution, usage)).ShouldContain("new(peopleReadRepository: repository)");
        (await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(application.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The read model marker is skipped when it would generate a colliding validator")]
    [InlineData("public sealed class Outer_ItemReadModelSortingValidator;")]
    [InlineData("public sealed record Outer_ItemReadModel : PANiXiDA.Core.Application.Querying.IReadModel;")]
    public async Task Fix_WhenAnotherTypeOwnsTheSortingValidatorName_LeavesTheReadModelUnchanged(string conflictingType)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Outer.cs", $$"""
            namespace Example.Application;
            public class Outer { public sealed record ItemReadModel(int Id); }
            {{conflictingType}}
            """);
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION004");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        actions.ShouldBeEmpty();
    }

    [Theory(DisplayName = "A read model rename preserves references to its generated sorting validator")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_WhenASortingValidatorHasBeenGenerated_OnlyRenamesUnreferencedModels(bool hasReference)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemReadModel.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public sealed record Item(int Id) : IReadModel;
            """);
        if (hasReference)
        {
            workspace.AddDocument(project, "Consumer.cs", """
                namespace Example.Application;
                public sealed class Consumer
                {
                    public object Create() => new ItemSortingValidator();
                }
                """);
        }
        var reference = new AnalyzerFileReference(typeof(SortingValidatorGenerator).Assembly.Location, new SortingAnalyzerLoader());
        var withGenerator = workspace.Current.GetProject(project.Id)!.AddAnalyzerReference(reference);
        document = withGenerator.GetDocument(document.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION003");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        if (hasReference)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            var compilation = await updated.GetProject(project.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
            compilation!.GetTypeByMetadataName("Example.Application.ItemReadModelSortingValidator").ShouldNotBeNull();
        }
    }

    [Theory(DisplayName = "Sealing inserts the modifier before partial and avoids declarations split across files")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_WhenRecordHasPartialDeclarations_RespectsDeclarationBoundaries(bool hasSecondDeclaration)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemFilter.cs", "public partial record ItemFilter;");
        if (hasSecondDeclaration)
        {
            workspace.AddDocument(project, "ItemFilter.Extra.cs", "public partial record ItemFilter { public int Value { get; init; } }");
        }
        document = workspace.Current.GetDocument(document.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        if (hasSecondDeclaration)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, document)).ShouldBe("public sealed partial record ItemFilter;");
        }
    }

    [Theory(DisplayName = "Record shape fixes stay manual when sealing would change the type contract")]
    [InlineData("public abstract record ItemFilter;")]
    [InlineData("public record struct ItemFilter;")]
    [InlineData("file record ItemFilter;")]
    [InlineData("public record ItemFilter { public virtual int Version => 1; }")]
    [InlineData("public record ItemFilter { protected int Version => 1; }")]
    public async Task Fix_WhenRecordCannotSafelyBeSealed_LeavesTheDeclarationForManualCorrection(string source)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemFilter.cs", source);
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        diagnostic.Id.ShouldBe("PAPPLICATION005");
        actions.ShouldBeEmpty();
    }

    [Theory(DisplayName = "A validator can be made public when every containing type is already public")]
    [InlineData("public", true)]
    [InlineData("internal", false)]
    public async Task Fix_WhenAValidatorIsNested_PublishesItOnlyInAPublicContainer(string containerVisibility, bool offersFix)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.public_validators = true");
        var document = workspace.AddDocument(project, "Container.cs", $$"""
            using FluentValidation;
            {{containerVisibility}} class Container
            {
                private sealed class ItemValidator : AbstractValidator<string>;
            }
            """);
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        diagnostic.Id.ShouldBe("PAPPLICATION001");
        if (offersFix)
        {
            var solution = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(solution, document)).ShouldContain("public sealed class ItemValidator");
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }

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

    [Theory(DisplayName = "Moving a containing namespace preserves the names of generated sorting validators")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_WhenAServiceContainsANestedReadModel_RejectsSortingNameConflicts(bool hasConflict)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.feature_layout = true");
        var service = workspace.AddDocument(project, "Items/Services/LookupService.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application.Legacy;
            public sealed class LookupService
            {
                public sealed record HitReadModel : IReadModel;
            }
            """);
        if (hasConflict)
        {
            workspace.AddDocument(project, "Existing.cs", """
                namespace Example.Application.Items.Services;
                public sealed class LookupService_HitReadModelSortingValidator;
                """);
        }
        service = workspace.Current.GetDocument(service.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(service.Project);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION010"
            && item.Properties["ExpectedNamespace"] == "Example.Application.Items.Services");
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(service, diagnostic, provider);

        if (hasConflict)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, service)).ShouldContain("namespace Example.Application.Items.Services;");
        }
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
            diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION004" && diagnostic.Location.SourceTree!.FilePath == good.FilePath),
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
        var application = workspace.AddProject("Example.Application", "panixida_application.abstractions = true");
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
        (await ApplicationWorkspace.DiagnosticsAsync(updated.GetProject(application.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A read model rename checks the sorting validator name before changing references")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_ChecksGeneratedSortingName_When_AReadModelIsRenamed(bool collision)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var possibleConflict = collision ? "public sealed class SampleReadModelSortingValidator;" : "";
        var document = workspace.AddDocument(project, "SampleReadModel.cs", $$"""
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public sealed record Sample : IReadModel;
            {{possibleConflict}}
            """);
        var caller = workspace.AddDocument(project, "Caller.cs", """
            namespace Example.Application;
            public static class Caller
            {
                public static Sample Create() => new();
            }
            """);
        document = workspace.Current.GetDocument(document.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).Single();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, new ApplicationConventionCodeFixProvider());

        diagnostic.Id.ShouldBe("PAPPLICATION003");
        if (collision)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, caller)).ShouldContain("SampleReadModel Create()");
        }
    }

    [Fact(DisplayName = "Validator visibility and sealing fixes preserve compilability and inheritance")]
    public async Task Fix_ChangesSafeModifiers_When_ValidatorHasNoAccessibilityOrInheritanceConflicts()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.public_validators = true");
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
        var visibility = diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION001" && diagnostic.Location.SourceTree!.FilePath == good.FilePath);
        var makePublic = (await ApplicationWorkspace.ActionsAsync(good, visibility, provider)).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(makePublic);

        var publicDocument = solution.GetDocument(good.Id)!;
        var sealing = (await ApplicationWorkspace.DiagnosticsAsync(publicDocument.Project))
            .Single(diagnostic => diagnostic.Id == "PAPPLICATION018" && diagnostic.Location.SourceTree!.FilePath == good.FilePath);
        var seal = (await ApplicationWorkspace.ActionsAsync(publicDocument, sealing, provider)).ShouldHaveSingleItem();
        var fixedSolution = await ApplicationWorkspace.ApplyAsync(seal);

        (await ApplicationWorkspace.TextAsync(fixedSolution, good)).ShouldContain("public sealed class GoodValidator");
        foreach (var diagnostic in diagnostics.Where(diagnostic => diagnostic.Location.SourceTree!.FilePath == bad.FilePath
            && (diagnostic.Id == "PAPPLICATION018" || diagnostic.GetMessage().Contains("HiddenValidator", StringComparison.Ordinal))))
        {
            (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(bad.Id)!, diagnostic, provider)).ShouldBeEmpty();
        }
    }

    [Theory(DisplayName = "Fix All respects the document and project boundaries for selected diagnostics")]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    public async Task FixAll_UpdatesOnlySelectedProjectsAndDocuments_When_ScopeIsNarrowerThanSolution(FixAllScope scope)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var otherProject = workspace.AddProject("Other.Application");
        var firstDocument = AddRepositoryConsumer(workspace, project, "Example");
        var secondDocument = workspace.AddDocument(project, "Second.cs", """
            namespace Example.Application;
            public sealed class Second(IExampleReadRepository repo)
            {
                public object Repository { get; } = repo;
            }
            """);
        var otherDocument = AddRepositoryConsumer(workspace, otherProject, "Other");
        firstDocument = workspace.Current.GetDocument(firstDocument.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var firstDiagnostic = (await ApplicationWorkspace.DiagnosticsAsync(firstDocument.Project))
            .Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == firstDocument.FilePath);
        var single = (await ApplicationWorkspace.ActionsAsync(firstDocument, firstDiagnostic, provider)).ShouldHaveSingleItem();
        var context = new FixAllContext(firstDocument, provider, scope, single.EquivalenceKey,
            ["PAPPLICATION015"], new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        action.ShouldNotBeNull();
        var updated = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(updated, firstDocument)).ShouldContain("= exampleReadRepository;");
        var expected = scope == FixAllScope.Project ? "= exampleReadRepository;" : "= repo;";
        (await ApplicationWorkspace.TextAsync(updated, secondDocument)).ShouldContain(expected);
        (await ApplicationWorkspace.TextAsync(updated, otherDocument)).ShouldContain("= repo;");
    }

    [Fact(DisplayName = "Renames and visibility changes stay manual when the compiler or target symbol conflicts")]
    public async Task Fix_LeavesDiagnosticsUnchanged_When_PublicationOrRenameWouldIntroduceConflicts()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.public_validators = true");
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
            var diagnostic = diagnostics.Single(candidate => candidate.Location.SourceTree!.FilePath == document.FilePath);
            (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(document.Id)!, diagnostic, provider)).ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Generated validator diagnostics are fixed in their generator")]
    public async Task Fix_LeavesGeneratedValidatorSourceUntouched_When_ItViolatesVisibilityAndSealing()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.public_validators = true");
        var document = workspace.AddDocument(project, "HiddenValidator.g.cs", """
            using FluentValidation;
            namespace Example.Application;
            internal class HiddenValidator : AbstractValidator<int>;
            """);
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);
        var provider = new ApplicationConventionCodeFixProvider();

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION001", "PAPPLICATION018"]);
        foreach (var diagnostic in diagnostics)
        {
            (await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider)).ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Record sealing is offered only when the record has no derived types")]
    public async Task Fix_SealsLeafRecords_When_TheirDeclarationIsOtherwiseValid()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var good = workspace.AddDocument(project, "SimpleFilter.cs", "public record SimpleFilter(string Name);");
        var bad = workspace.AddDocument(project, "BaseFilter.cs", """
            public record BaseFilter;
            public sealed record DerivedFilter : BaseFilter;
            """);
        good = workspace.Current.GetDocument(good.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(good.Project);
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(good,
            diagnostics.Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == good.FilePath), provider)).ShouldHaveSingleItem();
        var updated = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(updated, good)).ShouldContain("sealed record SimpleFilter");
        (await ApplicationWorkspace.ActionsAsync(bad,
            diagnostics.Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == bad.FilePath), provider)).ShouldBeEmpty();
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

    private sealed class ValidatorGeneratorReference : AnalyzerReference
    {
        private static readonly ImmutableArray<ISourceGenerator> Generators = [new ValidatorGenerator().AsSourceGenerator()];

        public override string? FullPath => null;

        public override object Id => typeof(ValidatorGenerator);

        public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzersForAllLanguages() => [];

        public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(string language) => [];

        public override ImmutableArray<ISourceGenerator> GetGeneratorsForAllLanguages() => Generators;

        public override ImmutableArray<ISourceGenerator> GetGenerators(string language) => Generators;
    }

    private sealed class ValidatorGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(static output => output.AddSource("GeneratedValidator.g.cs", """
                using FluentValidation;
                internal class GeneratedValidator : AbstractValidator<int>;
                public sealed record class GeneratedFilter;
                """));
        }
    }

    private sealed class SortingAnalyzerLoader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => typeof(SortingValidatorGenerator).Assembly;
    }
}
