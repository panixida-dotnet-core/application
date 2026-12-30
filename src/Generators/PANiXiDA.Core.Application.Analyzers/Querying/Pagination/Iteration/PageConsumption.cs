namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

internal enum PageConsumption
{
    Complete,
    Cached,
    Advance,
    Resume,
    ResumeDispose,
    First,
    Dispose
}
