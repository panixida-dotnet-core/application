using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Entry = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, int Position, object? Key, bool Optional);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private const string GetValueOrDefault = "GetValueOrDefault";

    internal void StoreDictionary(IInvocationOperation call, List<(Origins? Value, bool Optional)> entries, List<object> keys)
    {
        Select(call, AllocateStorage(call, SequenceValues(entries).Union(keys)));
    }

    private Origins? ReadDictionary(IInvocationOperation call)
    {
        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).ToArray();
        var source = Origin(arguments[0].Value);
        var fallback = arguments.Length == 3 ? Origin(arguments[2].Value) : null;
        return DictionaryValue(source, arguments[1].Value, fallback);
    }

    private Origins? DictionaryValue(Origins? source, IOperation key, Origins? fallback)
    {
        var values = Allocations(source).Select(site => FindEntry(site, key, fallback));
        return MergeValues(values.DefaultIfEmpty(fallback));
    }

    private Origins? FindEntry(Allocation site, IOperation key, Origins? fallback)
    {
        if (!key.ConstantValue.HasValue)
        {
            return null;
        }

        var contents = arrays[site];
        var candidates = new List<Origins?>();
        var found = false;
        foreach (var entry in contents.OfType<Entry>())
        {
            var identity = PageCalls.DistinctKey(entry.Call, key.ConstantValue.Value, this);
            if (entry.Key is null || Equals(identity, entry.Key))
            {
                candidates.Add(tuples.Get(contents, entry.Position));
                found |= entry.Key is not null && !entry.Optional;
            }
        }

        if (!found)
        {
            candidates.Add(fallback);
        }

        return MergeValues(candidates);
    }
}
