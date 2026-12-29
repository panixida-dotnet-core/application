using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private void CompareSequences(IInvocationOperation call, PageState state)
    {
        PageState? result = null;
        var first = state.Operands(call, 0).ToArray();
        var second = state.Operands(call, 1).ToArray();
        foreach (var left in first)
        {
            foreach (var right in second)
            {
                var branch = state.Copy();
                ComparePairwise(call, branch, left, right, ref result);
                Collect(ref result, branch);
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

        var equal = Equals(DistinctKey(call, a.Value, state), DistinctKey(call, b.Value, state));
        return state.MaySkip ? null : equal;
    }
}
