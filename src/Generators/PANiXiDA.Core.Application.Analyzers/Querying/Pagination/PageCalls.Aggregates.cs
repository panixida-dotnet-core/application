using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private void Aggregate(PageIteration[] steps, PageState state, PageState caller)
    {
        var call = steps[0].Cursor;
        var selectors = caller.Selectors(call).ToArray();
        var seed = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == "seed");
        var started = seed is not null;
        var accumulated = caller.Element(seed?.Value);
        foreach (var element in Compose(steps, state))
        {
            if (!started)
            {
                accumulated = element.Value;
                started = true;
                continue;
            }

            state.RecordValue(call, accumulated);
            Callback(selectors[0], call, state, call, element);
            accumulated = state.Element(call);
        }

        if (selectors.Length > 1)
        {
            state.RecordValue(call, accumulated);
            Callback(selectors[1], call, state, call);
            accumulated = state.Element(call);
        }

        state.Select(call, accumulated);
    }

    internal List<Origins?> VisitList(IInvocationOperation call, PageState state, List<Element> elements)
    {
        var callback = state.Selectors(call).First();
        var kept = new List<Origins?>();
        var uncertain = false;
        foreach (var element in elements)
        {
            var item = Restore(state, element);
            if (call.TargetMethod.Name == nameof(List<>.ForEach))
            {
                Callback(callback, call, state, item);
                kept.Add(element.Value);
                continue;
            }

            var remove = Matches(callback, call, state, item);
            uncertain |= remove is null;
            if (remove != true)
            {
                kept.Add(element.Value);
            }
        }

        if (uncertain)
        {
            var possible = PageState.MergeValues(kept);
            return [.. Enumerable.Repeat(possible, kept.Count)];
        }

        return kept;
    }
}
