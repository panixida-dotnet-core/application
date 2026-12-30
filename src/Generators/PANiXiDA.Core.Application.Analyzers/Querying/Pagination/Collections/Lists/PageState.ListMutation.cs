using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private List<Stored>? UpdatedItems(Allocation site, IInvocationOperation call, Stored[] range)
    {
        var values = StoredValues(arrays[site]).ToList();
        if (call.TargetMethod.Name is nameof(List<>.RemoveAt) or nameof(List<>.RemoveRange) or nameof(List<>.Insert) or nameof(List<>.InsertRange))
        {
            NormalizePositions(arrays[site], values);
        }

        var length = values.Count;
        if (!Mutate(values, call, range))
        {
            return null;
        }

        if (changedSlots.Contains((site, call)) && values.Count > length)
        {
            SummarizeGrowth(values, length);
        }

        changedSlots = changedSlots.Add((site, (int?)null)).Add((site, call));
        return values;
    }

    private void NormalizePositions(Origins contents, List<Stored> values)
    {
        var first = values.FindIndex(item => item.Optional);
        if (first < 0)
        {
            return;
        }

        var minimum = values.Count(item => !item.Optional);
        for (var index = first; index < values.Count; index++)
        {
            values[index] = (ReadPosition(contents, index), index >= minimum);
        }
    }

    private static void SummarizeGrowth(List<Stored> values, int length)
    {
        var start = Math.Max(0, length - 1);
        var tail = MergeValues(values.Skip(start).Select(item => item.Value));
        values.RemoveRange(start, values.Count - start);
        values.Add((tail, true));
    }

    internal Origins MergeContents(Origins previous, List<Stored> updated)
    {
        var prior = StoredValues(previous).ToArray();
        if (prior.Length == updated.Count)
        {
            return previous.Union(SequenceValues(updated));
        }

        var shared = Math.Min(prior.Length, updated.Count);
        var tail = MergeValues(prior.Concat(updated).Select(item => item.Value));
        var merged = Enumerable.Range(0, Math.Max(prior.Length, updated.Count)).Select(index =>
            index < shared ? (MergeValues([prior[index].Value, updated[index].Value]), prior[index].Optional || updated[index].Optional) : (tail, true));
        return SequenceValues([.. merged]);
    }

    private bool Mutate(List<Stored> values, IInvocationOperation call, Stored[] range)
    {
        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        switch (call.TargetMethod.Name)
        {
            case nameof(List<>.Add):
                values.Add((StoreValue(arguments[0]), false));
                break;
            case nameof(List<>.AddRange):
                values.AddRange(range);
                break;
            case nameof(List<>.InsertRange) when arguments[0].ConstantValue.Value is int at && (uint)at <= values.Count:
                values.InsertRange(at, range);
                break;
            case nameof(List<>.Clear):
                values.Clear();
                break;
            case nameof(List<>.Reverse) when arguments.Length == 0:
                values.Reverse();
                break;
            case nameof(List<>.Insert) when arguments[0].ConstantValue.Value is int slot && (uint)slot <= values.Count:
                values.Insert(slot, (StoreValue(arguments[1]), false));
                break;
            case nameof(List<>.RemoveAt) when arguments[0].ConstantValue.Value is int position && (uint)position < values.Count:
                values.RemoveAt(position);
                break;
            case nameof(List<>.RemoveRange) when arguments[0].ConstantValue.Value is int start && arguments[1].ConstantValue.Value is int count
                && (uint)start <= values.Count && (uint)count <= values.Count - start:
                values.RemoveRange(start, count);
                break;
            case nameof(List<>.Remove):
            case nameof(List<>.RemoveRange):
            case nameof(List<>.RemoveAt):
            case nameof(List<>.InsertRange):
            case nameof(List<>.Insert):
            case nameof(List<>.Reverse):
                values.Clear();
                values.Add((null, false));
                break;
            default:
                return false;
        }

        return true;
    }
}
