using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private const string ArrayFill = "Fill";

    private bool UpdateArray(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (method.ContainingType.SpecialType != SpecialType.System_Array ||
            method.Name is not (ArrayFill or nameof(Array.Clear) or nameof(Array.Reverse) or nameof(Array.Copy)))
        {
            return false;
        }

        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        var copy = method.Name == nameof(Array.Copy);
        var fill = method.Name == ArrayFill;
        var source = ArrayContents(Origin(arguments[0]));
        var target = copy ? CopyDestination(arguments) : 0;
        var destination = Origin(arguments[target]);
        var items = tuples.Elements(source).ToArray();
        var (start, count) = ArrayRange(arguments, copy, fill, items.Length);
        if (start is null || count is null)
        {
            WriteArray(Slots(destination, null), null, false);
            return true;
        }

        var from = copy && target == 2 ? Position(arguments[1]) : 0;
        var end = Math.Min(count.Value, MaximumTrackedLength);
        var ready = fill && Completed(arguments[1]);
        for (var index = 0; index < end; index++)
        {
            var item = method.Name switch
            {
                ArrayFill => Origin(arguments[1]),
                nameof(Array.Reverse) => items.ElementAtOrDefault(start.Value + count.Value - 1 - index),
                nameof(Array.Copy) when from is int position => items.ElementAtOrDefault(position + index),
                _ => null
            };
            WriteArray(Slots(destination, start.Value + index), item, ready);
        }

        return true;
    }

    private static int CopyDestination(IOperation[] arguments) => arguments.Length == 3 ? 1 : 2;

    private static int? Position(IOperation operation) => operation.ConstantValue.Value as int?;

    private static (int? Start, int? Count) ArrayRange(IOperation[] arguments, bool copy, bool fill, int length)
    {
        if (copy)
        {
            return (arguments.Length == 3 ? 0 : Position(arguments[3]), Position(arguments[arguments.Length - 1]));
        }

        var offset = fill ? 2 : 1;
        return arguments.Length == offset ? (0, length) : (Position(arguments[offset]), Position(arguments[offset + 1]));
    }
}
