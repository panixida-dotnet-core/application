using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Async;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private const int TripleZipSourceCount = 3;

    private IEnumerable<Element> Zip(IInvocationOperation call, object? selector, PageState state, List<IEnumerable<Element>> sources)
    {
        using var first = sources[0].GetEnumerator();
        using var second = sources[1].GetEnumerator();
        using var third = sources.Count == TripleZipSourceCount ? sources[TripleZipSourceCount - 1].GetEnumerator() : null;
        while (first.MoveNext() && second.MoveNext() && third?.MoveNext() != false)
        {
            var left = first.Current;
            var right = second.Current;
            if (selector is null)
            {
                yield return (call, third is null
                    ? state.Tuple([left.Value, right.Value])
                    : state.Tuple([left.Value, right.Value, third.Current.Value]));
            }
            else
            {
                var item = Callback(selector, call, state, Restore(state, left), right);
                yield return (item, state.Element(call));
            }
        }
    }

    internal bool ConsumeTasks(PageIteration[] steps, PageState state)
    {
        PageState? result = null;
        var ready = true;
        var contents = state.Tuple([]);
        foreach (var (alternative, branch) in Branches(steps, state))
        {
            var items = Compose(alternative, branch).Select(element =>
            {
                ready &= branch.CompletedElement(element.Item);
                return (element.Value, branch.MaySkip);
            }).ToList();
            contents = result is null ? state.SequenceValues(items) : state.MergeContents(contents, items);
            Collect(ref result, branch);
        }

        state.Resume(result!);
        state.RecordValue(steps[0].Cursor, PageTaskBatch.Mark(contents));
        return ready;
    }

    private void CompareSequences(IInvocationOperation call, PageState state)
    {
        PageState? result = null;
        var first = state.Operands(call, 0).ToArray();
        var second = state.Operands(call, 1).ToArray();
        foreach (var left in first)
        {
            foreach (var right in second)
            {
                foreach (var branch in SequenceBranches(left.Concat(right), state))
                {
                    ComparePairwise(call, branch, left, right, ref result);
                    Collect(ref result, branch);
                }
            }
        }

        state.Resume(result!);
    }

    private void ComparePairwise(IInvocationOperation call, PageState state, PageIteration[] left, PageIteration[] right, ref PageState? result)
    {
        using var first = Compose(left, state).GetEnumerator();
        using var second = Compose(right, state).GetEnumerator();
        while (first.MoveNext())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!second.MoveNext())
            {
                return;
            }

            var match = EqualItems(call, state, first.Current.Item, second.Current.Item);
            if (match == false)
            {
                return;
            }

            if (match is null)
            {
                Collect(ref result, state.Copy());
            }
        }

        second.MoveNext();
    }

    private static bool? EqualItems(IInvocationOperation call, PageState state, IOperation? first, IOperation? second)
    {
        if (first?.ConstantValue is not { HasValue: true } a || second?.ConstantValue is not { HasValue: true } b)
        {
            return null;
        }

        var equal = Equals(SequenceKeys.DistinctKey(call, a.Value, state), SequenceKeys.DistinctKey(call, b.Value, state));
        return state.MaySkip ? null : equal;
    }
}
