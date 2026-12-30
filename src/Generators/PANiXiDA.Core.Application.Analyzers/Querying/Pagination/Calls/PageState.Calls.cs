using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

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
        object factory = (function, call, allocationContext);
        if (PageDelegates.Bind(ReadSlot(call.TargetMethod), function, factory) is { } bound)
        {
            symbols[call.TargetMethod] = bound;
            SaveFrame(function, factory, 0, 0);
        }
    }

    internal PageState OpenClosure(IMethodSymbol function, object? factory)
    {
        return factory is null ? this : RestoreFrame(function.ContainingSymbol, factory);
    }

    internal void CloseClosure(IMethodSymbol function, object? factory)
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
}
