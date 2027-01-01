using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed class ApplicationSymbols(Compilation compilation)
{
    internal const string CommandSuffix = "Command";
    internal const string QuerySuffix = "Query";

    private const string MediatorNamespace = ApplicationMetadataNames.MediatorNamespace;
    private const string CommandName = MediatorNamespace + ".Contracts.ICommand`1";
    private const string CommandHandlerName = MediatorNamespace + ".Handlers.ICommandHandler`2";
    private const string EventHandlerName = ApplicationMetadataNames.ApplicationNamespace + ".Messaging.EventBus.Handlers.IEventHandler`1";
    private const string ValidatorName = "FluentValidation.IValidator`1";
    private const string AbstractValidatorName = "FluentValidation.AbstractValidator`1";
    private const string FilterName = ApplicationMetadataNames.QueryingNamespace + ".Filtering.IFilter";
    private const string AggregateRootName = "PANiXiDA.Core.Domain.AggregateRoots.IAggregateRoot";
    private const string EntityName = "PANiXiDA.Core.Domain.Entities.IEntity";
    private const string WriteRepositoryName = "PANiXiDA.Core.Domain.Abstractions.IRepository`2";

    internal INamedTypeSymbol? CompilerGenerated { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.CompilerGeneratedAttribute);
    internal INamedTypeSymbol? Command { get; } = compilation.GetTypeByMetadataName(CommandName);
    internal INamedTypeSymbol? Query { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.Query);
    internal INamedTypeSymbol? CommandHandler { get; } = compilation.GetTypeByMetadataName(CommandHandlerName);
    internal INamedTypeSymbol? QueryHandler { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.QueryHandler);
    internal INamedTypeSymbol? EventHandler { get; } = compilation.GetTypeByMetadataName(EventHandlerName);
    internal INamedTypeSymbol? Validator { get; } = compilation.GetTypeByMetadataName(ValidatorName);
    internal INamedTypeSymbol? AbstractValidator { get; } = compilation.GetTypeByMetadataName(AbstractValidatorName);
    internal INamedTypeSymbol? SortingValidator { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.SortingParametersValidator);
    internal INamedTypeSymbol? ReadRepository { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.ReadRepository);
    internal INamedTypeSymbol? WriteRepository { get; } = compilation.GetTypeByMetadataName(WriteRepositoryName);
    internal INamedTypeSymbol? ReadModel { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.ReadModel);
    internal INamedTypeSymbol? Filter { get; } = compilation.GetTypeByMetadataName(FilterName);
    internal INamedTypeSymbol? AggregateRoot { get; } = compilation.GetTypeByMetadataName(AggregateRootName);
    internal INamedTypeSymbol? Entity { get; } = compilation.GetTypeByMetadataName(EntityName);

    internal static IEnumerable<INamedTypeSymbol> Contracts(ITypeSymbol type, INamedTypeSymbol? contract)
    {
        return type.AllInterfaces.Where(candidate => ApplicationSymbolFacts.Same(candidate.OriginalDefinition, contract));
    }

    internal static bool IsConcreteClass(INamedTypeSymbol type)
    {
        return type is { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false };
    }

    internal string? RequestSuffix(INamedTypeSymbol type)
    {
        if (Contracts(type, Command).Any())
        {
            return CommandSuffix;
        }

        return Contracts(type, Query).Any() ? QuerySuffix : null;
    }

    internal IEnumerable<INamedTypeSymbol> RequestHandlers(INamedTypeSymbol type)
    {
        return Contracts(type, CommandHandler).Concat(Contracts(type, QueryHandler));
    }

    internal bool IsSortingValidator(INamedTypeSymbol type)
    {
        return ApplicationSymbolFacts.BaseTypes(type).Any(candidate => ApplicationSymbolFacts.Same(candidate.OriginalDefinition, SortingValidator));
    }

    internal ITypeSymbol? SliceValidatorRequest(INamedTypeSymbol type)
    {
        return ApplicationSymbolFacts.BaseTypes(type)
            .FirstOrDefault(candidate => ApplicationSymbolFacts.Same(candidate.OriginalDefinition, AbstractValidator))?.TypeArguments[0];
    }
}
