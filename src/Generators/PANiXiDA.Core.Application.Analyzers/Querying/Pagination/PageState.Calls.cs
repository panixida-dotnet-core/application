using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly Dictionary<IInvocationOperation, Origins?> results = [];

    internal void RecordException(PageState state)
    {
        if (Exceptional is null)
        {
            Exceptional = Copy();
            Exceptional.Resume(state);
        }
        else
        {
            Exceptional.Merge(state);
        }
    }

    internal void Return(IInvocationOperation call, IOperation value)
    {
        Set(symbols, call.TargetMethod, StoreValue(value));
    }

    internal void Complete(IInvocationOperation call, PageState result)
    {
        results[call] = result.ReadSlot(call.TargetMethod);
        result.symbols.Remove(call.TargetMethod);
        Resume(result);
    }

    internal IEnumerable<IEnumerable<IMethodSymbol>> Targets(IInvocationOperation call)
    {
        if (call.TargetMethod.MethodKind == MethodKind.DelegateInvoke)
        {
            return PageDelegates.Targets(Origin(call.Instance));
        }

        return [[call.TargetMethod]];
    }

    internal void InvalidateArguments(IInvocationOperation call)
    {
        foreach (var argument in call.Arguments.Where(item => item.Parameter?.RefKind is RefKind.Ref or RefKind.Out))
        {
            Deconstruct(argument.Value, null);
        }
    }

    internal PageState Enter(IMethodSymbol function, IInvocationOperation call)
    {
        var state = Capture();
        state.symbols.Remove(call.TargetMethod);
        foreach (var argument in call.Arguments)
        {
            var parameter = function.Parameters[argument.Parameter!.Ordinal];
            if (parameter.RefKind == RefKind.None || !state.BindStorage(parameter, argument.Value))
            {
                Set(state.symbols, parameter, state.CopyValue(parameter.Type, parameter, Origin(argument.Value)));
            }
        }

        return state;
    }

    private void Resume(PageState result)
    {
        frames.Clear();
        foreach (var pair in result.frames)
        {
            frames.Add(pair.Key, pair.Value);
        }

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
