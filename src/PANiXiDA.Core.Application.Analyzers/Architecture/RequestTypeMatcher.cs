using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal static class RequestTypeMatcher
{
    internal static bool Matches(ITypeSymbol pattern, ITypeSymbol request)
    {
        if (ApplicationSymbols.Same(pattern, request))
        {
            return true;
        }

        var bindings = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        return Match(pattern, request, bindings, infer: true)
            && bindings.All(binding => SatisfiesConstraints(binding.Key, binding.Value, bindings));
    }

    private static bool Match(ITypeSymbol pattern, ITypeSymbol actual,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> bindings, bool infer)
    {
        if (pattern is ITypeParameterSymbol parameter)
        {
            if (bindings.TryGetValue(parameter, out var bound))
            {
                return ApplicationSymbols.Same(bound, actual);
            }

            if (!infer)
            {
                return ApplicationSymbols.Same(parameter, actual);
            }

            bindings.Add(parameter, actual);
            return true;
        }

        if (pattern is IArrayTypeSymbol array)
        {
            return actual is IArrayTypeSymbol matched && array.Rank == matched.Rank
                && Match(array.ElementType, matched.ElementType, bindings, infer);
        }

        if (pattern is INamedTypeSymbol named && actual is INamedTypeSymbol match)
        {
            return ApplicationSymbols.Same(named.OriginalDefinition, match.OriginalDefinition)
                && (named.ContainingType is not { } containing
                    || match.ContainingType is { } actualContaining && Match(containing, actualContaining, bindings, infer))
                && named.TypeArguments.Zip(match.TypeArguments, (expected, found) => Match(expected, found, bindings, infer))
                    .All(matches => matches);
        }

        return ApplicationSymbols.Same(pattern, actual);
    }

    private static bool SatisfiesConstraints(ITypeParameterSymbol parameter, ITypeSymbol argument,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> bindings)
    {
        var argumentParameter = argument as ITypeParameterSymbol;
        var nullable = argument.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        if ((!parameter.AllowsRefLikeType && (argument.IsRefLikeType || argumentParameter?.AllowsRefLikeType == true))
            || (parameter.HasReferenceTypeConstraint && !argument.IsReferenceType)
            || (parameter.HasValueTypeConstraint && (!argument.IsValueType || nullable))
            || (parameter.HasUnmanagedTypeConstraint && !argument.IsUnmanagedType)
            || (parameter.HasConstructorConstraint && !HasPublicConstructor(argument)))
        {
            return false;
        }

        if ((parameter.HasNotNullConstraint
            || parameter.HasReferenceTypeConstraint && parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.NotAnnotated)
            && !IsKnownNonNullable(argument, argumentParameter, nullable))
        {
            return false;
        }

        return parameter.ConstraintTypes.All(constraint =>
            ConstraintCandidates(argument, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default))
                .Any(candidate => Match(constraint, candidate, bindings, infer: false)));
    }

    private static bool HasPublicConstructor(ITypeSymbol type)
    {
        return type.IsValueType
            || type is ITypeParameterSymbol { HasConstructorConstraint: true }
            || type is INamedTypeSymbol { IsAbstract: false } named
                && named.InstanceConstructors.Any(constructor =>
                    constructor is { DeclaredAccessibility: Accessibility.Public, Parameters.Length: 0 });
    }

    private static bool IsKnownNonNullable(ITypeSymbol argument, ITypeParameterSymbol? argumentParameter, bool nullableValueType)
    {
        if (nullableValueType || argument.NullableAnnotation == NullableAnnotation.Annotated)
        {
            return false;
        }

        return argumentParameter is null || argumentParameter.IsValueType || argumentParameter.HasNotNullConstraint
            || argumentParameter is { HasReferenceTypeConstraint: true, ReferenceTypeConstraintNullableAnnotation: not NullableAnnotation.Annotated }
            || argumentParameter.ConstraintTypes.Any(constraint => constraint.IsReferenceType && constraint.NullableAnnotation == NullableAnnotation.NotAnnotated);
    }

    private static IEnumerable<ITypeSymbol> ConstraintCandidates(ITypeSymbol type, HashSet<ITypeSymbol> visited)
    {
        if (!visited.Add(type))
        {
            yield break;
        }

        for (var candidate = type; candidate is not null; candidate = candidate.BaseType)
        {
            yield return candidate;
        }

        foreach (var contract in type.AllInterfaces)
        {
            yield return contract;
        }

        if (type is ITypeParameterSymbol parameter)
        {
            foreach (var candidate in parameter.ConstraintTypes.SelectMany(constraint => ConstraintCandidates(constraint, visited)))
            {
                yield return candidate;
            }
        }
    }
}
