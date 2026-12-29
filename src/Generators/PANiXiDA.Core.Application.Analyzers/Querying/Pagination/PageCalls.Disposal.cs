using Microsoft.CodeAnalysis.FlowAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private PageState DisposeIterator(ControlFlowGraph body, PageState state, PageIteration step, BasicBlock? suspended = null)
    {
        for (var region = (suspended ?? body.Blocks[step.Block]).EnclosingRegion; region is not null; region = region.EnclosingRegion)
        {
            if (region.Kind == ControlFlowRegionKind.TryAndFinally)
            {
                state = Unwind(body, region.NestedRegions[1], state);
            }
        }

        state.Suspend(step, body.Blocks.Last(), 0);
        return state;
    }

    private PageState Unwind(ControlFlowGraph body, ControlFlowRegion finalizer, PageState state)
    {
        var result = state;
        new PageFlow(body, finalizer.FirstBlockOrdinal).Traverse(state, (block, current) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var operation in PageInput.Operations(block).SelectMany(EvaluationOrder))
            {
                current.Track(operation, this);
            }

            if (block.Ordinal == finalizer.LastBlockOrdinal)
            {
                result = current;
            }

            return true;
        });

        return result;
    }
}
