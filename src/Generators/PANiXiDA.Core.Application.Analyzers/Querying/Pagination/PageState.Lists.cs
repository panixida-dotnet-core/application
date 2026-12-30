using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private static bool IsList(ITypeSymbol? type)
    {
        return type is INamedTypeSymbol named
            && (named.MetadataName == typeof(List<>).Name || named.MetadataName == typeof(IList<>).Name
                || named.MetadataName == typeof(ICollection<>).Name)
            && named.ContainingNamespace.ToDisplayString() == typeof(List<>).Namespace;
    }

    private static readonly HashSet<string> ListSearches =
    [
        nameof(List<>.Exists), nameof(List<>.TrueForAll), nameof(List<>.Find), nameof(List<>.FindLast),
        nameof(List<>.FindIndex), nameof(List<>.FindLastIndex), nameof(List<>.FindAll)
    ];

    private static bool SearchesList(IInvocationOperation call)
    {
        return ListSearches.Contains(call.TargetMethod.Name) && IsList(call.Instance?.Type);
    }

    private bool UpdateList(IInvocationOperation call, PageCalls calls)
    {
        if (!IsList(call.Instance?.Type) || SearchesList(call))
        {
            return false;
        }

        if (call.TargetMethod.Name == nameof(List<>.ToArray))
        {
            results[call] = AllocateStorage(call, SequenceValues([.. Items(call.Instance!, calls)]));
            return true;
        }

        var sites = Allocations(Origin(call.Instance)).ToArray();
        if (call.TargetMethod.Name is nameof(List<>.ForEach) or nameof(List<>.RemoveAll))
        {
            ApplyListCallbacks(call, calls, sites);
            return true;
        }

        var range = call.TargetMethod.Name is nameof(List<>.AddRange) or nameof(List<>.InsertRange)
            ? Items(call.Arguments.First(argument => argument.Parameter!.Name == "collection").Value, calls).ToArray()
            : [];
        foreach (var site in sites)
        {
            var values = UpdatedItems(site, call, range);
            if (values is null)
            {
                return false;
            }

            arrays[site] = sites.Length == 1 ? SequenceValues(values) : MergeContents(arrays[site], values);
        }

        return true;
    }

    private void ApplyListCallbacks(IInvocationOperation call, PageCalls calls, Allocation[] sites)
    {
        if (sites.Length == 0)
        {
            var skipped = Copy();
            var receiver = call.Instance!;
            AllocateUnknown(receiver, null);
            calls.VisitList(call, this, (receiver, allocationContext));
            Merge(skipped);
            return;
        }

        PageState? result = null;
        foreach (var site in sites)
        {
            var branch = Copy();
            var values = calls.VisitList(call, branch, site);
            branch.arrays[site] = sites.Length == 1 ? SequenceValues(values) : MergeContents(arrays[site], values);
            if (result is null)
            {
                result = branch;
            }
            else
            {
                result.Merge(branch);
            }
        }

        Resume(result!);
    }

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
