using Microsoft.CodeAnalysis.FlowAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal static class PageFlow
{
    internal static ILookup<int, BasicBlock> Successors(ControlFlowGraph graph)
    {
        var edges = graph.Blocks.SelectMany(block => block.Predecessors).SelectMany(ThroughFinally);
        return edges.Concat(Handlers(graph.Root))
            .Where(edge => graph.Blocks[edge.To].IsReachable)
            .ToLookup(edge => edge.From, edge => graph.Blocks[edge.To]);
    }

    private static IEnumerable<(int From, int To)> ThroughFinally(ControlFlowBranch branch)
    {
        var source = branch.Source.Ordinal;
        foreach (var region in branch.FinallyRegions)
        {
            yield return (source, region.FirstBlockOrdinal);
            source = region.LastBlockOrdinal;
        }

        yield return (source, branch.Destination!.Ordinal);
    }

    private static IEnumerable<(int From, int To)> Handlers(ControlFlowRegion region)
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
            var body = region.NestedRegions[0];
            foreach (var handler in region.NestedRegions.Skip(1))
            {
                for (var block = body.FirstBlockOrdinal; block <= body.LastBlockOrdinal; block++)
                {
                    yield return (block, handler.FirstBlockOrdinal);
                }
            }
        }
    }
}
