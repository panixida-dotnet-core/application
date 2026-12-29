using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, Microsoft.CodeAnalysis.IMethodSymbol? Predicate, int Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private PageState Advance(PageIteration step, PageState state, List<(PageIteration Step, ImmutableHashSet<object>? Value)> elements)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        var current = step;
        while (true)
        {
            state = Run(current.Method, current.Factory, state, current);
            if (state.Yielded is not { } yielded)
            {
                return state;
            }

            var item = yielded.Value;
            if (Accept(step, state, ref item) || !visited.Add((yielded.Block.Ordinal, yielded.Offset)))
            {
                elements.Add((step, state.Element(item)));
                return state;
            }

            current = new PageIteration(step.Method, step.Factory, step.Cursor, (yielded.Block.Ordinal, yielded.Offset), PageConsumption.Advance);
        }
    }

    private bool Accept(PageIteration step, PageState state, ref IOperation? item)
    {
        foreach (var (call, predicate, _, _) in step.Stages)
        {
            if (predicate is not null && ApplyStage(predicate, call, state, ref item) == false)
            {
                return false;
            }
        }

        return true;
    }

    private void Flush(PageIteration step, PageState state, List<Element> buffer, Dictionary<IInvocationOperation, int> counts, ref bool found)
    {
        var stages = step.Stages.SkipWhile(stage => !PageIteration.Buffers(stage.Call)).ToArray();
        var elements = Order(stages[0], state, buffer);
        foreach (var stage in stages.Skip(1))
        {
            elements = PageIteration.Buffers(stage.Call) ? Order(stage, state, elements) : Transform(stage, state, elements, counts);
        }

        foreach (var (item, value) in elements)
        {
            var matched = TestTerminal(step, state, item, value);
            if (step.ShortCircuit && matched == true)
            {
                found = true;
                break;
            }
        }
    }

    private List<Element> Order(Stage stage, PageState state, List<Element> elements)
    {
        if (stage.Predicate is null)
        {
            elements.Reverse();
            return elements;
        }

        var keys = elements.Select(element =>
        {
            var expression = Callback(stage.Predicate, stage.Call, state, element.Item);
            var key = expression is IParameterReferenceOperation ? element.Item : expression;
            return (Element: element, Key: key?.ConstantValue.Value);
        }).ToArray();
        var ordered = stage.Call.TargetMethod.Name == nameof(Enumerable.OrderByDescending)
            ? keys.OrderByDescending(pair => pair.Key)
            : keys.OrderBy(pair => pair.Key);
        return [.. ordered.Select(pair => pair.Element)];
    }

    private List<Element> Transform(Stage stage, PageState state, List<Element> elements, Dictionary<IInvocationOperation, int> counts)
    {
        if (stage.Predicate is null)
        {
            counts.TryGetValue(stage.Call, out var previous);
            var limited = elements.Take(stage.Count - previous).ToList();
            counts[stage.Call] = previous + limited.Count;
            return limited;
        }

        var result = new List<Element>();
        foreach (var (original, value) in elements)
        {
            var item = original;
            if (ApplyStage(stage.Predicate, stage.Call, state, ref item) != false)
            {
                result.Add((item, item == original ? value : state.Element(item)));
            }
        }

        return result;
    }
}
