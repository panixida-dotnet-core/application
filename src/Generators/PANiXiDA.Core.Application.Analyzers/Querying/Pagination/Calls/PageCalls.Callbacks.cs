using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private IOperation? Callback(object callback, IInvocationOperation call, PageState state, IOperation? item, Element? inner = null)
    {
        var value = state.Element(item);
        if (callback is ImmutableHashSet<object> alternatives)
        {
            return InvokeAlternatives(alternatives, call, state, (item, value), inner);
        }

        IOperation? expression = null;
        foreach (var (method, factory) in PageDelegates.InvocationList(callback))
        {
            var closure = state.OpenClosure(method, factory);
            expression = InvokeCallback(method, call, closure, (item, value), inner);
            closure.CloseClosure(method, factory);
            state.Resume(closure);
        }

        return expression;
    }

    private IOperation InvokeAlternatives(ImmutableHashSet<object> alternatives, IInvocationOperation call,
        PageState state, Element element, Element? inner)
    {
        PageState? merged = null;
        var values = new List<ImmutableHashSet<object>?>();
        foreach (var alternative in alternatives)
        {
            var branch = state.Copy();
            var expression = Callback(alternative, call, branch, Restore(branch, element), inner);
            values.Add(branch.Element(expression));
            Collect(ref merged, branch);
        }

        state.Resume(merged!);
        state.RecordValue(call, PageState.MergeValues(values));
        return call;
    }

    private IOperation? InvokeCallback(IMethodSymbol predicate, IInvocationOperation call, PageState state, Element element, Element? inner)
    {
        EnsureIndex();
        predicate = predicate.OriginalDefinition;
        if (!functions.TryGetValue(predicate, out var body))
        {
            return state.ExternalProjection(predicate, call, element.Item);
        }

        if (!active.Add(predicate))
        {
            state.RecordValue(call, null);
            return null;
        }

        try
        {
            return ExecuteCallback(predicate, call, state, element, inner, body);
        }
        finally
        {
            active.Remove(predicate);
        }
    }

    private IOperation? ExecuteCallback(IMethodSymbol predicate, IInvocationOperation call, PageState state, Element element, Element? inner,
        ControlFlowGraph body)
    {
        var initial = state.EnterCallback(call, element.Item);
        initial.BindElement(predicate, element.Value);
        if (inner is { } second)
        {
            initial.BindElement(predicate, second.Value, 1);
        }

        if (IsIterator(body))
        {
            initial.Defer(predicate, call);
            state.Complete(call, initial);
            return null;
        }

        capture?.Enter(predicate, initial);
        var result = Execute(predicate, body, initial, state, call, null);
        state.Complete(call, result);
        var returns = body.Blocks.Where(block => block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Return })
            .Select(block => block.BranchValue).ToArray();
        if (returns.Length != 1)
        {
            return state.Projection(call, predicate, body.OriginalOperation, element.Item);
        }

        var expression = returns[0]!;
        return call.TargetMethod.Name == nameof(Enumerable.Select) || inner.HasValue
            ? state.Projection(call, predicate, expression, element.Item)
            : expression;
    }
}
