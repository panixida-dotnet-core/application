using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Tests.Shared;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed class ApplicationArchitectureAnalyzerTests
{
    [Theory(DisplayName = "A read model without its role suffix gets a rename only in its intended file")]
    [InlineData("Item.cs", null)]
    [InlineData("ItemReadModel.cs", "ItemReadModel")]
    public async Task Analyze_WhenReadModelOmitsSuffix_UsesExpectedFileName(string path, string? expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, path, """
            using PANiXiDA.Core.Application.Querying;
            public sealed record Item : IReadModel;
            """);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION003");
        diagnostic.Properties["ExpectedName"].ShouldBe(expected);
    }

    [Fact(DisplayName = "Repository naming suggests the intended name and Abstractions namespace together")]
    public async Task Analyze_WhenTheFileIdentifiesAUniqueAggregate_OffersNameAndNamespace()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;
            public sealed class Person : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }
            """);
        var project = workspace.AddProject("Example.Application", "panixida_application.abstractions = true");
        workspace.AddReference(project, domain);
        var repository = workspace.AddDocument(project, "People/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Legacy;
            public interface IPersonReadRepository : IReadRepository<System.Guid>;
            """);
        workspace.AddDocument(project, "People/Abstractions/IExistingReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Legacy;
            public interface IExistingReadRepository : IReadRepository<System.Guid>;
            """);

        workspace.AddDocument(project, "Export/People/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Previous;
            public interface ILegacyPersonReadRepository : IReadRepository<System.Guid>;
            """);
        workspace.AddDocument(project, "Export/People/Abstractions/ILegacyReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Previous;
            public interface ILegacyReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(workspace.Current.GetProject(project.Id)!);

        var naming = diagnostics.Single(item => item.Id == "PAPPLICATION014" && item.Location.SourceTree!.FilePath == repository.FilePath);
        naming.Properties["ExpectedName"].ShouldBe("IPeopleReadRepository");
        naming.Properties["ExpectedNamespace"].ShouldBe("Example.Application.People.Abstractions");
        diagnostics.ShouldContain(item => item.Id == "PAPPLICATION013"
            && item.Properties["ExpectedNamespace"] == "Example.Application.People.Abstractions");
    }

    [Fact(DisplayName = "Repository location diagnostics respect the file name in the correct namespace")]
    public async Task Analyze_WhenRepositoryHasWrongFileName_ReportsItsLocation()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.abstractions = true");
        var repository = workspace.AddDocument(project, "Items/Abstractions/Unexpected.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public interface IItemsReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(repository.Project);

        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION013" && diagnostic.Properties["ExpectedNamespace"] == null);
    }

    [Fact(DisplayName = "Architecture rules share the Application diagnostic category and numbering")]
    public void SupportedDiagnostics_WhenAnalyzerIsLoaded_ExposeApplicationWarnings()
    {
        var analyzer = new ApplicationArchitectureAnalyzer();

        var rules = analyzer.SupportedDiagnostics;

        rules.Select(rule => rule.Id).Order().ShouldBe(Enumerable.Range(1, 18).Select(number => $"PAPPLICATION{number:D3}"));
        rules.ShouldAllBe(rule => rule.Category == "PApplication" && rule.DefaultSeverity == DiagnosticSeverity.Warning && rule.IsEnabledByDefault);
    }

    [Fact(DisplayName = "An Application assembly without the package contracts is left alone")]
    public async Task Analyze_WhenTheApplicationContractIsAbsent_DoesNotReportRules()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "SampleFilter.cs", "public class SampleFilter;");
        var references = document.Project.MetadataReferences
            .Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll");
        var withoutContracts = document.Project.WithMetadataReferences(references);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(withoutContracts);

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Implicit top-level program symbols do not hide diagnostics on explicit Application types")]
    public async Task Analyze_WhenApplicationHasTopLevelStatements_OnlyReportsExplicitTypes()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Program.cs", """
            System.Console.WriteLine("Ready");
            public class ItemFilter;
            """);
        var options = ((CSharpCompilationOptions)document.Project.CompilationOptions!).WithOutputKind(OutputKind.ConsoleApplication);
        var application = document.Project.WithCompilationOptions(options);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(application)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION005");
        diagnostic.GetMessage().ShouldContain("ItemFilter");
    }

    [Fact(DisplayName = "Generated validators are checked for visibility and sealing without applying source layout rules")]
    public async Task Analyze_WhenSourceIsGenerated_OnlyChecksConcreteGeneratedConventions()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.public_validators = true",
            "panixida_application.feature_layout = true");
        var document = workspace.AddDocument(project, "Code.g.cs", """
            using FluentValidation;
            namespace Example.Application;
            public sealed class Container
            {
                internal class HiddenValidator : AbstractValidator<string>;
                public sealed class VisibleValidator : AbstractValidator<string>;
            }
            public class GeneratedFilter;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(item => item.Id).Order().ShouldBe(["PAPPLICATION001", "PAPPLICATION018"]);
        diagnostics.ShouldAllBe(item => item.Properties.ContainsKey("GeneratedCode")
            && item.GetMessage().Contains("HiddenValidator", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "The Tactical Heroes sealed-record convention includes abstract read model and filter bases")]
    public async Task Analyze_WhenAnAbstractBaseImplementsAModelContract_ReportsTheRecordShape()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Models.cs", """
            using PANiXiDA.Core.Application.Querying;
            using PANiXiDA.Core.Application.Querying.Filtering;
            namespace Example.Application;
            public abstract record ModelBase : IReadModel;
            public sealed record ItemReadModel : ModelBase;
            public abstract record CriteriaBase : IFilter;
            public sealed record ItemsFilter : CriteriaBase;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Length.ShouldBe(2);
        diagnostics.ShouldAllBe(item => item.Id == "PAPPLICATION005");
        diagnostics.ShouldContain(item => item.GetMessage().Contains("ModelBase", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("CriteriaBase", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "Repository identifier rules highlight the invalid type in qualified contracts")]
    [InlineData("global::PANiXiDA.Core.Application.Persistence.IReadRepository", "Token")]
    [InlineData("Persistence::IReadRepository", "Token")]
    [InlineData("IBase", "IItemsReadRepository")]
    public async Task Analyze_WhenRepositoryIdentifierIsInvalid_HighlightsItsLocalDeclaration(string contract, string location)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var baseType = contract == "IBase" ? contract : contract + "<Token>";
        var document = workspace.AddDocument(project, "IItemsReadRepository.cs", $$"""
            using Persistence = PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;
            public readonly record struct Token(int Value);
            public interface IBase : Persistence::IReadRepository<Token>;
            public interface IItemsReadRepository : {{baseType}};
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var matching = diagnostics.Where(item => item.Id == "PAPPLICATION006").OrderBy(item => item.Location.SourceSpan.Start);
        var diagnostic = matching.Last();
        var text = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        text.ToString(diagnostic.Location.SourceSpan).ShouldBe(location);
    }

    [Fact(DisplayName = "Invalid repository identifiers are located in the part that declares the contract")]
    public async Task Analyze_WhenRepositoryIsPartial_HighlightsTheContractInItsDeclaringFile()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "IItemsReadRepository.cs", """
            namespace Example.Application;
            public partial interface IItemsReadRepository;
            """);
        var declaration = workspace.AddDocument(project, "IItemsReadRepository.Contract.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;
            public readonly record struct Token;
            public partial interface IItemsReadRepository : IReadRepository<Token>;
            """);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(declaration.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION006");
        diagnostic.Location.SourceTree!.FilePath.ShouldBe(declaration.FilePath);
        var text = await declaration.GetTextAsync(ApplicationWorkspace.CancellationToken);
        text.ToString(diagnostic.Location.SourceSpan).ShouldBe("Token");
    }

    [Fact(DisplayName = "Repository naming reports that the matching Domain assembly contains no aggregates")]
    public async Task Analyze_WhenARepositoryHasNoMatchingAggregate_LeavesItsNameForManualReview()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", "namespace Example.Domain; public readonly record struct Person;");
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "People/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION014");
        diagnostic.GetMessage().ShouldContain("has no aggregates");
        diagnostic.Properties["ExpectedName"].ShouldBeNull();
        diagnostic.Properties["ExpectedNamespace"].ShouldBeNull();
    }

    [Theory(DisplayName = "Repository location diagnostics offer a namespace when the path supplies an unambiguous target")]
    [InlineData("People/Abstractions/IPeopleReadRepository.cs", "Example.Application.People.Abstractions")]
    [InlineData("People/Abstractions/IOtherReadRepository.cs", null)]
    public async Task Analyze_WhenRepositoryIsMisplaced_UsesItsFileToDecideWhetherToOfferAMove(string path, string? expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.abstractions = true");
        var document = workspace.AddDocument(project, path, """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Single(item => item.Id == "PAPPLICATION013").Properties["ExpectedNamespace"].ShouldBe(expected);
    }

    [Theory(DisplayName = "Query diagnostics highlight the handler for an inherited result contract")]
    [InlineData("IInherited", "Evidence")]
    [InlineData("IQueryHandler<LoadQuery, Result<string>>", "Result<string>")]
    public async Task Analyze_WhenQueryResultIsUnsupported_ChoosesTheTypeArgumentOrHandlerLocation(string contract, string target)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Evidence.cs", $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed record LoadQuery : IQuery<Result<string>>;
            public interface IInherited : IQueryHandler<LoadQuery, Result<string>>;
            public sealed class Evidence : object, {{contract}}
            {
                public Task<Result<string>> HandleAsync(LoadQuery query, CancellationToken token) =>
                    Task.FromResult(Result.Success(string.Empty));
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION009");
        var text = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        text.ToString(diagnostic.Location.SourceSpan).ShouldBe(target);
    }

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

    [Fact(DisplayName = "A validator with a covariant constraint satisfies matching closed request handlers")]
    public async Task Analyze_WhenGenericValidatorUsesCovariance_ReportsOnlyTheIncompatibleHandler()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "FindQuery.cs", """
            using System;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using FluentValidation;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed record FindQuery<T> : IQuery<Result<FileMetadata>>;
            public sealed class FindQueryValidator<T> : AbstractValidator<FindQuery<T>> where T : IEnumerable<object>;
            public sealed class FindStringsHandler : IQueryHandler<FindQuery<List<string>>, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(FindQuery<List<string>> query, CancellationToken token) =>
                    throw new NotImplementedException();
            }
            public sealed class FindNumbersHandler : IQueryHandler<FindQuery<List<int>>, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(FindQuery<List<int>> query, CancellationToken token) =>
                    throw new NotImplementedException();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var missingValidator = diagnostics.Single(item => item.Id == "PAPPLICATION016");
        missingValidator.GetMessage().ShouldContain("FindNumbersHandler");
    }

    [Fact(DisplayName = "Unresolved request and repository identifiers do not produce secondary diagnostics")]
    public async Task Analyze_WhenAContractContainsMissingTypes_WaitsForTheCompiler()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Incomplete.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Persistence;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed class IncompleteHandler : IQueryHandler<MissingQuery, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(MissingQuery query, CancellationToken token) =>
                    Task.FromResult(Result.Success<FileMetadata>(null!));
            }
            public interface IIncompleteReadRepository : IReadRepository<MissingIdentifier>
            {
                bool Exists();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Repository diagnostics list plural aggregate names and check agreement with the feature folder")]
    public async Task Analyze_WhenValidRepositoryNameIsInAnotherFeatureFolder_ReportsTheLocationMismatch()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Aggregates.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;
            namespace Example.Domain;
            public abstract class Aggregate : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }
            public sealed class Person : Aggregate;
            public sealed class Item : Aggregate;
            """);
        var project = workspace.AddProject("Example.Application", "panixida_application.abstractions = true");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "Items/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People.Abstractions;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var naming = diagnostics.Single(item => item.Id == "PAPPLICATION014");
        naming.GetMessage().ShouldContain("IItemsReadRepository, IPeopleReadRepository");
        naming.Properties["ExpectedName"].ShouldBeNull();
        diagnostics.ShouldContain(item => item.Id == "PAPPLICATION013");
    }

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
            public sealed class GoodCollection : List<Guid>;
            public sealed class BadCollection : List<Guid> { public Token DomainValue { get; init; } }
            public interface IBaseInput { Token Value { get; } }
            public interface IDerivedInput : IBaseInput { int Page { get; } }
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
                ValueTask<string> BadText();
                Task<Guid> AcceptDomain(BadInput input);
                Task<Guid> AcceptCollection(GoodCollection allowed, BadCollection wrapped);
                Task<Guid> AcceptInheritedState(IDerivedInput inherited);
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

        diagnostics.Where(diagnostic => diagnostic.Id is "PAPPLICATION006" or "PAPPLICATION007" or "PAPPLICATION008" or "PAPPLICATION009")
            .GroupBy(diagnostic => diagnostic.Id).OrderBy(group => group.Key).ToDictionary(group => group.Key, group => group.Count())
            .ShouldBe(new Dictionary<string, int> { ["PAPPLICATION006"] = 1, ["PAPPLICATION007"] = 5, ["PAPPLICATION008"] = 5, ["PAPPLICATION009"] = 1 });
        diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION006").GetMessage().ShouldContain("Example.Domain.Token");
        diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION009").GetMessage().ShouldContain("Example.Domain.Token");
        diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("BadText", StringComparison.Ordinal)).GetMessage().ShouldContain("found 'string'");
        diagnostics.First(diagnostic => diagnostic.Id == "PAPPLICATION007").Location.SourceSpan.Length.ShouldBeGreaterThan(0);
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION007"
            && diagnostic.GetMessage().Contains("'inherited'", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("Example.Domain.Token", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION007"
            && diagnostic.GetMessage().Contains("'wrapped'", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("Example.Domain.Token", StringComparison.Ordinal));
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

    [Fact(DisplayName = "Repository contracts reject Domain enums and collections of identifiers")]
    public async Task Analyze_DistinguishesTypeOrigins_When_RepositoriesUseEnumsAndCollections()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Contracts.Domain");
        workspace.AddDocument(domain, "DomainTypes.cs", """
            using System;
            using System.Collections.Generic;
            namespace Contracts.Domain;
            public enum DomainId { None }
            public sealed class DomainIds : List<Guid>;
            """);
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "Repositories.cs", """
            using System;
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Contracts.Domain;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;

            public enum ReadId { None }
            public sealed class ReadIds : List<Guid>;
            public interface INullableReadIds : IEnumerable<Guid>, IEnumerable<Guid?>;
            public interface IMixedIds : IEnumerable<Guid>, IEnumerable<DomainId>;
            public interface IValidReadRepository : IReadRepository<ReadId>
            {
                Task<ReadId?> Find(ReadId id);
            }
            public interface IInvalidReadRepository : IReadRepository<DomainId>
            {
                Task<DomainId> Find(DomainId? id);
            }
            public interface ICollectionReadRepository : IReadRepository<Guid>
            {
                Task<ReadIds> Find();
                Task<INullableReadIds> FindNullableIds();
                Task<IMixedIds> FindMixedIds();
                Task<DomainIds> FindDomainIds();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(
            ["PAPPLICATION006", "PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("found 'Contracts.Domain.DomainId'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("found 'Contracts.Domain.DomainIds'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("FindMixedIds", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("found 'Contracts.Domain.DomainId'", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Repository naming honors the optional Abstractions layout")]
    public async Task Analyze_AcceptsAggregateFeatureWithoutAbstractions_When_LayoutIsDisabled()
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
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "People/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Injected concrete repositories keep their type name and interfaces can omit a conventional prefix")]
    public async Task Analyze_PreservesInitialLetter_When_RepositoryTypeHasNoInterfacePrefix()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Consumer.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;
            public interface ItemsRepository : IReadRepository<Guid>;
            public sealed class OrdersReadRepository : IReadRepository<Guid>
            {
                public Task<bool> ExistsByIdAsync(Guid id, CancellationToken token) => Task.FromResult(false);
                public Task<bool> AnyAsync(CancellationToken token) => Task.FromResult(false);
            }
            public sealed class Correct(OrdersReadRepository ordersReadRepository, ItemsRepository itemsRepository)
            {
                public object Orders { get; } = ordersReadRepository;
                public object Items { get; } = itemsRepository;
            }
            public sealed class Incorrect(OrdersReadRepository repo)
            {
                public object Orders { get; } = repo;
            }
            """);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION015");
        diagnostic.GetMessage().ShouldContain("'ordersReadRepository'");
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

    [Fact(DisplayName = "Malformed or unresolved read contracts do not hide separate incompatible state")]
    public async Task Analyze_SkipsUnresolvedTypesAndReportsInheritedFields_When_SourceIsIncomplete()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Queries.cs", """
            using System;
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Persistence;
            using PANiXiDA.Core.Application.Querying;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public record struct WrongFilter;
            public sealed record ListedReadModel : IReadModel;
            public abstract class BaseInput
            {
                public Uri Disallowed = new Uri("https://example.com");
                private Uri? Private;
            }
            public sealed class Input : BaseInput;
            public sealed class EmptyInput;
            public interface IExampleReadRepository : IReadRepository<Guid>
            {
                ListedReadModel Find(Input input, EmptyInput empty, MissingType ignored);
                ValueTask<bool> Wrong();
            }
            public sealed record SampleQuery : IQuery<Result<IQuery<Result<FileMetadata>>>>;
            public sealed class SampleHandler : IQueryHandler<SampleQuery, Result<IQuery<Result<FileMetadata>>>>
            {
                public Task<Result<IQuery<Result<FileMetadata>>>> HandleAsync(SampleQuery request, System.Threading.CancellationToken token) => throw new NotImplementedException();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var invalidInputs = diagnostics.Where(diagnostic => diagnostic.Id == "PAPPLICATION007").Select(diagnostic => diagnostic.GetMessage()).ToArray();
        invalidInputs.Length.ShouldBe(2);
        invalidInputs.ShouldContain(message => message.Contains("'input'", StringComparison.Ordinal) && message.Contains("System.Uri", StringComparison.Ordinal));
        invalidInputs.ShouldContain(message => message.Contains("'empty'", StringComparison.Ordinal) && message.Contains("EmptyInput", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION005");
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008");
        diagnostics.ShouldNotContain(diagnostic => diagnostic.Id == "PAPPLICATION009" || diagnostic.Id == "AD0001");
    }

    [Fact(DisplayName = "Repository contracts distinguish nullable parameters, scalar arrays and unsupported result wrappers")]
    public async Task Analyze_DistinguishesOptionalScalarsAndCollections_When_RepositoryUsesWrappedTypes()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Contracts.cs", """
            using System;
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Persistence;
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application;
            public readonly record struct OptionalPage(int Size, DateTime Updated, nint Offset, nuint Length);
            public sealed record ExampleReadModel(string Name) : IReadModel;
            public interface IExampleReadRepository : IReadRepository<Guid>
            {
                Task<Guid?[]> Find(OptionalPage? options, List<Guid> ids, DateOnly day, CancellationToken token);
                ValueTask<ExampleReadModel> FindModel(object badInput);
                Task<List<List<Guid>>> NestedIdentifiers();
                Task<bool[]> Predicates();
                Dictionary<Guid, Guid> Dictionary();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION007").GetMessage().ShouldContain("'badInput'");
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

    [Theory(DisplayName = "Repository diagnostics locate inherited contracts in the Application source")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Analyze_ReportsMetadataMemberOnTheRepository_When_TheOriginalDeclarationIsOutsideTheProject(bool useMetadata)
    {
        using var workspace = new ApplicationWorkspace();
        var infrastructure = workspace.AddProject("Example.Legacy");
        workspace.AddDocument(infrastructure, "StoredMethods.cs", """
            namespace Example.Legacy;
            public interface IStoredMethods
            {
                string Read(object input);
                object Unsupported { get; }
                private string Hidden() => "";
                public static string Utilities() => "";
            }
            """);
        var project = workspace.AddProject("Example.Application");
        if (!useMetadata)
        {
            workspace.AddReference(project, infrastructure);
        }
        var repository = workspace.AddDocument(project, "IReadItems.cs", """
            using Example.Legacy;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;
            public interface IReadItems : IReadRepository<System.Guid>, IStoredMethods;
            """);

        var target = repository.Project;
        if (useMetadata)
        {
            using var image = new MemoryStream();
            var compilation = await workspace.Current.GetProject(infrastructure.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
            compilation!.Emit(image, cancellationToken: ApplicationWorkspace.CancellationToken).Success.ShouldBeTrue();
            target = target.AddMetadataReference(MetadataReference.CreateFromImage(image.ToArray()));
        }

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(target);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Location.SourceTree!.FilePath == repository.FilePath);
    }

    [Fact(DisplayName = "Abstract requests and derived request interfaces do not need their own use case parts")]
    public async Task Analyze_RequiresParticipantsOnlyForConcreteRequests_When_RequestsShareAnAbstraction()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "ISharedQuery.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public interface ISharedQuery : IQuery<Result<FileMetadata>>;
            """);
        workspace.AddDocument(project, "BaseQuery.cs", """
            namespace Example.Application;
            public abstract record BaseQuery : ISharedQuery;
            """);
        workspace.AddDocument(project, "GetQuery.cs", """
            namespace Example.Application;
            public sealed record GetQuery : BaseQuery;
            """);
        workspace.AddDocument(project, "GetHandler.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed class GetHandler : IQueryHandler<GetQuery, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(GetQuery request, CancellationToken cancellationToken) => throw new NotImplementedException();
            }
            """);
        var document = workspace.AddDocument(project, "GetQueryValidator.cs", """
            using FluentValidation;
            namespace Example.Application;
            public sealed class GetQueryValidator : AbstractValidator<GetQuery>;
            """);

        (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Read repository properties and indexers validate public instance inputs and results")]
    public async Task Analyze_ValidatesAccessors_When_RepositoryInheritsPropertiesAndIndexers()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Contracts.Domain");
        workspace.AddDocument(domain, "DomainValue.cs", "namespace Contracts.Domain; public sealed class DomainValue;");
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "IItemsReadRepository.cs", """
            using System;
            using Contracts.Domain;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;

            public interface IItemsReadRepository : IReadRepository<Guid>, IInheritedProperties
            {
                Guid CurrentId { get; }
                static DomainValue Ignored => new();
            }

            public interface IInheritedProperties
            {
                DomainValue Current { get; }
                Guid this[DomainValue lookup] { get; }
                DomainValue WriteOnly { set; }
                Guid this[int index] { get; }
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("Current", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("WriteOnly", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("found 'void'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION007"
            && diagnostic.GetMessage().Contains("Parameter 'lookup'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION007"
            && diagnostic.GetMessage().Contains("Parameter 'value'", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("WriteOnly", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Repository event accessors are checked as public instance contracts")]
    public async Task Analyze_ReportsInputAndResultViolations_When_RepositoryDeclaresAnEvent()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "IItemsReadRepository.cs", """
            using System;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;
            public interface IItemsReadRepository : IReadRepository<Guid>
            {
                event Action Changed;
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("Changed", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "Architecture diagnostics are warnings by default in Application assemblies")]
    [InlineData("Example.Application", true)]
    [InlineData("Example.Domain", false)]
    public async Task Analyze_UsesDefaultAssemblyScope_When_NoConventionOptionsAreConfigured(string assemblyName, bool analyzes)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(assemblyName);
        var document = workspace.AddDocument(project, "BadFilter.cs", "public class BadFilter;");

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        if (analyzes)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Id.ShouldBe("PAPPLICATION005");
            diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Local use case participants must have a single handler and validator")]
    public async Task Analyze_ReportsMissingOrDuplicateParts_When_RequestsAreDeclared()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application", "panixida_application.public_validators = true");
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

    [Theory(DisplayName = "Generic participants cover requests only when their arguments and constraints are compatible")]
    [InlineData("SelectCommand<TValue, TKey>", "", true, 0)]
    [InlineData("SelectCommand<TKey, TValue>", "", true, 0)]
    [InlineData("SelectCommand<TValue, TValue>", "", false, 2)]
    [InlineData("SelectCommand<int, string>", "", false, 1)]
    [InlineData("SelectCommand<TValue, TKey>", "where TValue : struct", false, 1)]
    [InlineData("SelectCommand<TValue, TKey>", "where TValue : class", false, 2)]
    public async Task Analyze_MatchesGenericParticipantsByContract_When_RequestConstructionsDiffer(
        string validatorRequest, string constraints, bool valid, int missingValidators)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "SelectCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed record SelectCommand<TFirst, TSecond> : ICommand<Result>;
            """);
        workspace.AddDocument(project, "SelectHandler.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed class SelectHandler<TItem, TKey> : ICommandHandler<SelectCommand<TItem, TKey>, Result>
            {
                public Task<Result> HandleAsync(SelectCommand<TItem, TKey> request, CancellationToken token) => throw new System.NotImplementedException();
            }
            public sealed class SelectClosedHandler : ICommandHandler<SelectCommand<int, string>, Result>
            {
                public Task<Result> HandleAsync(SelectCommand<int, string> request, CancellationToken token) => throw new System.NotImplementedException();
            }
            """);
        var document = workspace.AddDocument(project, "SelectCommandValidator.cs", $$"""
            using FluentValidation;
            namespace Example.Application;
            public sealed class SelectCommandValidator<TValue, TKey> : AbstractValidator<{{validatorRequest}}>{{(constraints.Length > 0 ? " " + constraints : "")}};
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Count(diagnostic => diagnostic.Id == "PAPPLICATION016").ShouldBe(missingValidators);
        if (valid)
        {
            diagnostics.ShouldBeEmpty();
        }
        else
        {
            var participant = diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION011");
            participant.GetMessage().ShouldContain("exactly one validator; found 0");
        }
    }

    [Fact(DisplayName = "Equivalent named constraints are matched after generic type parameters are substituted")]
    public async Task Analyze_MatchesGenericParticipants_When_TheyUseEquivalentNamedConstraints()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "FindQuery.cs", """
            using System;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed record FindQuery<T> : IQuery<Result<FileMetadata>> where T : class, IEquatable<T>, new();
            """);
        workspace.AddDocument(project, "FindHandler.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed class FindHandler<TValue> : IQueryHandler<FindQuery<TValue>, Result<FileMetadata>>
                where TValue : class, IEquatable<TValue>, new()
            {
                public Task<Result<FileMetadata>> HandleAsync(FindQuery<TValue> request, CancellationToken token) => throw new NotImplementedException();
            }
            """);
        var document = workspace.AddDocument(project, "FindQueryValidator.cs", """
            using System;
            using FluentValidation;
            namespace Example.Application;
            public sealed class FindQueryValidator<TItem> : AbstractValidator<FindQuery<TItem>>
                where TItem : class, IEquatable<TItem>, new();
            """);

        (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldBeEmpty();
    }
}
