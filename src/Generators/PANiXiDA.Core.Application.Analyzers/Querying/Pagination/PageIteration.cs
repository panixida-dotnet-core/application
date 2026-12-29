using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal enum PageConsumption
{
    Complete,
    Advance,
    First,
    Dispose
}

internal sealed class PageIteration(IMethodSymbol method, IInvocationOperation factory, IInvocationOperation cursor,
    (int Block, int Offset) position, PageConsumption consumption, int order = 0, (int Limit, IMethodSymbol? Predicate)? terminal = null)
{
    internal IMethodSymbol Method { get; } = method;
    internal IInvocationOperation Factory { get; } = factory;
    internal IInvocationOperation Cursor { get; } = cursor;
    internal int Block { get; } = position.Block;
    internal int Offset { get; } = position.Offset;
    internal int Limit { get; } = terminal?.Limit ?? int.MaxValue;
    internal IMethodSymbol? Predicate { get; } = terminal?.Predicate;
    internal int Order { get; } = order;
    internal PageConsumption Consumption { get; } = consumption;
    internal bool Advance => Consumption is PageConsumption.Advance or PageConsumption.First;
}
