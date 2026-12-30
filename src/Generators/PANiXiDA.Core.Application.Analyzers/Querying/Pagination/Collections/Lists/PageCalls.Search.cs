using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;

internal sealed partial class PageCalls
{
    private const string StartIndexParameter = "startIndex";

    private IEnumerable<Element> TerminalItems(PageIteration[] steps, PageState state)
    {
        var step = steps[0];
        var call = step.Cursor;
        if (call.TargetMethod.Name is not (nameof(List<>.FindIndex) or nameof(List<>.FindLastIndex) or nameof(List<>.FindLast)))
        {
            return Compose(steps, state);
        }

        var items = state.BufferedItems(step.ArraySource!.Value).ToArray();
        var reverse = call.TargetMethod.Name != nameof(List<>.FindIndex);
        var start = call.Arguments.FirstOrDefault(item => item.Parameter!.Name == StartIndexParameter);
        var count = call.Arguments.FirstOrDefault(item => item.Parameter!.Name == ParameterNames.Count);
        var offset = start?.Value.ConstantValue.Value as int?;
        var length = count?.Value.ConstantValue.Value as int?;
        var skip = reverse && offset.HasValue ? items.Length - offset.Value - 1 : offset ?? 0;
        var uncertain = start is not null && offset is null || count is not null && length is null;
        var source = reverse ? Enumerable.Reverse(items) : items;
        return source.Skip(skip).Take(length ?? items.Length)
            .SelectMany(item => Replay(state, item.Item, item.Optional || uncertain));
    }
}
