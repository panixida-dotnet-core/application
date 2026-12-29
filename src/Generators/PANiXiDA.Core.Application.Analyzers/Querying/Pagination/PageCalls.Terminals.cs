using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private PageState ConsumeSources(PageIteration step, PageState state, Dictionary<IInvocationOperation, int> counts,
        Dictionary<IInvocationOperation, List<Element>> buffers, PageIteration[] steps,
        List<(PageIteration Step, ImmutableHashSet<object>? Value)> elements, ref bool found)
    {
        var site = step.Buffer;
        if (site is null)
        {
            return Consume(step, state, counts, [], ref found);
        }

        if (!buffers.TryGetValue(site, out var buffer))
        {
            buffer = [];
            buffers.Add(site, buffer);
        }

        var result = Consume(step, state, counts, buffer, ref found);
        if (!steps.Any(next => next.Order > step.Order && next.Buffer == site))
        {
            Flush(step, result, buffer, counts, ref found);
            if (step.Consumption == PageConsumption.Advance)
            {
                return ReadBuffer(step, result, elements);
            }
        }

        return result;
    }

    private PageState Consume(PageIteration step, PageState state, Dictionary<IInvocationOperation, int> counts, List<Element> buffer, ref bool found)
    {
        if (step.ArraySource is { } allocation)
        {
            var currentArray = state.Copy();
            foreach (var element in currentArray.ArrayItems(allocation))
            {
                if (SelectElement(step, currentArray, Restore(currentArray, element), counts, buffer) == true)
                {
                    found = true;
                    break;
                }
            }

            return currentArray;
        }

        var visited = new HashSet<(int Block, int Offset)>();
        PageState? exit = null;
        var current = step;
        while (true)
        {
            state = Run(current.Method, current.Factory, state, current);
            if (state.Yielded is not { } item)
            {
                Collect(ref exit, state);
                break;
            }

            var match = SelectElement(step, state, item.Value, counts, buffer);
            var stop = match == true || !visited.Add((item.Block.Ordinal, item.Offset));
            if (stop || match is null)
            {
                var disposed = DisposeIterator(functions[step.Method], state.Copy(), step, item.Block);
                Collect(ref exit, disposed);
            }

            if (stop)
            {
                found = true;
                break;
            }

            current = new PageIteration(step.Method, step.Factory, step.Cursor, (item.Block.Ordinal, item.Offset), PageConsumption.Advance);
        }

        return exit!;
    }

    private bool? SelectElement(PageIteration step, PageState state, IOperation? item, Dictionary<IInvocationOperation, int> counts, List<Element> buffer)
    {
        var streaming = step.Stages.TakeWhile(stage => !PageIteration.Buffers(stage.Call));
        var accepted = Filter(streaming, state, ref item, counts, out var exhausted);
        if (accepted == false)
        {
            return exhausted;
        }

        if (step.Buffer is not null)
        {
            buffer.Add((item, state.Element(item)));
            return exhausted;
        }

        var match = TestTerminal(step, state, item, state.Element(item));
        return Stop(exhausted, step.ShortCircuit, accepted.HasValue, match);
    }

    private bool? TestTerminal(PageIteration step, PageState state, IOperation? item, ImmutableHashSet<object>? selected)
    {
        var matched = step.Predicate is null ? true : Matches(step.Predicate, step.Cursor, state, item);
        if (step.Cursor.TargetMethod.Name == nameof(Enumerable.ToDictionary))
        {
            foreach (var selector in state.Selectors(step.Cursor).Skip(1).ToArray())
            {
                Callback(selector, step.Cursor, state, item);
            }
        }

        if (matched != false)
        {
            state.Select(step.Cursor, selected);
        }

        return step.Cursor.TargetMethod.Name == nameof(Enumerable.All) ? !matched : matched;
    }

    private static bool? Stop(bool exhausted, bool shortCircuit, bool known, bool? match)
    {
        if (exhausted || !shortCircuit)
        {
            return exhausted;
        }

        return known ? match : null;
    }

    private bool? ApplyStage(object predicate, IInvocationOperation call, PageState state, ref IOperation? item,
        Dictionary<IInvocationOperation, int> counts)
    {
        if (call.TargetMethod.Name == nameof(Enumerable.SkipWhile))
        {
            if (counts.ContainsKey(call))
            {
                return true;
            }

            var skip = Matches(predicate, call, state, item);
            if (skip == false)
            {
                counts[call] = 1;
            }

            return !skip;
        }

        var expression = Callback(predicate, call, state, item);
        if (call.TargetMethod.Name is nameof(Enumerable.Where) or nameof(Enumerable.TakeWhile))
        {
            return EvaluatePredicate(expression, item);
        }

        if (call.TargetMethod.Name == nameof(Enumerable.Select))
        {
            item = expression;
        }

        return true;
    }

    private bool? Matches(object predicate, IInvocationOperation call, PageState state, IOperation? item)
    {
        return EvaluatePredicate(Callback(predicate, call, state, item), item);
    }

    private IOperation? Callback(object callback, IInvocationOperation call, PageState state, IOperation? item)
    {
        var value = state.Element(item);
        IOperation? expression = null;
        foreach (var (method, factory) in PageDelegates.InvocationList(callback))
        {
            var closure = state.OpenClosure(method, factory);
            expression = InvokeCallback(method, call, closure, (item, value));
            closure.CloseClosure(method, factory);
            state.Resume(closure);
        }

        return expression;
    }

    private IOperation? InvokeCallback(IMethodSymbol predicate, IInvocationOperation call, PageState state, Element element)
    {
        EnsureIndex();
        if (!functions.TryGetValue(predicate, out var body))
        {
            return null;
        }

        var initial = state.Capture();
        initial.BindElement(predicate, element.Value);
        capture?.Enter(predicate, initial);
        var result = Execute(predicate, body, initial, state, call, null);
        state.Complete(call, result);
        var returns = body.Blocks.Where(block => block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Return })
            .Select(block => block.BranchValue).ToArray();
        if (returns.Length != 1)
        {
            return null;
        }

        var expression = returns[0]!;
        return call.TargetMethod.Name == nameof(Enumerable.Select)
            ? state.Projection(call, predicate, expression, element.Item)
            : expression;
    }

    private static bool? EvaluatePredicate(IOperation? expression, IOperation? item)
    {
        if (expression is ILiteralOperation { ConstantValue.Value: bool known })
        {
            return known;
        }

        if (expression is IBinaryOperation { LeftOperand: IParameterReferenceOperation, RightOperand: ILiteralOperation } comparison
            && item is ILiteralOperation literal)
        {
            return Compare(comparison.OperatorKind, literal.ConstantValue.Value, comparison.RightOperand.ConstantValue.Value);
        }

        return null;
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
