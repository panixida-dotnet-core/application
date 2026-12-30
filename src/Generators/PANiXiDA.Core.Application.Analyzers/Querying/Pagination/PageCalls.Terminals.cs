using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private void Consume(PageIteration[] steps, PageState caller)
    {
        PageState? result = null;
        foreach (var alternative in PageIteration.Alternatives(steps))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!alternative.Any(step => step.Pipeline.Any(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Zip))))
            {
                Collect(ref result, ConsumeAlternative(alternative, caller, null));
                continue;
            }

            var paths = new PagePairings();
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                Collect(ref result, ConsumeAlternative(alternative, caller, paths));
            }
            while (paths.Next());
        }

        caller.Complete(steps[0].Cursor, result!);
    }

    private PageState ConsumeAlternative(PageIteration[] steps, PageState caller, PagePairings? paths)
    {
        var step = steps[0];
        var call = step.Cursor;
        var state = caller.Copy();
        state.Pairings = paths;
        if (call.TargetMethod.Name == nameof(Enumerable.Any) && step.Predicate is null && steps.All(HasCheapCount))
        {
            return state;
        }

        if (call.TargetMethod.Name == nameof(Enumerable.ToDictionary))
        {
            DictionaryResult(steps, state, caller);
            return state;
        }

        if (call.TargetMethod.Name == nameof(Enumerable.ToLookup))
        {
            LookupResult(steps, state);
            return state;
        }

        if (call.TargetMethod.Name == PageIteration.ToHashSet)
        {
            MaterializeSet(steps, state);
            return state;
        }

        if (call.TargetMethod.Name == nameof(Enumerable.Aggregate))
        {
            Aggregate(steps, state, caller);
            return state;
        }

        if (call.TargetMethod.Name is nameof(Enumerable.Min) or nameof(Enumerable.Max) or PageIteration.MinBy or PageIteration.MaxBy)
        {
            Extremum(steps, state);
            return state;
        }

        if (call.TargetMethod.Name is nameof(Enumerable.ElementAt) or nameof(Enumerable.ElementAtOrDefault))
        {
            ElementAt(steps, state);
            return state;
        }

        return SelectResult(steps, caller, state);
    }

    private static bool HasCheapCount(PageIteration step)
    {
        if (step.ArraySource is not { } source)
        {
            return false;
        }

        var item = source.Site;
        while (item is IConversionOperation conversion)
        {
            item = conversion.Operand;
        }

        var known = item.Type is IArrayTypeSymbol || item.Type is INamedTypeSymbol named && named.MetadataName == typeof(List<>).Name
            || item is IInvocationOperation { TargetMethod.Name: nameof(Enumerable.Repeat) or nameof(Enumerable.Range) };
        return known && step.Pipeline.All(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Select)
            && ((INamedTypeSymbol)stage.Call.TargetMethod.Parameters[1].Type).Arity == 2);
    }

    private PageState SelectResult(PageIteration[] steps, PageState caller, PageState state)
    {
        var step = steps[0];
        var call = step.Cursor;
        var fallback = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == "defaultValue");
        var selected = caller.Element(fallback?.Value);
        if (call.TargetMethod.Name is nameof(Enumerable.Last) or nameof(Enumerable.LastOrDefault)
            && step.Predicate is null && ProjectAt(steps, state, 0, true, selected))
        {
            return state;
        }

        var hasSelection = call.TargetMethod.Name is nameof(Enumerable.FirstOrDefault) or nameof(Enumerable.LastOrDefault)
            or nameof(Enumerable.SingleOrDefault) or nameof(List<>.Find) or nameof(List<>.FindLast);
        var remaining = step.MatchLimit;
        var values = new List<(ImmutableHashSet<object>? Value, bool Optional)>();
        var bounded = HasVariableLimit(steps);
        PageState? possible = bounded ? state.Copy() : null;
        foreach (var element in TerminalItems(steps, state))
        {
            var match = TestTerminal(step, state, Restore(state, element));
            if (match != false)
            {
                selected = Choose(hasSelection, match is null || state.MaySkip, selected, element.Value);
                hasSelection = true;
                values.Add((element.Value, state.MaySkip || match is null));
            }

            if (match == true && !state.MaySkip && --remaining == 0)
            {
                break;
            }

            if (MayStop(step, bounded, match, state))
            {
                state.Select(call, selected);
                Collect(ref possible, state.Copy());
            }
        }

        StoreResult(state, call, values, selected);
        Collect(ref possible, state);
        return possible!;
    }

    private static bool HasVariableLimit(PageIteration[] steps)
    {
        return steps.Any(source => source.Stages.Any(stage =>
            stage.Count is null && stage.Call.TargetMethod.Name == nameof(Enumerable.Take) && !PageIteration.Slices(stage.Call)));
    }

    private static void StoreResult(PageState state, IInvocationOperation call, List<(ImmutableHashSet<object>? Value, bool Optional)> values,
        ImmutableHashSet<object>? selected)
    {
        if (call.TargetMethod.Name is nameof(Enumerable.ToArray) or nameof(Enumerable.ToList) or nameof(List<>.FindAll))
        {
            state.Materialize(call, values);
        }
        else
        {
            state.Select(call, selected);
        }
    }

    private static ImmutableHashSet<object>? Choose(bool hasSelection, bool uncertain, ImmutableHashSet<object>? previous, ImmutableHashSet<object>? current)
    {
        return hasSelection && uncertain ? PageState.MergeValues([previous, current]) : current;
    }

    private static bool MayStop(PageIteration step, bool bounded, bool? match, PageState state)
    {
        return bounded || step.ShortCircuit && (match is null || state.MaySkip);
    }

    private bool? TestTerminal(PageIteration step, PageState state, IOperation? item)
    {
        if (step.Cursor.TargetMethod.Name == nameof(Enumerable.Contains))
        {
            return Contains(step.Cursor, state, item);
        }

        var matched = step.Predicate is null ? true : Matches(step.Predicate, step.Cursor, state, item);
        return step.Cursor.TargetMethod.Name is nameof(Enumerable.All) or nameof(List<>.TrueForAll) ? !matched : matched;
    }

    private static bool? Contains(IInvocationOperation call, PageState state, IOperation? item)
    {
        var value = call.Arguments.First(argument => argument.Parameter!.Name == "value").Value;
        if (item?.ConstantValue is not { HasValue: true } element || !value.ConstantValue.HasValue)
        {
            return null;
        }

        return Equals(DistinctKey(call, element.Value, state), DistinctKey(call, value.ConstantValue.Value, state));
    }

    private bool? ApplyStage(object predicate, IInvocationOperation call, PageState state, ref IOperation? item,
        Positions counts)
    {
        var index = NextIndex(call, predicate, counts);
        if (call.TargetMethod.Name == nameof(Enumerable.SkipWhile))
        {
            if (counts.ContainsKey((call, null)))
            {
                return true;
            }

            var skip = Matches(predicate, call, state, item, index);
            if (skip == false)
            {
                counts[(call, null)] = 1;
            }

            return !skip;
        }

        var expression = Callback(predicate, call, state, item);
        if (call.TargetMethod.Name is nameof(Enumerable.Where) or nameof(Enumerable.TakeWhile))
        {
            return EvaluatePredicate(expression, item, predicate, index);
        }

        if (call.TargetMethod.Name == nameof(Enumerable.Select))
        {
            item = expression;
        }

        return true;
    }

    private static int? NextIndex(IInvocationOperation call, object predicate, Positions counts)
    {
        var callback = call.TargetMethod.Parameters.First(parameter => parameter.Type.TypeKind == TypeKind.Delegate);
        var type = (INamedTypeSymbol)callback.Type;
        if (type.DelegateInvokeMethod!.Parameters.Length != 2)
        {
            return null;
        }

        counts.TryGetValue((call, predicate), out var index);
        if (index < 0)
        {
            return null;
        }

        counts[(call, predicate)] = index + 1;
        return index;
    }

    private bool? Matches(object predicate, IInvocationOperation call, PageState state, IOperation? item, int? index = null)
    {
        return EvaluatePredicate(Callback(predicate, call, state, item), item, predicate, index);
    }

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

    private static bool? EvaluatePredicate(IOperation? expression, IOperation? item, object predicate, int? index)
    {
        if (expression is ILiteralOperation { ConstantValue.Value: bool known })
        {
            return known;
        }

        if (expression is not IBinaryOperation { LeftOperand: IParameterReferenceOperation parameter, RightOperand: ILiteralOperation } comparison)
        {
            return null;
        }

        var function = PageDelegates.InvocationList(predicate).Last().Method.OriginalDefinition;
        if (!SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, function))
        {
            return null;
        }

        var expected = comparison.RightOperand.ConstantValue.Value;
        if (parameter.Parameter.Ordinal == 1)
        {
            return index.HasValue ? Compare(comparison.OperatorKind, index.Value, expected) : null;
        }

        return item is ILiteralOperation literal ? Compare(comparison.OperatorKind, literal.ConstantValue.Value, expected) : null;
    }

    private static bool? Compare(BinaryOperatorKind kind, object? value, object? expected)
    {
        return kind switch
        {
            BinaryOperatorKind.Equals => Equals(value, expected),
            BinaryOperatorKind.NotEquals => !Equals(value, expected),
            _ => null
        };
    }
}
