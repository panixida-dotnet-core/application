using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private void MaterializeSet(PageIteration[] steps, PageState state)
    {
        var call = steps[0].Cursor;
        var definite = new HashSet<object?>();
        var values = new List<Origins?>();
        var nonempty = false;
        foreach (var (item, value) in Compose(steps, state))
        {
            var key = item?.ConstantValue is { HasValue: true } literal ? SequenceKeys.ComparisonKey(call, literal.Value) : SequenceKeys.Unknown;
            if (definite.Contains(key))
            {
                continue;
            }

            values.Add(value);
            if (!state.MaySkip)
            {
                nonempty = true;
                if (key != SequenceKeys.Unknown)
                {
                    definite.Add(key);
                }
            }
        }

        var merged = PageState.MergeValues(values);
        var minimum = Math.Max(definite.Count, nonempty ? 1 : 0);
        state.Materialize(call, [.. Enumerable.Range(0, values.Count).Select(index => (merged, index >= minimum))]);
    }
}
