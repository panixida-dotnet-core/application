using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

internal static class PageSources
{
    internal static bool IsQuery(ITypeSymbol type, INamedTypeSymbol? query)
    {
        return Contracts(type).Any(contract => ApplicationSymbolFacts.Same(contract.OriginalDefinition, query));
    }

    internal static IEnumerable<ITypeSymbol> Contracts(ITypeSymbol type)
    {
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var pending = new Stack<ITypeSymbol>();
        pending.Push(type);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            if (current is ITypeParameterSymbol parameter)
            {
                foreach (var constraint in parameter.ConstraintTypes)
                {
                    pending.Push(constraint);
                }
            }
            else
            {
                yield return current;
                foreach (var contract in current.AllInterfaces)
                {
                    yield return contract;
                }
            }
        }
    }
}
