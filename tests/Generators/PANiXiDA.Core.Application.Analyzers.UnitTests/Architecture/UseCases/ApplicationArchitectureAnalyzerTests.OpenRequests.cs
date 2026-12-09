using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    private const string OpenValidatorId = "PAPPLICATION025";

    private const string HandlerSource = """
        #nullable enable
        using System.Threading;
        using System.Threading.Tasks;
        using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
        using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
        using PANiXiDA.Core.ResultPattern;

        namespace Example.Application.Items.Write.Save;

        public sealed record SaveCommand<T>(T Value) : ICommand<Result>;
        public sealed class SaveHandler<TKey> : ICommandHandler<SaveCommand<TKey>, Result> where TKey : class
        {
            public Task<Result> HandleAsync(SaveCommand<TKey> request, CancellationToken token) => Task.FromResult(Result.Success());
        }
        """;

    [Theory(DisplayName = "Independent handler and validator parameters are matched by substitution and constraints")]
    [InlineData("TValue", "where TValue : class", true)]
    [InlineData("TValue", "", true)]
    [InlineData("TValue", "where TValue : struct", false)]
    [InlineData("TValue, TUnused", "where TValue : class", false)]
    [InlineData("TValue", "where TValue : class, System.IComparable<TValue>", false)]
    public async Task Analyze_OpenRequestMatchesOnlyApplicableGenericValidators(string typeParameters, string constraints, bool matches)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Write/Save/SaveHandler.cs", HandlerSource);
        var document = workspace.AddDocument(project, "Items/Write/Save/SaveCommandValidator.cs", $$"""
            using FluentValidation;
            namespace Example.Application.Items.Write.Save;

            public sealed class SaveCommandValidator<{{typeParameters}}> : AbstractValidator<SaveCommand<TValue>> {{constraints}};
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Count(diagnostic => diagnostic.Id == OpenValidatorId).ShouldBe(matches ? 0 : 1);
    }

    [Fact(DisplayName = "An applicable validator in another Application assembly does not cover the handler")]
    public async Task Analyze_RequiresTheValidatorInTheHandlerAssembly()
    {
        using var workspace = new ApplicationWorkspace();
        var contracts = workspace.AddProject("Messages.Contracts");
        workspace.AddDocument(contracts, "SaveCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Save;

            public sealed record SaveCommand<T>(T Value) : ICommand<Result>;
            """);
        var validation = workspace.AddProject("Other.Application");
        workspace.AddReference(validation, contracts);
        workspace.AddDocument(validation, "SaveCommandValidator.cs", """
            using FluentValidation;
            using Example.Application.Items.Write.Save;
            namespace Other.Application;

            public sealed class SaveCommandValidator<T> : AbstractValidator<SaveCommand<T>>;
            """);
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, contracts);
        workspace.AddReference(project, validation);
        var document = workspace.AddDocument(project, "Items/Write/Save/SaveHandler.cs",
            HandlerSource.Replace("public sealed record SaveCommand<T>(T Value) : ICommand<Result>;", "", StringComparison.Ordinal));

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Single(diagnostic => diagnostic.Id == OpenValidatorId).GetMessage().ShouldContain("SaveHandler<TKey>");
    }

    [Fact(DisplayName = "Closed and ordinary requests and event handlers are outside the open-request rule")]
    public async Task Analyze_ReportsOnlyNamespacedConcreteCommandAndQueryHandlersWithOpenRequests()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Handlers.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.EventBus.Handlers;
            using PANiXiDA.Core.Domain.DomainEvents;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;

            public sealed class GlobalHandler<T> : ICommandHandler<Example.Application.SaveCommand<T>, Result>
            {
                public Task<Result> HandleAsync(Example.Application.SaveCommand<T> request, CancellationToken token) => throw null!;
            }

            namespace Example.Application
            {
                public sealed record SaveCommand<T> : ICommand<Result>;
                public sealed record PlainCommand : ICommand<Result>;
                public sealed record LoadQuery<T> : IQuery<Result<int>>;

                public sealed class ClosedHandler<T> : ICommandHandler<SaveCommand<string>, Result>
                {
                    public Task<Result> HandleAsync(SaveCommand<string> request, CancellationToken token) => throw null!;
                }

                public sealed class PlainHandler<T> : ICommandHandler<PlainCommand, Result>
                {
                    public Task<Result> HandleAsync(PlainCommand request, CancellationToken token) => throw null!;
                }

                public abstract class AbstractHandler<T> : ICommandHandler<SaveCommand<T>, Result>
                {
                    public abstract Task<Result> HandleAsync(SaveCommand<T> request, CancellationToken token);
                }

                public sealed class EventHandler<T> : IEventHandler<T> where T : DomainEvent
                {
                    public Task HandleAsync(T @event, CancellationToken token) => Task.CompletedTask;
                }

                public sealed class OpenHandler<T> : IQueryHandler<LoadQuery<T[]>, Result<int>>
                {
                    public Task<Result<int>> HandleAsync(LoadQuery<T[]> request, CancellationToken token) => throw null!;
                }
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Single(diagnostic => diagnostic.Id == OpenValidatorId).GetMessage().ShouldContain("OpenHandler<T>");
    }

    [Fact(DisplayName = "Global, abstract, and sorting validators do not cover an open request")]
    public async Task Analyze_ExcludesValidatorsOutsideTheConventionScope()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Write/Save/SaveHandler.cs", HandlerSource);
        var document = workspace.AddDocument(project, "Validators.cs", """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Example.Application.Items.Write.Save;
            using FluentValidation;
            using FluentValidation.Results;
            using PANiXiDA.Core.Application.Querying.Sorting;

            public sealed class GlobalValidator<T> : AbstractValidator<SaveCommand<T>>;

            namespace Example.Application
            {
                public abstract class AbstractValidatorForRequest<T> : AbstractValidator<SaveCommand<T>>;

                public sealed class SortValidator<T> : SortingParametersValidator, IValidator<SaveCommand<T>>
                {
                    public SortValidator() : base(new HashSet<string>()) { }
                    public ValidationResult Validate(SaveCommand<T> request) => new();
                    public Task<ValidationResult> ValidateAsync(SaveCommand<T> request, CancellationToken token) => Task.FromResult(new ValidationResult());
                }
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Single(diagnostic => diagnostic.Id == OpenValidatorId).GetMessage().ShouldContain("SaveHandler<TKey>");
    }

    [Theory(DisplayName = "Open request coverage follows containing type arguments and type-parameter request contracts")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Analyze_UsesTheOpenContainingTypeAndDirectGenericRequest(bool hasValidator)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Nested.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using FluentValidation;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;

            namespace Example.Application;

            public abstract class Requests<T>
            {
                public sealed record SaveCommand : ICommand<Result>;
            }

            public sealed class SaveHandler<TRequest> : ICommandHandler<TRequest, Result> where TRequest : ICommand<Result>
            {
                public Task<Result> HandleAsync(TRequest request, CancellationToken token) => throw null!;
            }

            public sealed class NestedHandler<T> : ICommandHandler<Requests<T>.SaveCommand, Result>
            {
                public Task<Result> HandleAsync(Requests<T>.SaveCommand request, CancellationToken token) => throw null!;
            }
            """ + (hasValidator ? """
            public sealed class RequestValidator<TValue> : AbstractValidator<TValue> where TValue : ICommand<Result>;
            """ : ""));

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Count(diagnostic => diagnostic.Id == OpenValidatorId).ShouldBe(hasValidator ? 0 : 2);
    }
}
