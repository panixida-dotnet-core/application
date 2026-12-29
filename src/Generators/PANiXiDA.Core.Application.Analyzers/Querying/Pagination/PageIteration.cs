using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageIteration(IMethodSymbol method, IInvocationOperation factory, IInvocationOperation cursor,
    int block, int offset, bool advance, bool disposing = false)
{
    internal IMethodSymbol Method { get; } = method;
    internal IInvocationOperation Factory { get; } = factory;
    internal IInvocationOperation Cursor { get; } = cursor;
    internal int Block { get; } = block;
    internal int Offset { get; } = offset;
    internal bool Disposing { get; } = disposing;
    internal bool Advance { get; } = advance;
}
