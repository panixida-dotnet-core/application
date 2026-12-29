using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private void ElementAt(PageIteration[] steps, PageState state)
    {
        var call = steps[0].Cursor;
        var argument = call.Arguments.First(item => item.Parameter!.Name == "index").Value;
        var target = argument.ConstantValue.Value as int?;
        var elements = Compose(steps, state).Select(item => (item.Value, Optional: state.MaySkip));
        if (argument is IUnaryOperation { Operand.ConstantValue.Value: int offset } && !argument.ConstantValue.HasValue)
        {
            target = offset - 1;
            elements = elements.Reverse();
        }

        if (target < 0)
        {
            state.Select(call, null);
            return;
        }

        SelectIndex(call, state, elements, target);
    }

    private static void SelectIndex(IInvocationOperation call, PageState state, IEnumerable<(Origins? Value, bool Optional)> elements, int? target)
    {
        var candidates = new List<Origins?>();
        var earliest = 0;
        var latest = 0;
        PageState? stopped = null;
        foreach (var (value, optional) in elements)
        {
            if (latest >= target.GetValueOrDefault())
            {
                candidates.Add(value);
                if (optional || earliest != target)
                {
                    Collect(ref stopped, state.Copy());
                }
            }

            latest++;
            if (!optional && ++earliest > target)
            {
                break;
            }
        }

        if (stopped is not null)
        {
            state.Merge(stopped);
        }

        var mayMiss = call.TargetMethod.Name == nameof(Enumerable.ElementAtOrDefault) && earliest <= target.GetValueOrDefault(int.MaxValue);
        state.Select(call, candidates.Count == 0 || mayMiss ? null : PageState.MergeValues(candidates));
    }
}
