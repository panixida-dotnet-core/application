using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal sealed class ApplicationSymbols(Compilation compilation)
{
    internal const string ReadModelName = ApplicationMetadataNames.ReadModel;
    internal const string ReadRepositoryName = ApplicationMetadataNames.ApplicationNamespace + ".Persistence.IReadRepository`1";
    internal const string GlobalNamespacePrefix = ApplicationMetadataNames.GlobalNamespacePrefix;
    internal const string ApplicationSuffix = ".Application";
    internal const string DomainSuffix = ".Domain";
    internal const string CommandSuffix = "Command";
    internal const string QuerySuffix = "Query";
    internal const char InterfacePrefix = 'I';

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
    internal INamedTypeSymbol? ReadRepository { get; } = compilation.GetTypeByMetadataName(ReadRepositoryName);
    internal INamedTypeSymbol? ReadModel { get; } = compilation.GetTypeByMetadataName(ReadModelName);
    internal INamedTypeSymbol? Filter { get; } = compilation.GetTypeByMetadataName(FilterName);
    internal INamedTypeSymbol? AggregateRoot { get; } = compilation.GetTypeByMetadataName(AggregateRootName);

    internal static bool IsApplication(IAssemblySymbol? assembly)
    {
        return assembly?.Name.EndsWith(ApplicationSuffix, StringComparison.Ordinal) == true;
    }

    internal static bool Same(ITypeSymbol? left, ITypeSymbol? right)
    {
        return left is not null && SymbolEqualityComparer.Default.Equals(left, right);
    }

    internal static bool Implements(ITypeSymbol type, INamedTypeSymbol? contract)
    {
        return Same(type.OriginalDefinition, contract) || type.AllInterfaces.Any(candidate => Same(candidate.OriginalDefinition, contract));
    }

    internal static IEnumerable<INamedTypeSymbol> Contracts(ITypeSymbol type, INamedTypeSymbol? contract)
    {
        return type.AllInterfaces.Where(candidate => Same(candidate.OriginalDefinition, contract));
    }

    internal static IEnumerable<INamedTypeSymbol> BaseTypes(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    internal static bool IsConcreteClass(INamedTypeSymbol type)
    {
        return type is { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false };
    }

    internal static bool IsPublic(INamedTypeSymbol type)
    {
        return ApplicationConventions.IsPublic(type);
    }

    internal static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol container, CancellationToken cancellationToken)
    {
        foreach (var member in container.GetMembers())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (member is INamedTypeSymbol type)
            {
                yield return type;
            }

            if (member is INamespaceOrTypeSymbol child)
            {
                foreach (var nested in Types(child, cancellationToken))
                {
                    yield return nested;
                }
            }
        }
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
        return BaseTypes(type).Any(candidate => Same(candidate.OriginalDefinition, SortingValidator));
    }

    internal bool IsSliceValidator(INamedTypeSymbol type)
    {
        return BaseTypes(type).Any(candidate => Same(candidate.OriginalDefinition, AbstractValidator));
    }

    internal static string? RepositoryParameterName(ITypeSymbol type)
    {
        var name = type.Name;
        if (name.Length == 0)
        {
            return null;
        }

        var start = type.TypeKind == TypeKind.Interface && name.Length > 1 && name[0] == InterfacePrefix && char.IsUpper(name[1]) ? 1 : 0;
        return char.ToLowerInvariant(name[start]) + name.Substring(start + 1);
    }
}
