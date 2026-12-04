using Microsoft.CodeAnalysis;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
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

        diagnostics.Select(diagnostic => diagnostic.Id).Where(id => id is "PAPPLICATION006" or "PAPPLICATION007" or "PAPPLICATION008")
            .Order().ShouldBe(
            ["PAPPLICATION006", "PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("found 'Contracts.Domain.DomainId'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("found 'Contracts.Domain.DomainIds'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("FindMixedIds", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("found 'Contracts.Domain.DomainId'", StringComparison.Ordinal));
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

        diagnostics.Select(diagnostic => diagnostic.Id).Where(id => id is "PAPPLICATION006" or "PAPPLICATION007" or "PAPPLICATION008")
            .Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION007").GetMessage().ShouldContain("'badInput'");
    }
}
