using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private bool SortCollection(IInvocationOperation call, PageCalls calls)
    {
        if (call.TargetMethod.Name != nameof(Array.Sort))
        {
            return false;
        }

        var array = call.TargetMethod.ContainingType.SpecialType == SpecialType.System_Array;
        if (!array && !IsList(call.Instance?.Type))
        {
            return false;
        }

        var index = call.Arguments.FirstOrDefault(item => item.Parameter!.Name == "index");
        var count = call.Arguments.FirstOrDefault(item => item.Parameter!.Name is "count" or "length");
        var start = index?.Value.ConstantValue.Value as int?;
        var length = count?.Value.ConstantValue.Value as int?;
        if (start is < 0)
        {
            return true;
        }

        var range = (Start: start ?? 0, Length: index is not null && start is null ? int.MaxValue : length ?? int.MaxValue);
        var keys = array ? call.Arguments.First(item => item.Parameter!.Ordinal == 0).Value : call.Instance;
        var sites = Allocations(Origin(keys)).ToArray();
        var comparison = call.Arguments.FirstOrDefault(item => item.Parameter!.Name is "comparison" or "comparer");
        if (comparison is not null && length is not < 2)
        {
            CompareRange(call, calls, comparison.Value, sites, range, count is not null && length is null);
        }

        Reorder(sites, range);
        var items = call.Arguments.FirstOrDefault(item => item.Parameter!.Name == "items");
        if (items is not null)
        {
            Reorder([.. Allocations(Origin(items.Value))], range);
        }

        return true;
    }

    private void CompareRange(IInvocationOperation call, PageCalls calls, IOperation comparison, Allocation[] sites, (int Start, int Length) range, bool unknownLength)
    {
        if (sites.Length == 0)
        {
            var skipped = Copy();
            calls.CompareItems(call, this, comparison, [default, default]);
            Merge(skipped);
            return;
        }

        foreach (var site in sites)
        {
            var values = ArrayItems(site).Skip(range.Start).Take(range.Length).ToArray();
            if (values.Length < 2)
            {
                continue;
            }

            var optional = unknownLength || sites.Length > 1 || StoredValues(arrays[site]).Count(item => !item.Optional) < range.Start + 2;
            var previous = optional ? Copy() : null;
            calls.CompareItems(call, this, comparison, values);
            if (previous is not null)
            {
                Merge(previous);
            }
        }
    }

    private void Reorder(Allocation[] sites, (int Start, int Length) range)
    {
        foreach (var site in sites)
        {
            var values = StoredValues(arrays[site]).ToList();
            var count = Math.Min(range.Length, values.Count - range.Start);
            if (count < 2)
            {
                continue;
            }

            NormalizePositions(arrays[site], values);
            var merged = MergeValues(values.Skip(range.Start).Take(count).Select(item => item.Value));
            for (var offset = range.Start; offset < range.Start + count; offset++)
            {
                values[offset] = (merged, values[offset].Optional);
                changedSlots = changedSlots.Add((site, (int?)offset));
                UpdateCompletion(site, offset, false);
            }

            arrays[site] = SequenceValues(values);
        }
    }
}
