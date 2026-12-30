using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

internal sealed class PaginationContracts(IAssemblySymbol application, Compilation compilation)
{
    private const string SuccessMethod = "Success";

    private readonly INamedTypeSymbol?[] _configuredAwaitables =
    [
        GetRuntimeType(compilation, typeof(ConfiguredTaskAwaitable).FullName!),
        GetRuntimeType(compilation, typeof(ConfiguredTaskAwaitable<>).FullName!),
        GetRuntimeType(compilation, typeof(ConfiguredValueTaskAwaitable).FullName!),
        GetRuntimeType(compilation, typeof(ConfiguredValueTaskAwaitable<>).FullName!)
    ];

    private readonly INamedTypeSymbol?[] _awaiters =
    [
        GetRuntimeType(compilation, typeof(TaskAwaiter).FullName!),
        GetRuntimeType(compilation, typeof(TaskAwaiter<>).FullName!),
        GetRuntimeType(compilation, typeof(ValueTaskAwaiter).FullName!),
        GetRuntimeType(compilation, typeof(ValueTaskAwaiter<>).FullName!)
    ];

    private readonly INamedTypeSymbol? _comparer = compilation.GetTypeByMetadataName(typeof(Comparer<>).FullName!);
    private readonly INamedTypeSymbol? _paginationResult = application.GetTypeByMetadataName(ApplicationMetadataNames.PaginationResult);
    private readonly INamedTypeSymbol? _readModel = application.GetTypeByMetadataName(ApplicationMetadataNames.ReadModel);
    private readonly INamedTypeSymbol? _taskFactory = GetRuntimeType(compilation, ApplicationMetadataNames.TaskFactory);
    private readonly INamedTypeSymbol? _valueTaskFactory = GetRuntimeType(compilation, ApplicationMetadataNames.ValueTaskFactory);
    private readonly INamedTypeSymbol? _task = GetRuntimeType(compilation, ApplicationMetadataNames.Task);
    private readonly INamedTypeSymbol? _valueTask = GetRuntimeType(compilation, ApplicationMetadataNames.ValueTask);
    private readonly INamedTypeSymbol? _result = compilation.GetTypesByMetadataName(ApplicationMetadataNames.Result)
        .FirstOrDefault(type => type.ContainingAssembly.Name == ApplicationMetadataNames.ResultPatternAssembly);

    internal INamedTypeSymbol? Parameters { get; } = application.GetTypeByMetadataName(ApplicationMetadataNames.PaginationParameters);

    internal static bool PreservesRuntimeType(IConversionOperation operation)
    {
        var conversion = operation.GetConversion();
        return conversion.IsIdentity || conversion.IsReference || conversion.IsBoxing;
    }

