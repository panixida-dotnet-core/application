using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageFlow(ControlFlowGraph graph, int start = 0)
{
    private readonly Dictionary<(BasicBlock Block, Step? Continuation, (Step Source, ControlFlowRegion Handler)? Filter), Step> steps = [];
    private readonly ILookup<int, ControlFlowBranch> outgoing = graph.Blocks.Where(block => block.IsReachable)
        .SelectMany(block => block.Predecessors).ToLookup(edge => edge.Source.Ordinal);
    private readonly ILookup<int, ControlFlowRegion> handlers = Handlers(graph.Root)
        .Where(edge => graph.Blocks[edge.Handler.FirstBlockOrdinal].IsReachable)
        .ToLookup(edge => edge.From, edge => edge.Handler);

    internal bool Traverse(PageState initial, Func<BasicBlock, PageState, bool> visit, PageState? caller = null, Action<PageState>? faulted = null)
    {
        var entry = new Step(graph.Blocks[start], null, null);
        var pending = new Queue<Step>();
        entry.State = initial;
        pending.Enqueue(entry);

        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            var state = current.State!.Copy();
            if (!visit(current.Block, state))
            {
                return false;
            }

            if (state.Suspended)
            {
                continue;
            }

            if (current.Block.FallThroughSuccessor is { Semantics: ControlFlowBranchSemantics.Throw or ControlFlowBranchSemantics.Rethrow })
            {
                state.RecordException(state);
            }

            if (caller is not null || faulted is not null)
            {
                PropagateExceptions(current, state, caller, faulted);
            }

            foreach (var (next, incoming) in Successors(current, state))
            {
                if (next.State is null)
                {
                    next.State = incoming.Copy();
                    pending.Enqueue(next);
                }
                else if (next.State.Merge(incoming))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return true;
    }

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

    private Step GetStep(BasicBlock block, Step? continuation, (Step Source, ControlFlowRegion Handler)? filter = null)
    {
        var key = (block, continuation, filter);
        if (!steps.TryGetValue(key, out var step))
        {
            step = new Step(block, continuation, filter);
            steps.Add(key, step);
        }

        return step;
    }

    private IEnumerable<(Step Step, PageState State)> Successors(Step current, PageState state)
    {
        var block = current.Block;
        if (current.Continuation is { } resume
            && block.FallThroughSuccessor!.Semantics == ControlFlowBranchSemantics.StructuredExceptionHandling)
        {
            yield return (resume, state);
        }

        foreach (var branch in outgoing[block.Ordinal])
        {
            var target = current.Filter is { } filter
                ? LeaveFilter(filter, branch.Destination!)
                : GetStep(branch.Destination!, current.Continuation);
            foreach (var region in branch.FinallyRegions.Reverse())
            {
                target = GetStep(graph.Blocks[region.FirstBlockOrdinal], target);
            }

            yield return (target, state);
        }

        foreach (var handler in handlers[block.Ordinal])
        {
            var source = current.Filter?.Source ?? current;
            var destination = graph.Blocks[handler.FirstBlockOrdinal];
            var target = handler.Kind == ControlFlowRegionKind.FilterAndHandler
                ? GetStep(destination, null, (source, handler))
                : EnterHandler(source, handler, destination);
            yield return (target, current.Filter is null ? state.Exceptional ?? state : state);
        }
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

    private sealed class Step(BasicBlock block, Step? continuation, (Step Source, ControlFlowRegion Handler)? filter)
    {
        internal BasicBlock Block { get; } = block;
        internal Step? Continuation { get; } = continuation;
        internal (Step Source, ControlFlowRegion Handler)? Filter { get; } = filter;
        internal PageState? State { get; set; }
    }
}
