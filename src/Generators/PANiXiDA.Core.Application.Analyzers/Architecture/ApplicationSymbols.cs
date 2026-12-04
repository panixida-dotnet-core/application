using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed class ApplicationSymbols(Compilation compilation)
{
    internal const string DomainSuffix = ".Domain";
    internal const string CommandSuffix = "Command";
    internal const string QuerySuffix = "Query";

    private const string MediatorNamespace = ApplicationMetadataNames.ApplicationNamespace + ".Messaging.Mediator";
    private const string CommandName = MediatorNamespace + ".Contracts.ICommand`1";
    private const string QueryName = MediatorNamespace + ".Contracts.IQuery`1";
    private const string CommandHandlerName = MediatorNamespace + ".Handlers.ICommandHandler`2";
    private const string QueryHandlerName = MediatorNamespace + ".Handlers.IQueryHandler`2";
    private const string EventHandlerName = ApplicationMetadataNames.ApplicationNamespace + ".Messaging.EventBus.Handlers.IEventHandler`1";
    private const string ValidatorName = "FluentValidation.IValidator`1";
    private const string AbstractValidatorName = "FluentValidation.AbstractValidator`1";
    private const string FilterName = ApplicationMetadataNames.QueryingNamespace + ".Filtering.IFilter";
    private const string AggregateRootName = "PANiXiDA.Core.Domain.AggregateRoots.IAggregateRoot";

    internal INamedTypeSymbol? Command { get; } = compilation.GetTypeByMetadataName(CommandName);
    internal INamedTypeSymbol? Query { get; } = compilation.GetTypeByMetadataName(QueryName);
    internal INamedTypeSymbol? CommandHandler { get; } = compilation.GetTypeByMetadataName(CommandHandlerName);
    internal INamedTypeSymbol? QueryHandler { get; } = compilation.GetTypeByMetadataName(QueryHandlerName);
    internal INamedTypeSymbol? EventHandler { get; } = compilation.GetTypeByMetadataName(EventHandlerName);
    internal INamedTypeSymbol? Validator { get; } = compilation.GetTypeByMetadataName(ValidatorName);
    internal INamedTypeSymbol? AbstractValidator { get; } = compilation.GetTypeByMetadataName(AbstractValidatorName);
    internal INamedTypeSymbol? SortingValidator { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.SortingParametersValidator);
    internal INamedTypeSymbol? ReadRepository { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.ReadRepository);
    internal INamedTypeSymbol? ReadModel { get; } = compilation.GetTypeByMetadataName(ApplicationMetadataNames.ReadModel);
    internal INamedTypeSymbol? Filter { get; } = compilation.GetTypeByMetadataName(FilterName);
    internal INamedTypeSymbol? AggregateRoot { get; } = compilation.GetTypeByMetadataName(AggregateRootName);

    internal static bool IsApplication(IAssemblySymbol? assembly)
    {
        return assembly?.Name.EndsWith(ApplicationConventions.ApplicationSuffix, StringComparison.Ordinal) == true;
    }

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

    internal bool IsSliceValidator(INamedTypeSymbol type)
    {
        return ApplicationSymbolFacts.BaseTypes(type).Any(candidate => ApplicationSymbolFacts.Same(candidate.OriginalDefinition, AbstractValidator));
    }
}
