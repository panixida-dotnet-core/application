using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, Microsoft.CodeAnalysis.IMethodSymbol Predicate, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal enum PageConsumption
{
    Complete,
    Advance,
    First,
    Dispose
}

internal sealed class PageIteration(IMethodSymbol method, IInvocationOperation factory, IInvocationOperation cursor,
    (int Block, int Offset) position, PageConsumption consumption, (int Order, int Limit, IMethodSymbol? Predicate)? terminal = null, object? pipeline = null)
{
    internal IMethodSymbol Method { get; } = method;
    internal IInvocationOperation Factory { get; } = factory;
    internal IInvocationOperation Cursor { get; } = cursor;
    internal int Block { get; } = position.Block;
    internal int Offset { get; } = position.Offset;
    internal int Limit { get; } = terminal?.Limit ?? int.MaxValue;
    internal IMethodSymbol? Predicate { get; } = terminal?.Predicate;
    internal int Order { get; } = terminal?.Order ?? 0;
    internal PageConsumption Consumption { get; } = consumption;
    internal bool Advance => Consumption is PageConsumption.Advance or PageConsumption.First;
    internal IEnumerable<Stage> Stages => Walk(pipeline).Reverse();

    internal static object? Append(object? previous, IInvocationOperation call, IMethodSymbol? predicate)
    {
        if (predicate is null || Walk(previous).Any(stage => stage.Call == call))
        {
            return previous;
        }

        return new Stage(call, predicate, previous);
    }

    private static IEnumerable<Stage> Walk(object? pipeline)
    {
        while (pipeline is Stage stage)
        {
            yield return stage;
            pipeline = stage.Previous;
        }
    }
}
