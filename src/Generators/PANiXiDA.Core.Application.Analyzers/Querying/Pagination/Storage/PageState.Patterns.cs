using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private readonly Dictionary<ISymbol, Origins> bindings = new(SymbolEqualityComparer.Default);

    private void Bind(IPatternOperation pattern, Origins? value)
    {
        if (pattern is IDeclarationPatternOperation { DeclaredSymbol: { } local })
        {
            BindVariable(local, value);
        }
        else if (pattern is IBinaryPatternOperation binary)
        {
            Bind(binary.LeftPattern, value);
            Bind(binary.RightPattern, value);
        }
        else if (pattern is INegatedPatternOperation negated)
        {
            Bind(negated.Pattern, value);
        }
        else if (pattern is IRecursivePatternOperation recursive)
        {
            if (recursive.DeclaredSymbol is { } receiver)
            {
                BindVariable(receiver, value);
            }

            BindMembers(recursive, value);
        }
    }

    private void BindVariable(ISymbol variable, Origins? value)
    {
        var local = (ILocalSymbol)variable;
        Set(symbols, local, CopyValue(local.Type, local, value));
    }

    private void BindMembers(IRecursivePatternOperation pattern, Origins? value)
    {
        foreach (var property in pattern.PropertySubpatterns)
        {
            Bind(property.Pattern, ReadMember(property.Member, value));
        }

        for (var index = 0; index < pattern.DeconstructionSubpatterns.Length; index++)
        {
            var element = pattern.DeconstructionSubpatterns[index];
            var origin = pattern.MatchedType.IsTupleType
                ? tuples.Get(value, index)
                : MatchedMember(element.InputType, value);
            Bind(element, origin);
        }
    }

    private Origins? MatchedMember(ITypeSymbol? type, Origins? value)
    {
        return ApplicationSymbolFacts.Same(type, expected) && value is not null && IsValid(value) && !Allocations(value).Any() ? Input : null;
    }
}
