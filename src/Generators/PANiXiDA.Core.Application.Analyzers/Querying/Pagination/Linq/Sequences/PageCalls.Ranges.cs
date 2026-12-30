using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private static IEnumerable<Element> Tail(IInvocationOperation call, IEnumerable<Element> source, PageState state)
    {
        var take = call.TargetMethod.Name == LinqMethods.TakeLast;
        if (call.Arguments.First(argument => argument.Parameter!.Ordinal == 1).Value.ConstantValue.Value is not int count)
        {
            return source.SelectMany(element => Replay(state, element, true));
        }

        if (count <= 0)
        {
            return take ? [] : source;
        }

        if (!take)
        {
            return SkipTail(source, state, count);
        }

        var items = source.Select(element => (Element: element, Optional: state.MaySkip)).ToArray();
        return SliceBuffered(items, state, (count, true), (int.MaxValue, false));
    }

    private static IEnumerable<Element> SkipTail(IEnumerable<Element> source, PageState state, int count)
    {
        var items = new Queue<(Element Item, bool Optional)>();
        var required = 0;
        foreach (var element in source)
        {
            items.Enqueue((element, state.MaySkip));
            required += state.MaySkip ? 0 : 1;
            if (items.Count <= count)
            {
                continue;
            }

            var (item, optional) = items.Dequeue();
            required -= optional ? 0 : 1;
            foreach (var current in Replay(state, item, optional || required < count))
            {
                yield return current;
            }
        }
    }

    private static IEnumerable<Element> Slice(IInvocationOperation call, IEnumerable<Element> source, PageState state)
    {
        var range = call.Arguments.First(argument => argument.Parameter!.Name == ParameterNames.Range).Value as IRangeOperation;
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

            var included = Membership(start, end, (before, index), (after, items.Length - index - 1));
            if (included != false)
            {
                foreach (var current in Replay(state, element, optional || included is null))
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

    private static bool? Membership((int Offset, bool FromEnd) start, (int Offset, bool FromEnd) end,
        (int Minimum, int Maximum) before, (int Minimum, int Maximum) after)
    {
        var included = start.FromEnd ? after.Minimum < start.Offset : before.Maximum >= start.Offset;
        included &= end.FromEnd ? after.Maximum >= end.Offset : before.Minimum < end.Offset;
        if (!included)
        {
            return false;
        }

        var uncertain = start.FromEnd ? after.Maximum >= start.Offset : before.Minimum < start.Offset;
        uncertain |= end.FromEnd ? after.Minimum < end.Offset : before.Maximum >= end.Offset;
        return uncertain ? null : true;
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
