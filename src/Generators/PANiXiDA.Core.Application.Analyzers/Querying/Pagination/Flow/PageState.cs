using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;
using PANiXiDA.Core.Application.Shared;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private static readonly Origins Input = Origins.Empty;
    private readonly PageTuple tuples = new();
    private readonly Dictionary<ISymbol, Origins> symbols = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<CaptureId, Origins> captures = [];
    private readonly Dictionary<CaptureId, Origins> captureTargets = [];
    private readonly HashSet<Origins> restored = [];
    private Origins replaced = Origins.Empty;
    private readonly ITypeSymbol expected;
    private readonly INamedTypeSymbol? query;
    private readonly PaginationContracts contracts;

    internal PageState? Exceptional { get; private set; }

    internal PageState(IEnumerable<IParameterSymbol> parameters, ITypeSymbol expected, INamedTypeSymbol? query, PaginationContracts contracts)
    {
        this.expected = expected;
        this.query = query;
        this.contracts = contracts;
        InitializeInputs(parameters);
    }

    internal void InitializeNestedInputs(IMethodSymbol function)
    {
        var outer = PageInput.Parameters(function).Where(parameter =>
            !SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, function));
        if (!outer.Any(parameter => ApplicationSymbolFacts.Same(parameter.Type, expected)
            || PageSources.IsQuery(parameter.Type, query) && PageSources.Contracts(parameter.Type).Any(contracts.HasPaginationParameters)))
        {
            InitializeInputs(function.Parameters.Where(parameter => parameter.RefKind != RefKind.Out));
        }
    }

    private void InitializeInputs(IEnumerable<IParameterSymbol> parameters)
    {
        foreach (var parameter in parameters)
        {
            if (ApplicationSymbolFacts.Same(parameter.Type, expected))
            {
                bindings.Remove(parameter);
                symbols[parameter] = Input;
            }
            else if (PageSources.IsQuery(parameter.Type, query))
            {
                bindings.Remove(parameter);
                symbols[parameter] = Origins.Empty.Add(new object());
            }
            else if (StoresInputs(parameter.Type))
            {
                symbols[parameter] = NewQuery(parameter, false);
            }
        }
    }

    private PageState(PageState state)
    {
        ReturnsCompletedTask = state.ReturnsCompletedTask;
        groupingWrites = state.groupingWrites;
        completedTasks.UnionWith(state.completedTasks);
        completedSlots.UnionWith(state.completedSlots);
        tuples = state.tuples;
        frames = new(state.frames);
        fields = new(state.fields);
        arrays = new(state.arrays);
        allocationContext = state.allocationContext;
        changedSlots = state.changedSlots;
        cursors = new(state.cursors);
        owners = new(state.owners);
        restored.UnionWith(state.restored);
        bindings = new Dictionary<ISymbol, Origins>(state.bindings, SymbolEqualityComparer.Default);
        replaced = state.replaced;
        expected = state.expected;
        query = state.query;
        contracts = state.contracts;
        symbols = new Dictionary<ISymbol, Origins>(state.symbols, SymbolEqualityComparer.Default);
        captures = new Dictionary<CaptureId, Origins>(state.captures);
        captureTargets = new(state.captureTargets);
    }

    internal PageState Copy() => new(this);

    internal PageState Capture()
    {
        var closure = Copy();
        closure.ReturnsCompletedTask = false;
        closure.captures.Clear();
        closure.captureTargets.Clear();
        return closure;
    }

    internal bool Merge(PageState incoming)
    {
        pendingWork |= incoming.pendingWork;
        var lostCompletion = ReturnsCompletedTask && !incoming.ReturnsCompletedTask;
        ReturnsCompletedTask &= incoming.ReturnsCompletedTask;
        var completed = completedTasks.Count + completedSlots.Count;
        completedSlots.IntersectWith(incoming.completedSlots);
        completedTasks.IntersectWith(incoming.completedTasks);
        var previous = replaced.Count;
        var valid = restored.Count;
        restored.IntersectWith(incoming.restored);
        replaced = replaced.Union(incoming.replaced);
        var changed = lostCompletion || completed != completedTasks.Count + completedSlots.Count;
        changed |= !incoming.changedSlots.IsSubsetOf(changedSlots);
        changedSlots = changedSlots.Union(incoming.changedSlots);
        changed |= Merge(symbols, incoming.symbols);
        changed |= Merge(bindings, incoming.bindings);
        changed |= Merge(fields, incoming.fields);
        changed |= MergeFrames(incoming);
        changed |= MergeStorage(captureTargets, incoming.captureTargets);
        changed |= MergeStorage(arrays, incoming.arrays);
        changed |= MergeStorage(cursors, incoming.cursors);
        return Merge(captures, incoming.captures) || changed || replaced.Count != previous || restored.Count != valid;
    }

    private static bool Merge<TKey>(Dictionary<TKey, Origins> current, Dictionary<TKey, Origins> incoming) where TKey : notnull
    {
        var changed = false;
        foreach (var pair in current.ToArray())
        {
            if (!incoming.TryGetValue(pair.Key, out var other))
            {
                current.Remove(pair.Key);
                changed = true;
            }
            else
            {
                var merged = MergeOrigins(pair.Value, other);
                if (!merged.IsSubsetOf(pair.Value))
                {
                    current[pair.Key] = merged;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static void Set<TKey>(Dictionary<TKey, Origins> sources, TKey key, Origins? value) where TKey : notnull
    {
        if (value is null)
        {
            sources.Remove(key);
        }
        else
        {
            sources[key] = value;
        }
    }
}
