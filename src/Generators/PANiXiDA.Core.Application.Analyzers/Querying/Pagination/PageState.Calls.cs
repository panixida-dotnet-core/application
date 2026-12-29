using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    internal IEnumerable<IMethodSymbol> Targets(IInvocationOperation call)
    {
        if (call.TargetMethod.MethodKind == MethodKind.DelegateInvoke)
        {
            return Origin(call.Instance)?.OfType<IMethodSymbol>() ?? [];
        }

        return [call.TargetMethod];
    }

    internal PageState Enter(IMethodSymbol function, IInvocationOperation call)
    {
        var state = Capture();
        foreach (var argument in call.Arguments)
        {
            var parameter = function.Parameters[argument.Parameter!.Ordinal];
            Set(state.symbols, parameter, state.CopyValue(parameter.Type, parameter, Origin(argument.Value)));
        }

        return state;
    }

    internal void Resume(PageState result)
    {
        symbols.Clear();
        foreach (var pair in result.symbols)
        {
            symbols.Add(pair.Key, pair.Value);
        }

        replaced = result.replaced;
        restored.Clear();
        restored.UnionWith(result.restored);
    }
}
