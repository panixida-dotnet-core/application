using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections.Dictionaries;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sets;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Entry = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, int Position, object? Key, bool Optional);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const int KeyValueArgumentCount = 2;
    private const int ExplicitDefaultArgumentCount = 3;

    private static readonly object Removed = new();
    private const string TryAdd = "TryAdd";

    internal void StoreDictionary(IInvocationOperation call, List<(Origins? Value, bool Optional)> entries, List<object> keys)
    {
        Select(call, AllocateStorage(call, SequenceValues(entries).Union(keys)));
    }

    private bool MutateDictionary(IInvocationOperation call)
    {
        if (call.TargetMethod.Name is not (nameof(Dictionary<,>.Clear) or nameof(Dictionary<,>.Remove)
            or nameof(Dictionary<,>.Add) or TryAdd or nameof(Dictionary<,>.TryGetValue)))
        {
            return false;
        }

        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).ToArray();
        var receiver = call.Instance;
        if (call.TargetMethod.ContainingType.ToDisplayString() == DictionaryMembers.ExtensionsType)
        {
            receiver = arguments[0].Value;
            arguments = [.. arguments.Skip(1)];
        }

        var source = Origin(receiver);
        var sites = DictionarySites(source);
        if (sites.Length == 0)
        {
            return false;
        }

        foreach (var output in arguments.Where(Writable))
        {
            Deconstruct(output.Value, DictionaryValue(source, arguments[0].Value, null));
        }

        foreach (var site in sites)
        {
            var previous = arrays[site];
            var updated = MutatedEntries(site, call.TargetMethod.Name, arguments);
            arrays[site] = sites.Length == 1 ? updated : previous.Union(updated);
        }

        return true;
    }

    private Origins MutatedEntries(Allocation site, string method, IArgumentOperation[] arguments)
    {
        var previous = arrays[site];
        var call = (IInvocationOperation)site.Site;
        switch (method)
        {
            case nameof(Dictionary<,>.Clear):
                return RemoveEntries(previous, null, true);
            case nameof(Dictionary<,>.Remove):
                return RemoveEntries(previous, Identity(call, arguments[0].Value), false);
            case nameof(Dictionary<,>.Add) or TryAdd when arguments.Length == KeyValueArgumentCount:
                var key = arguments[0].Value;
                var value = Origin(arguments[1].Value);
                return WriteEntry(previous, call, Identity(call, key), method == TryAdd ? FindEntry(site, key, value) : value);
            default:
                return previous;
        }
    }

    private Allocation[] DictionarySites(Origins? source)
    {
        return [.. Allocations(source).Where(site => site.Site is IInvocationOperation { TargetMethod.Name: nameof(Enumerable.ToDictionary) })];
    }

    private static object? Identity(IInvocationOperation call, IOperation key)
    {
        return key.ConstantValue.HasValue ? SequenceKeys.StorageKey(call, key.ConstantValue.Value) : null;
    }

    private bool UpdateDictionary(IPropertyReferenceOperation indexer, Origins? source, Origins? value)
    {
        var sites = DictionarySites(source);
        foreach (var site in sites)
        {
            var call = (IInvocationOperation)site.Site;
            var previous = arrays[site];
            var updated = WriteEntry(previous, call, Identity(call, indexer.Arguments[0].Value), value);
            arrays[site] = sites.Length == 1 ? updated : previous.Union(updated);
        }

        return sites.Length != 0;
    }

    private Origins RemoveEntries(Origins previous, object? key, bool clear)
    {
        var entries = previous.OfType<Entry>().ToArray();
        var contents = previous.Except(entries.Cast<object>());
        foreach (var entry in entries)
        {
            var removed = clear || Equals(key, entry.Key) && key is not null;
            if (removed)
            {
                contents = tuples.Set(contents, entry.Position, Origins.Empty.Add(Removed));
            }
        }

        return contents.Union(entries.Select(entry => (object)new Entry(entry.Call, entry.Position, entry.Key,
            clear || key is null || entry.Optional || Equals(key, entry.Key))));
    }

    private Origins WriteEntry(Origins previous, IInvocationOperation call, object? key, Origins? value)
    {
        var entries = previous.OfType<Entry>().ToList();
        var matches = entries.Where(entry => Equals(entry.Key, key)).ToArray();
        var position = matches.Length > 0 ? matches[0].Position : PageTuple.Indices(previous).Count();
        if (key is null && matches.Length != 0)
        {
            value = MergeValues([tuples.Get(previous, position), value]);
        }

        var items = tuples.Set(previous, position, value);
        var kept = entries.Where(entry => entry.Position != position).Cast<object>();
        return items.Union(kept).Add(new Entry(call, position, key, key is null));
    }

    private Origins? ReadDictionary(IInvocationOperation call)
    {
        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).ToArray();
        var source = Origin(arguments[0].Value);
        var fallback = arguments.Length == ExplicitDefaultArgumentCount ? Origin(arguments[ExplicitDefaultArgumentCount - 1].Value) : null;
        return DictionaryValue(source, arguments[1].Value, fallback);
    }

    private Origins? DictionaryValue(Origins? source, IOperation key, Origins? fallback)
    {
        var values = Allocations(source).Select(site => FindEntry(site, key, fallback));
        return MergeValues(values.DefaultIfEmpty());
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
        var optional = false;
        foreach (var entry in contents.OfType<Entry>())
        {
            var identity = SequenceKeys.StorageKey(entry.Call, key.ConstantValue.Value);
            if (entry.Key is null || Equals(identity, entry.Key))
            {
                if (tuples.Get(contents, entry.Position) is not { } value)
                {
                    return null;
                }

                if (!value.Contains(Removed) || value.Count != 1)
                {
                    candidates.Add(value.Remove(Removed));
                }

                found |= entry.Key is not null;
                optional |= entry.Key is not null && entry.Optional;
            }
        }

        if (!found || optional)
        {
            candidates.Add(fallback);
        }

        return MergeValues(candidates);
    }
}
