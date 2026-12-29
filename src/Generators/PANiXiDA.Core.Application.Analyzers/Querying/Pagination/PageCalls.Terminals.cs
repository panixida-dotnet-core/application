using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private PageState Consume(PageIteration step, PageState state, ref bool found)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        PageState? exit = null;
        var current = step;
        var remaining = step.Limit;
        while (true)
        {
            state = Run(current.Method, current.Factory, state, current);
            if (state.Yielded is not { } item)
            {
                Collect(ref exit, state);
                break;
            }

            var match = SelectElement(step, state, item.Value, ref remaining);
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

    private bool? SelectElement(PageIteration step, PageState state, IOperation? item, ref int remaining)
    {
        var known = true;
        foreach (var (call, predicate, _) in step.Stages)
        {
            var result = Matches(predicate, call, state, item);
            if (call.TargetMethod.Name == nameof(Enumerable.Where))
            {
                if (result == false)
                {
                    return false;
                }

                known &= result.HasValue;
            }
        }

        var match = step.Predicate is null ? false : Matches(step.Predicate, step.Cursor, state, item);
        if (!known)
        {
            return null;
        }

        return --remaining == 0 ? true : match;
    }

    private bool? Matches(IMethodSymbol predicate, IInvocationOperation call, PageState state, IOperation? item)
    {
        if (!functions.TryGetValue(predicate, out var body))
        {
            return null;
        }

        var initial = state.Capture();
        initial.BindElement(predicate, item);
        capture?.Enter(predicate, initial);
        var result = Execute(predicate, body, initial, state, call, null);
        state.ApplyEffects(call, result);
        return EvaluatePredicate(body, item);
    }

    private static bool? EvaluatePredicate(ControlFlowGraph body, IOperation? item)
    {
        var returns = body.Blocks.Where(block => block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Return })
            .Select(block => block.BranchValue).ToArray();
        if (returns.Length != 1)
        {
            return null;
        }

        var expression = returns[0];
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
