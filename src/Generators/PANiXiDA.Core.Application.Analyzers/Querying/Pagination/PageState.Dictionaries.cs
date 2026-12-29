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

    private bool UpdateDictionary(IPropertyReferenceOperation indexer, Origins? source, Origins? value)
    {
        var sites = Allocations(source).Where(site => site.Site is IInvocationOperation { TargetMethod.Name: nameof(Enumerable.ToDictionary) }).ToArray();
        foreach (var site in sites)
        {
            var call = (IInvocationOperation)site.Site;
            var key = indexer.Arguments[0].Value;
            var identity = key.ConstantValue.HasValue ? PageCalls.DistinctKey(call, key.ConstantValue.Value, this) : null;
            var previous = arrays[site];
            var updated = WriteEntry(previous, call, identity, value);
            arrays[site] = sites.Length == 1 ? updated : previous.Union(updated);
        }

        return sites.Length != 0;
    }

    private Origins WriteEntry(Origins previous, IInvocationOperation call, object? key, Origins? value)
    {
        var entries = previous.OfType<Entry>().ToList();
        var matches = entries.Where(entry => Equals(entry.Key, key)).ToArray();
        var position = matches.Length > 0 ? matches[0].Position : PageTuple.Indices(previous).Count();
        var items = tuples.Set(previous, position, value);
        var kept = entries.Where(entry => entry.Position != position).Cast<object>();
        return items.Union(kept).Add(new Entry(call, position, key, key is null));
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
