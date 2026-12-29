using Microsoft.CodeAnalysis.FlowAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageFlow(ControlFlowGraph graph)
{
    private readonly Dictionary<(BasicBlock Block, Step? Continuation, Step? ThrowSite), Step> steps = [];
    private readonly ILookup<int, ControlFlowBranch> outgoing = graph.Blocks.Where(block => block.IsReachable)
        .SelectMany(block => block.Predecessors).ToLookup(edge => edge.Source.Ordinal);
    private readonly ILookup<int, ControlFlowRegion> handlers = Handlers(graph.Root)
        .Where(edge => graph.Blocks[edge.Handler.FirstBlockOrdinal].IsReachable)
        .ToLookup(edge => edge.From, edge => edge.Handler);

    internal bool Traverse(PageState initial, Func<BasicBlock, PageState, bool> visit)
    {
        var entry = GetStep(graph.Blocks[0], null);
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

    private Step GetStep(BasicBlock block, Step? continuation, Step? throwSite = null)
    {
        var key = (block, continuation, throwSite);
        if (!steps.TryGetValue(key, out var step))
        {
            step = new Step(block, continuation, throwSite);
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
            var target = current.ThrowSite is { } source
                ? LeaveFilter(source, current.Block, branch.Destination!)
                : GetStep(branch.Destination!, current.Continuation);
            foreach (var region in branch.FinallyRegions.Reverse())
            {
                target = GetStep(graph.Blocks[region.FirstBlockOrdinal], target);
            }

            yield return (target, state);
        }

        foreach (var handler in handlers[block.Ordinal])
        {
            var source = current.ThrowSite ?? current;
            var destination = graph.Blocks[handler.FirstBlockOrdinal];
            var target = handler.Kind == ControlFlowRegionKind.FilterAndHandler
                ? GetStep(destination, null, source)
                : EnterHandler(source, handler, destination);
            yield return (target, current.ThrowSite is null ? state.Exceptional ?? state : state);
        }
    }

    private Step LeaveFilter(Step source, BasicBlock current, BasicBlock destination)
    {
        var filter = current.EnclosingRegion;
        while (filter.Kind != ControlFlowRegionKind.Filter)
        {
            filter = filter.EnclosingRegion!;
        }

        return destination.Ordinal <= filter.LastBlockOrdinal
            ? GetStep(destination, null, source)
            : EnterHandler(source, filter.EnclosingRegion!, destination);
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

    private sealed class Step(BasicBlock block, Step? continuation, Step? throwSite)
    {
        internal BasicBlock Block { get; } = block;
        internal Step? Continuation { get; } = continuation;
        internal Step? ThrowSite { get; } = throwSite;
        internal PageState? State { get; set; }
    }
}
