using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Stored = (System.Collections.Immutable.ImmutableHashSet<object>? Value, bool Optional);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private void Aggregate(PageIteration[] steps, PageState state, PageState caller)
    {
        var call = steps[0].Cursor;
        var selectors = caller.Selectors(call).ToArray();
        var seed = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == "seed");
        var started = seed is not null;
        var mayBeEmpty = !started;
        var accumulated = caller.Element(seed?.Value);
        foreach (var element in Compose(steps, state))
        {
            if (!started)
            {
                accumulated = element.Value;
                started = true;
                mayBeEmpty = state.MaySkip;
                continue;
            }

            var skipped = mayBeEmpty ? state.Copy() : null;
            state.RecordValue(call, accumulated);
            Callback(selectors[0], call, state, call, element);
            var next = state.Element(call);
            if (skipped is not null)
            {
                state.Merge(skipped);
                next = PageState.MergeValues([element.Value, next]);
            }

            accumulated = state.MaySkip ? PageState.MergeValues([accumulated, next]) : next;
            mayBeEmpty &= state.MaySkip;
        }

        if (selectors.Length > 1)
        {
            state.RecordValue(call, accumulated);
            Callback(selectors[1], call, state, call);
            accumulated = state.Element(call);
        }

        state.Select(call, accumulated);
    }

    internal void SortList(IInvocationOperation call, PageState state, List<Element> elements)
    {
        if (elements.Count < 2 || call.Arguments.Length == 0)
        {
            return;
        }

        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        var start = 0;
        if (call.Arguments.Length == 3)
        {
            if (arguments[1].ConstantValue.Value is int and < 2)
            {
                return;
            }

            start = arguments[0].ConstantValue.Value as int? ?? 0;
        }

        var argument = arguments[arguments.Length - 1];
        var comparison = PageDelegates.Callback(state.Element(argument), argument);
        if ((uint)start < elements.Count - 1)
        {
            Callback(comparison, call, state, Restore(state, elements[start]), elements[start + 1]);
        }
    }

    internal List<Stored> VisitList(IInvocationOperation call, PageState state, Allocation site)
    {
        var callback = state.Selectors(call).First();
        var retained = new List<int>();
        var index = 0;
        var uncertain = false;
        foreach (var (element, optional) in state.BufferedItems(site))
        {
            foreach (var current in Replay(state, element, optional))
            {
                var item = Restore(state, current);
                if (call.TargetMethod.Name == nameof(List<>.ForEach))
                {
                    Callback(callback, call, state, item);
                    retained.Add(index);
                    continue;
                }

                var remove = Matches(callback, call, state, item);
                uncertain |= remove is null;
                if (remove != true)
                {
                    retained.Add(index);
                }
            }

            index++;
        }

        var contents = state.BufferedItems(site).Select(element => (element.Item.Value, element.Optional)).ToArray();
        var kept = retained.Select(position => contents.ElementAtOrDefault(position)).ToList();
        if (uncertain)
        {
            var possible = PageState.MergeValues(kept.Select(item => item.Value));
            return [.. Enumerable.Repeat((possible, true), kept.Count)];
        }

        return kept;
    }
}
