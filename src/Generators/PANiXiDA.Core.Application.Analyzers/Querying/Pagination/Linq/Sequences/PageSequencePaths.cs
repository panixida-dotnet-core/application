namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sequences;

internal sealed class PageSequencePaths(bool hasZip)
{
    private const int MaxChoices = 4;
    private readonly Stack<int> pending = new();
    private int position;
    private int omitted;

    internal bool? PairElement() => hasZip ? Include() : null;

    internal bool? Include()
    {
        if (position == MaxChoices)
        {
            return null;
        }

        var bit = 1 << position++;
        if (bit > omitted)
        {
            pending.Push(omitted | bit);
        }

        return (omitted & bit) == 0;
    }

    internal bool Next()
    {
        if (pending.Count == 0)
        {
            return false;
        }

        position = 0;
        omitted = pending.Pop();
        return true;
    }
}
