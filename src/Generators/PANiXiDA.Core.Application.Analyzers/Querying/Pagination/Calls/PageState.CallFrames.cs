using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    internal void Complete(IInvocationOperation call, PageState result)
    {
        if (result.ReturnsCompletedTask && !result.pendingWork)
        {
            completedCalls.Add(call);
        }

        if (result.bindings.TryGetValue(call.TargetMethod, out var storage))
        {
            returnedStorage[call] = storage;
        }

        results[call] = result.ReadSlot(call.TargetMethod);
        ApplyEffects(call, result);
    }

    internal void ApplyEffects(IInvocationOperation call, PageState result)
    {
        result.symbols.Remove(call.TargetMethod);
        Resume(result);
    }

    internal IEnumerable<IEnumerable<(IMethodSymbol Method, IInvocationOperation? Factory, Origins? Receiver)>> Targets(IInvocationOperation call)
    {
        if (call.TargetMethod.MethodKind == MethodKind.DelegateInvoke)
        {
            return PageDelegates.Targets(Origin(call.Instance));
        }

        return [[(call.TargetMethod, null, null)]];
    }

    internal void InvalidateArguments(IEnumerable<IArgumentOperation> arguments)
    {
        foreach (var argument in arguments.Where(Writable))
        {
            Deconstruct(argument.Value, null);
        }
    }

    internal PageState EnterCallback(IInvocationOperation call, IOperation? item)
    {
        callbackCounts.TryGetValue(call, out var index);
        callbackCounts[call] = index + 1;
        var initial = Capture();
        initial.allocationContext = (allocationContext, call, item, index);
        return initial;
    }

    internal PageState Enter(IMethodSymbol function, IInvocationOperation call)
    {
        var state = Capture();
        state.allocationContext = (allocationContext, call);
        state.symbols.Remove(call.TargetMethod);
        foreach (var argument in call.Arguments)
        {
            var parameter = function.Parameters[argument.Parameter!.Ordinal];
            if (completedArguments.Contains(argument))
            {
                state.completedTasks.Add(parameter);
            }
            else
            {
                state.completedTasks.Remove(parameter);
            }

            if (parameter.RefKind == RefKind.None || !state.BindStorage(parameter, argument.Value, this))
            {
                Set(state.symbols, parameter, state.CopyValue(parameter.Type, parameter, Origin(argument.Value)));
            }
        }

        return state;
    }

    internal void Resume(PageState result)
    {
        if (result == this)
        {
            return;
        }

        completedTasks.Clear();
        completedTasks.UnionWith(result.completedTasks);
        completedSlots.Clear();
        completedSlots.UnionWith(result.completedSlots);
        cursors.Clear();
        foreach (var pair in result.cursors)
        {
            cursors.Add(pair.Key, pair.Value);
        }

        fields.Clear();
        foreach (var pair in result.fields)
        {
            fields.Add(pair.Key, pair.Value);
        }

        arrays.Clear();
        foreach (var pair in result.arrays)
        {
            arrays.Add(pair.Key, pair.Value);
        }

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

        changedSlots = result.changedSlots;
        replaced = result.replaced;
        restored.Clear();
        restored.UnionWith(result.restored);
    }
}
