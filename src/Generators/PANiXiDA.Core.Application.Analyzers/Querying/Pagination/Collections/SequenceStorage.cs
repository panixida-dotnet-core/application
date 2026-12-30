namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections;

internal static class SequenceStorage
{
    internal const int ComparisonSize = 2;
    internal const int MaximumTrackedLength = 4096;
    internal static readonly object UnknownLength = new();
}
