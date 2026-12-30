namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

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
