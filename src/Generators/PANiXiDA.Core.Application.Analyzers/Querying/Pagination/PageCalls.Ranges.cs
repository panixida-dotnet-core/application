using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private static IEnumerable<Element> Slice(IInvocationOperation call, IEnumerable<Element> source, PageState state)
    {
        var range = call.Arguments.First(argument => argument.Parameter!.Name == "range").Value as IRangeOperation;
        var (start, startFromEnd) = Boundary(range?.LeftOperand, 0);
        var (end, endFromEnd) = Boundary(range?.RightOperand, int.MaxValue);
        if (range is null || start is null || end is null)
        {
            return source.SelectMany(element => Replay(state, element, true));
        }

        if (!startFromEnd && !endFromEnd)
        {
            return ForwardSlice(source, state, start.Value, end.Value);
        }

        if (startFromEnd && start <= (endFromEnd ? end : 0))
        {
            return [];
        }

        var items = source.Select(element => (Element: element, Optional: state.MaySkip)).ToArray();
        return SliceBuffered(items, state, (start.Value, startFromEnd), (end.Value, endFromEnd));
    }

    private static IEnumerable<Element> SliceBuffered((Element Element, bool Optional)[] items, PageState state,
        (int Offset, bool FromEnd) start, (int Offset, bool FromEnd) end)
    {
        var before = 0;
        var after = items.Count(item => !item.Optional);
        for (var index = 0; index < items.Length; index++)
        {
            var (element, optional) = items[index];
            if (!optional)
            {
                after--;
            }

            var last = items.Length - index - 1;
            var included = start.FromEnd ? after < start.Offset : index >= start.Offset;
            included &= end.FromEnd ? last >= end.Offset : before < end.Offset;
            if (included)
            {
                var uncertain = start.FromEnd ? last >= start.Offset : before < start.Offset;
                uncertain |= end.FromEnd ? after < end.Offset : index >= end.Offset;
                foreach (var current in Replay(state, element, optional || uncertain))
                {
                    yield return current;
                }
            }

            if (!optional)
            {
                before++;
            }
        }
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
