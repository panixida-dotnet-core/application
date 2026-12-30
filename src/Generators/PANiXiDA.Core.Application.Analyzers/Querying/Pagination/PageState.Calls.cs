using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private static readonly Func<IArgumentOperation, bool> Writable = item => item.Parameter?.RefKind is RefKind.Ref or RefKind.Out;
    private readonly Dictionary<IInvocationOperation, int> callbackCounts = [];
    private readonly Dictionary<IOperation, Origins?> results = [];
    private readonly Dictionary<IInvocationOperation, Origins> returnedStorage = [];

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
        ReturnsCompletedTask = Completed(value);
        if ((call.TargetMethod.ReturnsByRef || call.TargetMethod.ReturnsByRefReadonly) && BindStorage(call.TargetMethod, value))
        {
            return;
        }

        Set(symbols, call.TargetMethod, StoreValue(value));
    }

    internal void ReturnFromMethod(IInvocationOperation call, Origins? receiver)
    {
        Set(symbols, call.TargetMethod, Invoke(call, receiver));
    }

    internal void BindClosure(IMethodSymbol function, IInvocationOperation call)
    {
        if (PageDelegates.Bind(ReadSlot(call.TargetMethod), function, call) is { } bound)
        {
            symbols[call.TargetMethod] = bound;
            SaveFrame(function, call, 0, 0);
        }
    }

    internal PageState OpenClosure(IMethodSymbol function, IInvocationOperation? factory)
    {
        return factory is null ? this : RestoreFrame(function.ContainingSymbol, factory);
    }

    internal void CloseClosure(IMethodSymbol function, IInvocationOperation? factory)
    {
        if (factory is not null)
        {
            SaveFrame((IMethodSymbol)function.ContainingSymbol, factory, 0, 0);
        }
    }

    internal Origins? Element(IOperation? element) => Origin(element);

    internal IOperation? ExternalProjection(IMethodSymbol selector, IInvocationOperation call, IOperation? item)
    {
        return call.TargetMethod.Name == nameof(Enumerable.Select)
            && PANiXiDA.Core.Application.Shared.ApplicationSymbolFacts.Same(selector.ReturnType, expected) ? item : null;
    }

    internal IOperation? Projection(IInvocationOperation call, IMethodSymbol selector, IOperation expression, IOperation? item)
    {
        var projected = results[call];
        if (expression is IParameterReferenceOperation { Parameter.Ordinal: 0 } parameter
            && SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, selector)
            && projected == Origin(item))
        {
            return item;
        }

        results[expression] = projected;
        return expression;
    }

    internal void RecordValue(IOperation operation, Origins? value) => results[operation] = value;

    internal void Select(IInvocationOperation terminal, Origins? value)
    {
        Set(symbols, terminal.TargetMethod, value);
    }

    internal void BindElement(IMethodSymbol predicate, Origins? element, int index = 0)
    {
        Set(symbols, predicate.Parameters[index], element);
    }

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
