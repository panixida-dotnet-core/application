using Microsoft.CodeAnalysis.FlowAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageFlow(ControlFlowGraph graph, int start = 0)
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

    private sealed class Step(BasicBlock block, Step? continuation, (Step Source, ControlFlowRegion Handler)? filter)
    {
        internal BasicBlock Block { get; } = block;
        internal Step? Continuation { get; } = continuation;
        internal (Step Source, ControlFlowRegion Handler)? Filter { get; } = filter;
        internal PageState? State { get; set; }
    }
}
