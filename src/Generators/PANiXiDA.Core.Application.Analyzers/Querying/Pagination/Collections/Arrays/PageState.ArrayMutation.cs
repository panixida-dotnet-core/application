using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const int CopyToRangeArgumentCount = 4;
    private const int SimpleCopyArgumentCount = 3;
    private const int RangeCopyDestination = 2;
    private const int RangeCopyOffset = 3;
    private const int FillRangeOffset = 2;
    private const string ArrayFill = "Fill";

    private bool CopyToArray(IInvocationOperation call)
    {
        if (call.TargetMethod.Name != nameof(List<>.CopyTo)
            || !IsList(call.TargetMethod.ContainingType) && call.TargetMethod.ContainingType.SpecialType != SpecialType.System_Array)
        {
            return false;
        }

        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        CopyRange(Origin(call.Instance), arguments);
        return true;
    }

    private void CopyRange(Origins? receiver, IOperation[] arguments)
    {
        var range = arguments.Length == CopyToRangeArgumentCount;
        var source = ArrayContents(receiver);
        var destinationIndex = range ? 1 : 0;
        var destination = Origin(arguments[destinationIndex]);
        var from = range ? Position(arguments[0]) : 0;
        var start = arguments.Length == 1 ? 0 : Position(arguments[destinationIndex + 1]);
        var count = range ? Position(arguments[CopyToRangeArgumentCount - 1]) : PageTuple.Indices(source).Count();
        if (from is null || start is null || count is null || !Allocations(receiver).Any())
        {
            WriteArray(Slots(destination, null), null, false);
            return;
        }

        var required = StoredValues(source).Count(item => !item.Optional);
        var previous = ArrayContents(destination);
        for (var offset = 0; offset < Math.Min(SequenceStorage.MaximumTrackedLength, count.Value); offset++)
        {
            var value = ReadPosition(source, from.Value + offset);
            var target = start.Value + offset;
            if (!range && offset >= required)
            {
                value = MergeValues([value, ReadPosition(previous, target)]);
            }

            WriteArray(Slots(destination, target), value, false);
        }
    }

    private bool UpdateArray(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (method.ContainingType.SpecialType != SpecialType.System_Array ||
            method.Name is not (ArrayFill or nameof(Array.Clear) or nameof(Array.Reverse) or nameof(Array.Copy)))
        {
            return false;
        }

        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        if (method.Name == nameof(Array.Reverse) && arguments.Length == 1)
        {
            ReverseArray(arguments[0]);
            return true;
        }

        var copy = method.Name == nameof(Array.Copy);
        var fill = method.Name == ArrayFill;
        var source = ArrayContents(Origin(arguments[0]));
        var target = copy ? CopyDestination(arguments) : 0;
        var destination = Origin(arguments[target]);
        var (start, count) = ArrayRange(arguments, copy, fill, PageTuple.Indices(source).Count());
        if (start is null || count is null)
        {
            WriteArray(Slots(destination, null), null, false);
            return true;
        }

        var from = copy && target == RangeCopyDestination ? Position(arguments[1]) : 0;
        var end = Math.Min(count.Value, SequenceStorage.MaximumTrackedLength);
        var ready = fill && Completed(arguments[1]);
        for (var index = 0; index < end; index++)
        {
            var item = method.Name switch
            {
                ArrayFill => Origin(arguments[1]),
                nameof(Array.Reverse) => ReadPosition(source, start.Value + count.Value - 1 - index),
                nameof(Array.Copy) when from is int position => ReadPosition(source, position + index),
                _ => null
            };
            WriteArray(Slots(destination, start.Value + index), item, ready);
        }

        return true;
    }

    private void ReverseArray(IOperation array)
    {
        var sites = Allocations(Origin(array)).ToArray();
        foreach (var site in sites)
        {
            var previous = arrays[site];
            var reversed = SequenceValues([.. StoredValues(previous).Reverse()]);
            arrays[site] = sites.Length == 1 ? reversed : previous.Union(reversed);
            changedSlots = changedSlots.Add((site, (int?)null));
            UpdateCompletion(site, null, false);
        }
    }

    private static int CopyDestination(IOperation[] arguments) => arguments.Length == SimpleCopyArgumentCount ? 1 : RangeCopyDestination;

    private static int? Position(IOperation operation) => operation.ConstantValue.Value as int?;

    private static (int? Start, int? Count) ArrayRange(IOperation[] arguments, bool copy, bool fill, int length)
    {
        if (copy)
        {
            return (arguments.Length == SimpleCopyArgumentCount ? 0 : Position(arguments[RangeCopyOffset]), Position(arguments[arguments.Length - 1]));
        }

        var offset = fill ? FillRangeOffset : 1;
        return arguments.Length == offset ? (0, length) : (Position(arguments[offset]), Position(arguments[offset + 1]));
    }
}
