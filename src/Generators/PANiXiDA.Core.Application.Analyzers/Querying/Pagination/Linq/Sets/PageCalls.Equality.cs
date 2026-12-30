using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private static bool? Duplicate(IInvocationOperation call, IOperation? item, Positions counts, PageState state)
    {
        var key = item is { ConstantValue.HasValue: true } ? SequenceKeys.StorageKey(call, item.ConstantValue.Value) : null;
        if (key is null)
        {
            var seen = counts.Keys.Any(entry => entry.Call == call);
            counts[(call, SequenceKeys.Unknown)] = 1;
            return seen ? null : false;
        }

        counts.TryGetValue((call, key), out var present);
        if (present > 0)
        {
            return true;
        }

        counts[(call, key)] = state.MaySkip ? 0 : 1;
        return counts.ContainsKey((call, SequenceKeys.Unknown)) ? null : false;
    }

    private static bool? Include(PageSet operand, IInvocationOperation call, IOperation? item, PageState state, Positions counts)
    {
        if (operand == PageSet.Observed)
        {
            counts.TryGetValue((call, null), out var seen);
            counts[(call, null)] = state.MaySkip ? seen : 1;
            return true;
        }

        if (operand == PageSet.Fallback)
        {
            return UseFallback(call, counts);
        }

        var building = operand is PageSet.Exclusions or PageSet.Matches;
        if (item is not { ConstantValue.HasValue: true })
        {
            counts[(call, call)] = 1;
            return building ? false : null;
        }

        var key = (call, SequenceKeys.DistinctKey(call, item.ConstantValue.Value, state));
        if (building)
        {
            counts.TryGetValue(key, out var prior);
            counts[key] = state.MaySkip ? prior : 1;
            return false;
        }

        return MatchKey(operand, call, item, state, counts, key);
    }

    private static bool? MatchKey(PageSet operand, IInvocationOperation call, IOperation item, PageState state, Positions counts,
        (IInvocationOperation Call, object? Key) key)
    {
        if (state.MaySkip || counts.ContainsKey((call, call)) || counts.TryGetValue(key, out var membership) && membership == 0)
        {
            return null;
        }

        if (operand == PageSet.Intersection)
        {
            return counts.Remove(key);
        }

        return Duplicate(call, item, counts, state) != true;
    }
}
