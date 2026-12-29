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

    private bool UpdateList(IInvocationOperation call, PageCalls calls)
    {
        if (!IsList(call.Instance?.Type))
        {
            return false;
        }

        var sites = Allocations(Origin(call.Instance)).ToArray();
        var range = call.TargetMethod.Name is nameof(List<>.AddRange) or nameof(List<>.InsertRange)
            ? Items(call.Arguments.First(argument => argument.Parameter!.Name == "collection").Value, calls).ToArray()
            : [];
        foreach (var site in sites)
        {
            var values = UpdatedItems(site, call, calls, range);
            if (values is null)
            {
                return false;
            }

            arrays[site] = sites.Length == 1 ? SequenceValues(values) : MergeContents(arrays[site], values);
        }

        return true;
    }

    private List<Stored>? UpdatedItems(Allocation site, IInvocationOperation call, PageCalls calls, Stored[] range)
    {
        if (call.TargetMethod.Name == nameof(List<>.Sort))
        {
            calls.SortList(call, this, [.. ArrayItems(site)]);
        }

        if (call.TargetMethod.Name is nameof(List<>.RemoveAll) or nameof(List<>.ForEach))
        {
            return calls.VisitList(call, this, site);
        }

        var values = StoredValues(arrays[site]).ToList();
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
            case nameof(List<>.Remove):
            case nameof(List<>.RemoveRange):
            case nameof(List<>.RemoveAt):
            case nameof(List<>.InsertRange):
            case nameof(List<>.Insert):
            case nameof(List<>.Reverse):
            case nameof(List<>.Sort):
                values.Clear();
                values.Add((null, false));
                break;
            default:
                return false;
        }

        return true;
    }
}