    internal bool IsComparerFactory(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        return method.Name == nameof(Comparer<>.Create)
            && call.Arguments.Length == 1 && method.Parameters[0].Type.TypeKind == TypeKind.Delegate
            && !SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly)
            && ApplicationSymbolFacts.Same(method.ContainingType.OriginalDefinition, _comparer);
    }

    internal bool IsRuntimeCompatible(ITypeSymbol type, ITypeSymbol target)
    {
        var conversion = compilation.ClassifyConversion(type, target);
        return conversion.IsIdentity || conversion.IsBoxing || conversion.IsImplicit && conversion.IsReference
            || target is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                && ApplicationSymbolFacts.Same(type, nullable.TypeArguments[0]);
    }

    internal bool CanNarrowArray(ITypeSymbol type, ITypeSymbol target)
    {
        return compilation.ClassifyConversion(type, target).IsReference;
    }

    internal bool HasPaginationParameters(ITypeSymbol type)
    {
        return GetProperties(type).Any(property => property.RefKind == RefKind.None && ApplicationSymbolFacts.Same(property.Type, Parameters));
    }

    internal bool IsResult(ITypeSymbol type) => ApplicationSymbolFacts.Same(type.OriginalDefinition, _result);

    internal bool IsSuccess(IMethodSymbol method)
    {
        return method.Name == SuccessMethod && IsResult(method.ReturnType) && ApplicationSymbolFacts.Same(method.ContainingType, _result!.BaseType);
    }

    internal bool IsTaskRun(IMethodSymbol method)
    {
        return method.Name == nameof(Task.Run) && ApplicationSymbolFacts.Same(method.ContainingType, _taskFactory);
    }

    internal bool IsCompletedTask(IPropertySymbol property)
    {
        return property.Name == nameof(Task.CompletedTask) && IsTaskFactory(property.ContainingType);
    }

    private bool IsTaskFactory(ITypeSymbol type)
    {
        return ApplicationSymbolFacts.Same(type, _taskFactory) || ApplicationSymbolFacts.Same(type, _valueTaskFactory);
    }

    internal bool IsWhenAll(IMethodSymbol method)
    {
        return method.Name == nameof(Task.WhenAll) && ApplicationSymbolFacts.Same(method.ContainingType, _taskFactory);
    }

    internal bool IsFromResult(IMethodSymbol method)
    {
        return method.Name == nameof(Task.FromResult) && IsTaskFactory(method.ContainingType);
    }

    internal bool IsAwaiter(INamedTypeSymbol type)
    {
        return _awaiters.Any(awaiter => ApplicationSymbolFacts.Same(awaiter, type.OriginalDefinition))
            || type.ContainingType is { } owner && _configuredAwaitables.Any(outer => ApplicationSymbolFacts.Same(outer, owner.OriginalDefinition));
    }

    internal bool PreservesTask(IMethodSymbol method)
    {
        if (method.Name is not (nameof(Task.ConfigureAwait) or nameof(ValueTask<>.AsTask) or nameof(Task.GetAwaiter)))
        {
            return false;
        }

        var owner = method.ContainingType.OriginalDefinition;
        return IsAwaitable(owner) || _configuredAwaitables.Any(type => ApplicationSymbolFacts.Same(owner, type));
    }

    internal bool IsAwaitable(ITypeSymbol type)
    {
        return IsTaskFactory(type) || ApplicationSymbolFacts.Same(type.OriginalDefinition, _task)
            || ApplicationSymbolFacts.Same(type.OriginalDefinition, _valueTask);
    }

    internal bool IsValueTask(ITypeSymbol type)
    {
        return ApplicationSymbolFacts.Same(type, _valueTaskFactory) || ApplicationSymbolFacts.Same(type.OriginalDefinition, _valueTask);
    }

    internal ITypeSymbol Unwrap(ITypeSymbol type)
    {
        while (type is INamedTypeSymbol { IsGenericType: true, TypeKind: not TypeKind.Error } named)
        {
            var definition = named.OriginalDefinition;
            if (!IsAwaitable(definition) && !ApplicationSymbolFacts.Same(definition, _result))
            {
                break;
            }

            type = named.TypeArguments[0];
        }

        return type;
    }

    internal bool? IsPaginatedResult(ITypeSymbol type, bool allowReadModelEnvelope = true)
    {
        type = Unwrap(type);
        if (type is INamedTypeSymbol { IsGenericType: true, TypeKind: not TypeKind.Error } named)
        {
            return ApplicationSymbolFacts.Same(named.OriginalDefinition, _paginationResult);
        }

        return type.TypeKind == TypeKind.Error ? null : allowReadModelEnvelope && HasReadModelPage(type);
    }

    private bool HasReadModelPage(ITypeSymbol type)
    {
        return IsReadModel(type) && GetProperties(type).Count(property =>
            !property.IsStatic && property.RefKind == RefKind.None
            && ApplicationSymbolFacts.Same(property.Type.OriginalDefinition, _paginationResult)) == 1;
    }

    private bool IsReadModel(ITypeSymbol type)
    {
        return type is ITypeParameterSymbol
            ? _readModel is not null && compilation.ClassifyCommonConversion(type, _readModel).IsImplicit
            : ApplicationSymbolFacts.Implements(type, _readModel);
    }

    private static IEnumerable<IPropertySymbol> GetProperties(ITypeSymbol type)
    {
        var owner = type as INamedTypeSymbol ?? (type as ITypeParameterSymbol)?.ConstraintTypes
            .OfType<INamedTypeSymbol>().FirstOrDefault(constraint => constraint.TypeKind == TypeKind.Class);
        return owner is null ? [] : QueryProperties.GetPublicProperties(owner);
    }

    private static INamedTypeSymbol? GetRuntimeType(Compilation compilation, string metadataName)
    {
        var runtime = compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        return compilation.GetTypesByMetadataName(metadataName)
            .FirstOrDefault(type => SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, runtime));
    }
}
