using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private void DictionaryResult(PageIteration[] steps, PageState state, PageState caller)
    {
        var call = steps[0].Cursor;
        var selectors = caller.Selectors(call).ToArray();
        var entries = new List<(Origins? Value, bool Optional)>();
        var keys = new List<object>();
        foreach (var element in Compose(steps, state))
        {
            var item = Restore(state, element);
            var key = selectors.Length == 0 ? item : SelectorKey(selectors[0], Callback(selectors[0], call, state, item), item);
            var identity = key?.ConstantValue is { HasValue: true } literal ? DistinctKey(call, literal.Value, state) : null;
            keys.Add((entries.Count, identity, state.MaySkip));
            var value = element.Value;
            if (selectors.Length > 1)
            {
                Callback(selectors[1], call, state, Restore(state, element));
                value = state.Element(call);
            }

            entries.Add((value, state.MaySkip));
        }

        state.StoreDictionary(call, entries, keys);
    }
}
