using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Application.Generators.Architecture;

internal sealed class ApplicationSymbols(Compilation compilation)
{
    internal const string CoreAssembly = "PANiXiDA.Core.Application";
    internal const string ApplicationSuffix = ".Application";
    internal const string ReadModelName = CoreAssembly + ".Querying.IReadModel";
    internal const string SortingValidatorName = CoreAssembly + ".Querying.Sorting.SortingParametersValidator";
    internal const string ArchitectureOption = "panixida_application.architecture";
    internal const string PublicValidatorsOption = "panixida_application.public_validators";
    internal const string FeatureLayoutOption = "panixida_application.feature_layout";
    internal const string AbstractionsOption = "panixida_application.abstractions";

    internal INamedTypeSymbol? Command { get; } = compilation.GetTypeByMetadataName(CoreAssembly + ".Messaging.Mediator.Contracts.ICommand`1");
    internal INamedTypeSymbol? Query { get; } = compilation.GetTypeByMetadataName(CoreAssembly + ".Messaging.Mediator.Contracts.IQuery`1");
    internal INamedTypeSymbol? CommandHandler { get; } = compilation.GetTypeByMetadataName(CoreAssembly + ".Messaging.Mediator.Handlers.ICommandHandler`2");
    internal INamedTypeSymbol? QueryHandler { get; } = compilation.GetTypeByMetadataName(CoreAssembly + ".Messaging.Mediator.Handlers.IQueryHandler`2");
    internal INamedTypeSymbol? EventHandler { get; } = compilation.GetTypeByMetadataName(CoreAssembly + ".Messaging.EventBus.Handlers.IEventHandler`1");
    internal INamedTypeSymbol? Validator { get; } = compilation.GetTypeByMetadataName("FluentValidation.IValidator`1");
    internal INamedTypeSymbol? AbstractValidator { get; } = compilation.GetTypeByMetadataName("FluentValidation.AbstractValidator`1");
    internal INamedTypeSymbol? SortingValidator { get; } = compilation.GetTypeByMetadataName(SortingValidatorName);
    internal INamedTypeSymbol? ReadRepository { get; } = compilation.GetTypeByMetadataName(CoreAssembly + ".Persistence.IReadRepository`1");
    internal INamedTypeSymbol? ReadModel { get; } = compilation.GetTypeByMetadataName(ReadModelName);
    internal INamedTypeSymbol? Filter { get; } = compilation.GetTypeByMetadataName(CoreAssembly + ".Querying.Filtering.IFilter");
    internal INamedTypeSymbol? AggregateRoot { get; } = compilation.GetTypeByMetadataName("PANiXiDA.Core.Domain.AggregateRoots.IAggregateRoot");

    internal static bool Enabled(AnalyzerConfigOptions options, string name)
    {
        return options.TryGetValue(name, out var value) && bool.TryParse(value, out var enabled) && enabled;
    }

    internal static bool IsApplication(IAssemblySymbol? assembly)
    {
        return assembly?.Name.EndsWith(ApplicationSuffix, StringComparison.Ordinal) == true;
    }

    internal static bool Same(ITypeSymbol? left, ITypeSymbol? right)
    {
        return left is not null && right is not null && SymbolEqualityComparer.Default.Equals(left, right);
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
        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility != Accessibility.Public || current.IsFileLocal)
            {
                return false;
            }
        }

        return true;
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
            return "Command";
        }

        return Contracts(type, Query).Any() ? "Query" : null;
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

        var start = type.TypeKind == TypeKind.Interface && name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? 1 : 0;
        return char.ToLowerInvariant(name[start]) + name.Substring(start + 1);
    }
}
