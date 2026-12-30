using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private static IEnumerable<Element> Slice(IInvocationOperation call, IEnumerable<Element> source, PageState state)
    {
        var range = call.Arguments.First(argument => argument.Parameter!.Name == "range").Value as IRangeOperation;
        var start = Boundary(range?.LeftOperand, 0);
        var end = Boundary(range?.RightOperand, int.MaxValue);
        if (range is null || start.Offset is null || end.Offset is null)
        {
            return source.SelectMany(element => Replay(state, element, true));
        }

        if (!start.FromEnd && !end.FromEnd)
        {
            return ForwardSlice(source, state, start.Offset.Value, end.Offset.Value);
        }

        var items = source.Select(element => (Element: element, Optional: state.MaySkip)).ToArray();
        var first = start.FromEnd ? Math.Max(0, items.Length - start.Offset.Value) : start.Offset.Value;
        var limit = end.FromEnd ? items.Length - end.Offset.Value : end.Offset.Value;
        return items.Skip(first).Take(limit - first).SelectMany(item => Replay(state, item.Element, item.Optional));
    }

    private static (int? Offset, bool FromEnd) Boundary(IOperation? operand, int fallback)
    {
        if (operand is null)
        {
            return (fallback, false);
        }

        if (operand is IUnaryOperation index && index.OperatorKind == UnaryOperatorKind.Hat)
        {
            return (index.Operand.ConstantValue.Value as int?, true);
        }

        var value = operand is IConversionOperation conversion ? conversion.Operand : operand;
        return (value.ConstantValue.Value as int?, false);
    }

    private static IEnumerable<Element> ForwardSlice(IEnumerable<Element> source, PageState state, int start, int end)
    {
        if (start >= end)
        {
            yield break;
        }

        var minimum = 0;
        var maximum = 0;
        foreach (var element in source)
        {
            if (maximum >= start)
            {
                foreach (var item in Replay(state, element, minimum < start || maximum >= end))
                {
                    yield return item;
                }
            }

            maximum++;
            if (!state.MaySkip && ++minimum >= end)
            {
                yield break;
            }
        }
    }
}
