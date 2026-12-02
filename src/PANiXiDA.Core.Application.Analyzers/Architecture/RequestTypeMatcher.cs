using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

internal static class RequestTypeMatcher
{
    internal static bool Matches(CSharpCompilation compilation, ITypeSymbol pattern, ITypeSymbol request)
    {
        if (ApplicationSymbols.Same(pattern, request))
        {
            return true;
        }

        var bindings = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        return Match(pattern, request, bindings)
            && bindings.All(binding => SatisfiesConstraints(compilation, binding.Key, binding.Value, bindings));
    }

    private static bool Match(ITypeSymbol pattern, ITypeSymbol actual,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> bindings)
    {
        if (pattern is ITypeParameterSymbol parameter)
        {
            if (bindings.TryGetValue(parameter, out var bound))
            {
                return ApplicationSymbols.Same(bound, actual);
            }

            bindings.Add(parameter, actual);
            return true;
        }

        if (pattern is IArrayTypeSymbol array)
        {
            return actual is IArrayTypeSymbol matched && array.Rank == matched.Rank
                && Match(array.ElementType, matched.ElementType, bindings);
        }

        if (pattern is INamedTypeSymbol named && actual is INamedTypeSymbol match)
        {
            return ApplicationSymbols.Same(named.OriginalDefinition, match.OriginalDefinition)
                && (named.ContainingType is not { } containing
                    || match.ContainingType is { } actualContaining && Match(containing, actualContaining, bindings))
                && named.TypeArguments.Zip(match.TypeArguments, (expected, found) => Match(expected, found, bindings))
                    .All(matches => matches);
        }

        return ApplicationSymbols.Same(pattern, actual);
    }

    private static bool SatisfiesConstraints(CSharpCompilation compilation, ITypeParameterSymbol parameter, ITypeSymbol argument,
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

        foreach (var constraint in parameter.ConstraintTypes)
        {
            var required = Substitute(compilation, constraint, bindings);
            if (!SatisfiesTypeConstraint(compilation, argument, required, nullable))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SatisfiesTypeConstraint(CSharpCompilation compilation, ITypeSymbol argument, ITypeSymbol required, bool nullable)
    {
        var conversion = compilation.ClassifyConversion(argument, required);
        if (conversion.IsImplicit && (conversion.IsIdentity || conversion.IsReference || conversion.IsBoxing && !nullable))
        {
            return true;
        }

        return argument.IsRefLikeType && required.TypeKind == TypeKind.Interface && argument.AllInterfaces.Any(contract =>
        {
            var interfaceConversion = compilation.ClassifyConversion(contract, required);
            return interfaceConversion.IsImplicit && (interfaceConversion.IsIdentity || interfaceConversion.IsReference);
        });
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

    private static ITypeSymbol Substitute(CSharpCompilation compilation, ITypeSymbol type,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> bindings)
    {
        if (type is ITypeParameterSymbol parameter && bindings.TryGetValue(parameter, out var bound))
        {
            return type.NullableAnnotation == NullableAnnotation.Annotated ? bound.WithNullableAnnotation(NullableAnnotation.Annotated) : bound;
        }

        if (type is IArrayTypeSymbol array)
        {
            var element = Substitute(compilation, array.ElementType, bindings);
            return compilation.CreateArrayTypeSymbol(element, array.Rank, element.NullableAnnotation);
        }

        if (type is not INamedTypeSymbol { TypeKind: not TypeKind.Error } named)
        {
            return type;
        }

        var definition = named.ConstructedFrom;
        if (named.ContainingType is { } containing
            && Substitute(compilation, containing, bindings) is INamedTypeSymbol target
            && !ApplicationSymbols.Same(containing, target))
        {
            definition = target.GetTypeMembers(named.Name, named.Arity)
                .FirstOrDefault(member => ApplicationSymbols.Same(member.OriginalDefinition, named.OriginalDefinition)) ?? definition;
        }

        return named.Arity == 0
            ? definition
            : definition.Construct(named.TypeArguments.Select(argument => Substitute(compilation, argument, bindings)).ToArray());
    }
}
