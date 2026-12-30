namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

internal static class PageAlternatives
{
    private const int MaximumPaths = 16;

    internal static IEnumerable<PageIteration[]> Expand(PageIteration[] steps)
    {
        var groups = steps.GroupBy(step => step.Order).ToArray();
        var count = 1;
        foreach (var group in groups)
        {
            if (group.Count() > MaximumPaths / count)
            {
                return [Summarize(groups)];
            }

            count *= group.Count();
        }

        IEnumerable<PageIteration[]> paths = [[]];
        foreach (var group in groups)
        {
            paths = paths.SelectMany(_ => group, (prefix, next) => (PageIteration[])[.. prefix, next]);
        }

        return paths;
    }

    private static PageIteration[] Summarize(IEnumerable<IGrouping<int, PageIteration>> groups)
    {
        var operands = new List<PageIteration>();
        foreach (var group in groups)
        {
            var optional = group.Count() > 1;
            foreach (var step in group)
            {
                operands.Add(step.AsOperand(operands.Count, optional));
            }
        }

        return [.. operands];
    }
}
