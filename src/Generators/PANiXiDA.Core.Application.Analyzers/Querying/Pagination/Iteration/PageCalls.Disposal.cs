using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private PageState DisposeIterator(ControlFlowGraph body, PageState state, PageIteration step, BasicBlock? suspended = null,
        IInvocationOperation? disposal = null)
    {
        for (var region = (suspended ?? body.Blocks[step.Block]).EnclosingRegion; region is not null; region = region.EnclosingRegion)
        {
            if (region.Kind == ControlFlowRegionKind.TryAndFinally)
            {
                state = Unwind(body, region.NestedRegions[1], state, step, disposal);
                if (state.Suspended)
                {
                    return state;
                }
            }
        }

        state.Suspend(step, body.Blocks.Last(), 0);
        return state;
    }

    private PageState Unwind(ControlFlowGraph body, ControlFlowRegion finalizer, PageState state, PageIteration step,
        IInvocationOperation? disposal)
    {
        var result = state;
        var resuming = step.Consumption == PageConsumption.ResumeDispose && step.Block >= finalizer.FirstBlockOrdinal;
        var offset = resuming ? step.Offset : 0;
        new PageFlow(body, resuming ? step.Block : finalizer.FirstBlockOrdinal).Traverse(state, (block, current) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = offset;
            offset = 0;
            foreach (var operation in PageInput.Operations(block).SelectMany(Evaluate).Skip(index))
            {
                if (disposal is not null && step.Consumption == PageConsumption.Dispose
                    && current.PauseAt(operation, step.Method, disposal, block, index, step))
                {
                    result = current;
                    return false;
                }

                current.Track(operation, this);
                index++;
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
