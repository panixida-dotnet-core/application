using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageFlow
{
    private void PropagateExceptions(Step current, PageState state, PageState? caller, Action<PageState>? faulted)
    {
        var block = current.Block;
        if (HandledLocally(block))
        {
            return;
        }

        var unwound = current.Continuation is null && block.EnclosingRegion.Kind == ControlFlowRegionKind.Finally
            && block.FallThroughSuccessor!.Semantics == ControlFlowBranchSemantics.StructuredExceptionHandling;
        if (faulted is not null)
        {
            if (unwound || block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Throw or ControlFlowBranchSemantics.Rethrow })
            {
                faulted(state);
            }

            return;
        }

        if (state.Exceptional is { } exceptional)
        {
            caller!.RecordException(exceptional);
        }

        if (unwound)
        {
            caller!.RecordException(state);
        }
    }

    private bool HandledLocally(BasicBlock block)
    {
        return handlers[block.Ordinal].Any(handler => handler.Kind == ControlFlowRegionKind.Finally
            || handler.Kind == ControlFlowRegionKind.Catch && (handler.ExceptionType!.SpecialType == SpecialType.System_Object
                || handler.ExceptionType.ToDisplayString() == typeof(Exception).FullName));
    }

    private Step LeaveFilter((Step Source, ControlFlowRegion Handler) filter, BasicBlock destination)
    {
        return destination.Ordinal <= filter.Handler.NestedRegions[0].LastBlockOrdinal
            ? GetStep(destination, null, filter)
            : EnterHandler(filter.Source, filter.Handler, destination);
    }

    private Step EnterHandler(Step current, ControlFlowRegion handler, BasicBlock destination)
    {
        var finalizers = new Stack<ControlFlowRegion>();
        var continuation = handler.Kind == ControlFlowRegionKind.Finally ? null : current.Continuation;
        for (var region = current.Block.EnclosingRegion; region != handler.EnclosingRegion; region = region.EnclosingRegion!)
        {
            if (region.Kind == ControlFlowRegionKind.Finally)
            {
                continuation = null;
            }
            else if (region.Kind == ControlFlowRegionKind.Try && region.EnclosingRegion!.Kind == ControlFlowRegionKind.TryAndFinally
                && region.EnclosingRegion != handler.EnclosingRegion)
            {
                finalizers.Push(region.EnclosingRegion.NestedRegions[1]);
            }
        }

        var target = GetStep(destination, continuation);
        foreach (var finalizer in finalizers)
        {
            target = GetStep(graph.Blocks[finalizer.FirstBlockOrdinal], target);
        }

        return target;
    }

    private static IEnumerable<(int From, ControlFlowRegion Handler)> Handlers(ControlFlowRegion region)
    {
        foreach (var nested in region.NestedRegions)
        {
            foreach (var edge in Handlers(nested))
            {
                yield return edge;
            }
        }

        if (region.Kind is ControlFlowRegionKind.TryAndCatch or ControlFlowRegionKind.TryAndFinally)
        {
            var sources = new List<ControlFlowRegion> { region.NestedRegions[0] };
            foreach (var handler in region.NestedRegions.Skip(1))
            {
                foreach (var block in sources.SelectMany(Blocks))
                {
                    yield return (block, handler);
                }

                if (handler.Kind == ControlFlowRegionKind.FilterAndHandler)
                {
                    sources.Add(handler.NestedRegions[0]);
                }
            }
        }
    }

    private static IEnumerable<int> Blocks(ControlFlowRegion region)
    {
        return Enumerable.Range(region.FirstBlockOrdinal, region.LastBlockOrdinal - region.FirstBlockOrdinal + 1);
    }
}
