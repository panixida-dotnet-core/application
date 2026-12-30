using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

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
            IOperation? key;
            var value = element.Value;
            if (selectors.Length == 0)
            {
                if (item is ITupleOperation pair)
                {
                    key = pair.Elements[0];
                    value = state.Elements(element.Value).ElementAtOrDefault(1);
                }
                else
                {
                    var arguments = item?.ChildOperations.OfType<IArgumentOperation>().Select(argument => argument.Value).ToArray() ?? [];
                    key = arguments.ElementAtOrDefault(0);
                    value = state.Element(arguments.ElementAtOrDefault(1));
                }
            }
            else
            {
                key = SelectorKey(selectors[0], Callback(selectors[0], call, state, item), item);
            }

            var identity = key?.ConstantValue is { HasValue: true } literal ? SequenceKeys.StorageKey(call, literal.Value) : null;
            keys.Add((call, entries.Count, identity, state.MaySkip));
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
