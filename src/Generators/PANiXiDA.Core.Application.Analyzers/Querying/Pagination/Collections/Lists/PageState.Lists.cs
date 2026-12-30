using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private static bool IsList(ITypeSymbol? type)
    {
        return type is INamedTypeSymbol named
            && (named.MetadataName == typeof(List<>).Name || named.MetadataName == typeof(IList<>).Name
                || named.MetadataName == typeof(ICollection<>).Name)
            && named.ContainingNamespace.ToDisplayString() == typeof(List<>).Namespace;
    }

    private static readonly HashSet<string> ListSearches =
    [
        nameof(List<>.Exists), nameof(List<>.TrueForAll), nameof(List<>.Find), nameof(List<>.FindLast),
        nameof(List<>.FindIndex), nameof(List<>.FindLastIndex), nameof(List<>.FindAll)
    ];

    private static bool SearchesList(IInvocationOperation call)
    {
        return ListSearches.Contains(call.TargetMethod.Name) && IsList(call.Instance?.Type);
    }

    private bool UpdateList(IInvocationOperation call, PageCalls calls)
    {
        if (!IsList(call.Instance?.Type) || SearchesList(call))
        {
            return false;
        }

        if (call.TargetMethod.Name == nameof(List<>.ToArray))
        {
            results[call] = AllocateStorage(call, SequenceValues([.. Items(call.Instance!, calls)]));
            return true;
        }

        var sites = Allocations(Origin(call.Instance)).ToArray();
        if (call.TargetMethod.Name is nameof(List<>.ForEach) or nameof(List<>.RemoveAll))
        {
            ApplyListCallbacks(call, calls, sites);
            return true;
        }

        var range = call.TargetMethod.Name is nameof(List<>.AddRange) or nameof(List<>.InsertRange)
            ? Items(call.Arguments.First(argument => argument.Parameter!.Name == ParameterNames.Collection).Value, calls).ToArray()
            : [];
        foreach (var site in sites)
        {
            var values = UpdatedItems(site, call, range);
            if (values is null)
            {
                return false;
            }

            arrays[site] = sites.Length == 1 ? SequenceValues(values) : MergeContents(arrays[site], values);
        }

        return true;
    }

    private void ApplyListCallbacks(IInvocationOperation call, PageCalls calls, Allocation[] sites)
    {
        if (sites.Length == 0)
        {
            var skipped = Copy();
            var receiver = call.Instance!;
            AllocateUnknown(receiver, null);
            calls.VisitList(call, this, (receiver, allocationContext));
            Merge(skipped);
            return;
        }

        PageState? result = null;
        foreach (var site in sites)
        {
            var branch = Copy();
            var values = calls.VisitList(call, branch, site);
            branch.arrays[site] = sites.Length == 1 ? SequenceValues(values) : MergeContents(arrays[site], values);
            if (result is null)
            {
                result = branch;
            }
            else
            {
                result.Merge(branch);
            }
        }

        Resume(result!);
    }
}
