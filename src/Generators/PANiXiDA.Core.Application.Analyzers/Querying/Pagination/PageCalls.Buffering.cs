using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, Microsoft.CodeAnalysis.IMethodSymbol? Predicate, int Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private ImmutableHashSet<object>? CurrentElement(PageIteration step, PageState state, IOperation? item)
    {
        foreach (var (call, predicate, _, _) in step.Stages)
        {
            if (predicate is not null)
            {
                ApplyStage(predicate, call, state, ref item);
            }
        }

        return state.Element(item);
    }

    private void Flush(PageIteration step, PageState state, List<Element> buffer, Dictionary<IInvocationOperation, int> counts, ref bool found)
    {
        var stages = step.Stages.SkipWhile(stage => !PageIteration.Buffers(stage.Call)).ToArray();
        var elements = Order(stages[0], state, buffer);
        foreach (var stage in stages.Skip(1))
        {
            elements = PageIteration.Buffers(stage.Call) ? Order(stage, state, elements) : Transform(stage, state, elements, counts);
        }

        foreach (var element in elements)
        {
            var matched = TestTerminal(step, state, element.Item, element.Value);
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
        return ordered.Select(pair => pair.Element).ToList();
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
        foreach (var element in elements)
        {
            var item = element.Item;
            if (ApplyStage(stage.Predicate, stage.Call, state, ref item) != false)
            {
                result.Add((item, item == element.Item ? element.Value : state.Element(item)));
            }
        }

        return result;
    }
}
