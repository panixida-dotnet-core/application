using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Fact(DisplayName = "A generic validator can cover nullable reference arguments with a class constraint")]
    public async Task Analyze_WhenGenericValidatorAddsNullability_ReportsOnlyTheIncompatibleHandler()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "FindQuery.cs", """
            #nullable enable
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using FluentValidation;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed record FindQuery<T> : IQuery<Result<FileMetadata>>;
            public sealed class FindQueryValidator<T> : AbstractValidator<FindQuery<T?>> where T : class;
            public sealed class FindNamesHandler : IQueryHandler<FindQuery<string?>, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(FindQuery<string?> query, CancellationToken token) =>
                    throw new NotImplementedException();
            }
            public sealed class FindScoresHandler : IQueryHandler<FindQuery<int?>, Result<FileMetadata>>
            {
                public Task<Result<FileMetadata>> HandleAsync(FindQuery<int?> query, CancellationToken token) =>
                    throw new NotImplementedException();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var missingValidator = diagnostics.Single(item => item.Id == "PAPPLICATION016");
        missingValidator.GetMessage().ShouldContain("FindScoresHandler");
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
        workspace.AddDocument(project, "Items/Write/Select/SelectCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Select;
            public sealed record SelectCommand<TFirst, TSecond> : ICommand<Result>;
            """);
        workspace.AddDocument(project, "Items/Write/Select/SelectHandler.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Select;
            public sealed class SelectHandler<TItem, TKey> : ICommandHandler<SelectCommand<TItem, TKey>, Result>
            {
                public Task<Result> HandleAsync(SelectCommand<TItem, TKey> request, CancellationToken token) => throw new System.NotImplementedException();
            }
            public sealed class SelectClosedHandler : ICommandHandler<SelectCommand<int, string>, Result>
            {
                public Task<Result> HandleAsync(SelectCommand<int, string> request, CancellationToken token) => throw new System.NotImplementedException();
            }
            """);
        var document = workspace.AddDocument(project, "Items/Write/Select/SelectCommandValidator.cs", $$"""
            using FluentValidation;
            namespace Example.Application.Items.Write.Select;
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
        workspace.AddDocument(project, "Items/Read/Find/FindQuery.cs", """
            using System;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Read.Find;
            public sealed record FindQuery<T> : IQuery<Result<FileMetadata>> where T : class, IEquatable<T>, new();
            """);
        workspace.AddDocument(project, "Items/Read/Find/FindHandler.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.Application.Storage.Models;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Read.Find;
            public sealed class FindHandler<TValue> : IQueryHandler<FindQuery<TValue>, Result<FileMetadata>>
                where TValue : class, IEquatable<TValue>, new()
            {
                public Task<Result<FileMetadata>> HandleAsync(FindQuery<TValue> request, CancellationToken token) => throw new NotImplementedException();
            }
            """);
        var document = workspace.AddDocument(project, "Items/Read/Find/FindQueryValidator.cs", """
            using System;
            using FluentValidation;
            namespace Example.Application.Items.Read.Find;
            public sealed class FindQueryValidator<TItem> : AbstractValidator<FindQuery<TItem>>
                where TItem : class, IEquatable<TItem>, new();
            """);

        (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldBeEmpty();
    }
}
