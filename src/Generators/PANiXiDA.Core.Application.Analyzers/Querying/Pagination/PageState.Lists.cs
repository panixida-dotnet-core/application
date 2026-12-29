using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private static bool IsList(INamedTypeSymbol type)
    {
        return (type.MetadataName == typeof(List<>).Name || type.MetadataName == typeof(IList<>).Name
            || type.MetadataName == typeof(ICollection<>).Name) && type.ContainingNamespace.ToDisplayString() == typeof(List<>).Namespace;
    }

    private IEnumerable<Origins?> Items(IOperation source) => tuples.Elements(ArrayContents(Origin(source)));

    private bool UpdateList(IInvocationOperation call)
    {
        if (!IsList(call.TargetMethod.ContainingType))
        {
            return false;
        }

        foreach (var site in Allocations(Origin(call.Instance)).ToArray())
        {
            var values = tuples.Elements(arrays[site]).ToList();
            if (!Mutate(values, call))
            {
                return false;
            }

            changedSlots = changedSlots.Add((site, (int?)null));
            arrays[site] = tuples.Create(values);
        }

        return true;
    }

    private bool Mutate(List<Origins?> values, IInvocationOperation call)
    {
        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        switch (call.TargetMethod.Name)
        {
            case nameof(List<object>.Add):
                values.Add(StoreValue(arguments[0]));
                break;
            case nameof(List<object>.AddRange):
                values.AddRange(Items(arguments[0]));
                break;
            case nameof(List<object>.Clear):
                values.Clear();
                break;
            case nameof(List<object>.Reverse) when arguments.Length == 0:
                values.Reverse();
                break;
            case nameof(List<object>.Insert) when arguments[0].ConstantValue.Value is int slot && (uint)slot <= values.Count:
                values.Insert(slot, StoreValue(arguments[1]));
                break;
            case nameof(List<object>.RemoveAt) when arguments[0].ConstantValue.Value is int position && (uint)position < values.Count:
                values.RemoveAt(position);
                break;
            case nameof(List<object>.Remove):
            case nameof(List<object>.RemoveAll):
            case nameof(List<object>.RemoveRange):
            case nameof(List<object>.RemoveAt):
            case nameof(List<object>.InsertRange):
            case nameof(List<object>.Insert):
            case nameof(List<object>.Reverse):
            case nameof(List<object>.Sort):
                values.Clear();
                values.Add(null);
                break;
            default:
                return false;
        }

        return true;
    }
}
