using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Iterator = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory,
    Microsoft.CodeAnalysis.Operations.IInvocationOperation Cursor, int Order, object? Pipeline);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    internal static bool IsDeferredOperator(IMethodSymbol method)
    {
        return method.IsExtensionMethod && method.Name != nameof(Enumerable.ToLookup) && method.ContainingType.ToDisplayString() == typeof(Enumerable).FullName
            && method.ReturnType.TypeKind == TypeKind.Interface && method.ReturnType.AllInterfaces.Any(type => type.SpecialType == SpecialType.System_Collections_IEnumerable);
    }

    private static readonly HashSet<string> ShortTerminals =
        [nameof(Enumerable.First), nameof(Enumerable.FirstOrDefault), nameof(Enumerable.Any), nameof(Enumerable.All), nameof(Enumerable.Contains),
            nameof(Enumerable.ElementAt), nameof(Enumerable.ElementAtOrDefault)];

    private static readonly HashSet<string> Materializers =
        [
            nameof(Enumerable.ToArray), nameof(Enumerable.ToList), nameof(Enumerable.ToDictionary), nameof(Enumerable.ToLookup), PageIteration.ToHashSet,
            nameof(Enumerable.Count), nameof(Enumerable.LongCount), nameof(Enumerable.Last), nameof(Enumerable.LastOrDefault),
            nameof(Enumerable.Single), nameof(Enumerable.SingleOrDefault), nameof(Enumerable.Sum), nameof(Enumerable.Average),
            nameof(Enumerable.Min), nameof(Enumerable.Max), PageIteration.MinBy, PageIteration.MaxBy, nameof(Enumerable.Aggregate)
        ];
    private readonly Dictionary<(object Source, ISymbol Slot), Origins> frames = [];

    private bool MergeFrames(PageState incoming)
    {
        var changed = false;
        foreach (var group in incoming.frames.GroupBy(item => item.Key.Source))
        {
            var current = frames.Keys.Where(item => item.Source.Equals(group.Key)).ToArray();
            foreach (var key in current.Where(item => !incoming.frames.ContainsKey(item)))
            {
                frames.Remove(key);
                changed = true;
            }

            foreach (var pair in group)
            {
                if (current.Length == 0)
                {
                    frames.Add(pair.Key, pair.Value);
                    changed = true;
                }
                else if (frames.TryGetValue(pair.Key, out var previous) && !pair.Value.IsSubsetOf(previous))
                {
                    frames[pair.Key] = previous.Union(pair.Value);
                    changed = true;
                }
            }
        }

        return changed;
    }

    internal (BasicBlock Block, int Offset, IOperation? Value)? Yielded { get; private set; }

    internal bool MaySkip { get; set; }
    internal PagePairings? Pairings { get; set; }

    internal bool? MatchesType(IOperation? item, ITypeSymbol target)
    {
        while (item is IConversionOperation conversion && PaginationContracts.PreservesRuntimeType(conversion))
        {
            item = conversion.Operand;
        }

        if (item?.ConstantValue is { HasValue: true, Value: null })
        {
            return false;
        }

        if (item?.Type is not { } type)
        {
            return null;
        }

        if (type is INamedTypeSymbol nullable && nullable.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            return contracts.IsRuntimeCompatible(nullable.TypeArguments[0], target) ? null : false;
        }

        if (contracts.IsRuntimeCompatible(type, target))
        {
            return MayBeNull(item, type) ? null : true;
        }

        if (type.TypeKind == TypeKind.Array)
        {
            return contracts.CanNarrowArray(type, target) ? null : false;
        }

        return type.IsSealed ? false : null;
    }

    private static bool MayBeNull(IOperation item, ITypeSymbol type)
    {
        return type.IsReferenceType && type.NullableAnnotation != NullableAnnotation.NotAnnotated
            && item is not (IObjectCreationOperation or IArrayCreationOperation or ILiteralOperation);
    }

    internal void Materialize(IInvocationOperation call, List<(Origins? Value, bool Optional)> values)
    {
        Select(call, AllocateStorage(call, SequenceValues(values)));
    }

    internal bool Suspended { get; private set; }

    internal void Defer(IMethodSymbol method, IInvocationOperation call)
    {
        symbols[call.TargetMethod] = Origins.Empty.Add(new Iterator(method, call, call, 0, null));
        SaveFrame(method, Identity(call), 0, 0);
    }

    internal bool CreateCursor(IInvocationOperation call)
    {
        var instances = StartCursor(call, call.Instance);
        if (instances.IsEmpty)
        {
            return false;
        }

        results[call] = instances;
        return true;
    }

    private Origins StartCursor(IInvocationOperation call, IOperation? receiver)
    {
        var instances = Origins.Empty;
        foreach (var (method, factory, _, order, pipeline) in Sources(receiver, call))
        {
            instances = instances.Add(new Iterator(method, factory, call, order, pipeline));
            cursors[(Identity(call), order)] = Origins.Empty.Add((0, 0));
        }

        cursors[(Identity(call), StageCounters)] = Origins.Empty;
        return instances;
    }

    private static bool HasCursor(Origins? source) => (source ?? Origins.Empty).OfType<Iterator>().Any();

    private Origins? Current(Origins source)
    {
        var result = Origins.Empty;
        foreach (var cursor in source.OfType<Iterator>().Select(entry => entry.Cursor).Distinct())
        {
            if (!frames.TryGetValue((Identity(cursor), cursor.TargetMethod.ReturnType), out var element))
            {
                return null;
            }

            result = result.Union(element);
        }

        return result;
    }

    internal void SetCurrent(IEnumerable<(PageIteration Step, IOperation? Item, Origins? Value)> elements)
    {
        foreach (var group in elements.GroupBy(element => (Identity(element.Step.Cursor), element.Step.Cursor.TargetMethod.ReturnType)))
        {
            Set(frames, group.Key, MergeValues(group.Select(element => element.Value)));
        }
    }

    internal static Origins? MergeValues(IEnumerable<Origins?> values)
    {
        var alternatives = values.ToArray();
        return alternatives.Contains(null) ? null : Origins.Empty.Union(alternatives.SelectMany(item => item!));
    }

    internal IEnumerable<PageIteration> Enumerated(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var disposing = method.Name is nameof(IDisposable.Dispose) or "DisposeAsync";
        if (disposing || method.Name is nameof(System.Collections.IEnumerator.MoveNext) or "MoveNextAsync")
        {
            var consumption = disposing ? PageConsumption.Dispose : PageConsumption.Advance;
            foreach (var step in CursorSteps(Iterators(call.Instance), consumption))
            {
                yield return step;
            }
        }
        else if (SearchesList(call))
        {
            var predicate = Predicate(call);
            foreach (var (function, factory, _, order, pipeline) in InputAlternatives(call, call.Instance!))
            {
                yield return new PageIteration(function, factory, call, (0, 0), PageConsumption.First,
                    (order, method.Name != nameof(List<>.FindAll), predicate), pipeline);
            }
        }
        else if (method.ContainingType.ToDisplayString() == typeof(Enumerable).FullName)
        {
            foreach (var step in EnumerateSource(call))
            {
                yield return step;
            }
        }
    }

    private IEnumerable<PageIteration> CursorSteps(IEnumerable<Iterator> instances, PageConsumption consumption)
    {
        foreach (var (function, factory, cursor, order, pipeline) in instances)
        {
            foreach (var (block, offset) in cursors[(Identity(cursor), order)].OfType<(int, int)>())
            {
                yield return new PageIteration(function, factory, cursor, (block, offset), consumption, (order, true, null), pipeline);
            }
        }
    }

    private const int Inner = -2;

    internal void StartInner(IInvocationOperation stage, Origins? outer)
    {
        cursors[(Identity(stage), Inner)] = StartCursor(stage, stage).Union(tuples.Create([outer]));
    }

    internal PageIteration[] InnerSteps(IInvocationOperation stage, PageConsumption consumption, out Origins? outer)
    {
        cursors.TryGetValue((Identity(stage), Inner), out var sources);
        outer = tuples.Get(sources, 0);
        return [.. CursorSteps((sources ?? Origins.Empty).OfType<Iterator>(), consumption).OrderBy(step => step.Order)];
    }

    internal void CloseInner(IInvocationOperation stage) => cursors.Remove((Identity(stage), Inner));

    internal PageIteration OuterStep(PageIteration step, object? pipeline, PageConsumption consumption)
    {
        var position = cursors[(Identity(step.Cursor), step.Order)].OfType<(int, int)>().First();
        return new PageIteration(step.Method, step.Factory, step.Cursor, position, consumption, (step.Order, true, null), pipeline);
    }

    private IEnumerable<PageIteration> EnumerateSource(IInvocationOperation call)
    {
        var name = call.TargetMethod.Name;
        var first = ShortTerminals.Contains(name);
        if (!first && !Materializers.Contains(name))
        {
            yield break;
        }

        var predicate = Predicate(call);
        foreach (var (function, factory, _, order, pipeline) in Inputs(call, call.Arguments.First(argument => argument.Parameter!.Ordinal == 0)))
        {
            yield return new PageIteration(function, factory, call, (0, 0), PageConsumption.First,
                (order, first, predicate), pipeline);
        }
    }

    internal IEnumerable<PageIteration[]> Operands(IInvocationOperation call, int ordinal)
    {
        var sources = InputAlternatives(call, call.Arguments.First(item => item.Parameter!.Ordinal == ordinal).Value);
        var steps = sources.OrderBy(source => source.Order).Select(source => new PageIteration(source.Method, source.Factory,
            call, (0, 0), PageConsumption.First, (source.Order, false, null), source.Pipeline)).ToArray();
        return PageIteration.Alternatives(steps);
    }

    internal IEnumerable<PageIteration> Nested(IInvocationOperation call)
    {
        foreach (var (function, factory, _, order, pipeline) in Sources(call, call))
        {
            yield return new PageIteration(function, factory, call, (0, 0), PageConsumption.First, (order, false, null), pipeline);
        }
    }

    private object? Predicate(IInvocationOperation call)
    {
        return Selectors(call).FirstOrDefault();
    }

    internal IEnumerable<object> Selectors(IInvocationOperation call)
    {
        return call.Arguments.Where(argument => argument.Parameter!.Type.TypeKind == TypeKind.Delegate)
            .OrderBy(argument => argument.Parameter!.Ordinal)
            .Select(argument => PageDelegates.Callback(Origin(argument.Value), argument.Value));
    }

    private Origins Pipeline(IInvocationOperation call)
    {
        var limit = PageIteration.Bound(call);
        if (limit <= 0 && call.TargetMethod.Name == nameof(Enumerable.Take))
        {
            return Allocate(call, []);
        }

        var predicate = Predicate(call);
        var origins = Origins.Empty;
        var order = 0;
        var arguments = call.Arguments.Where(argument => argument.Parameter!.Name is not
            ("comparer" or "defaultValue" or "resultSelector" or "outerKeySelector" or "innerKeySelector"))
            .OrderBy(argument => argument.Parameter!.Ordinal);
        var reverse = call.TargetMethod.Name == nameof(Enumerable.Prepend) || PageIteration.ReadsSecondFirst(call);
        foreach (var argument in reverse ? arguments.Reverse() : arguments)
        {
            var inputs = Inputs(call, argument).Where(source => !PageIteration.Includes(source.Pipeline, call));
            foreach (var group in inputs.GroupBy(source => source.Order).OrderBy(items => items.Key))
            {
                foreach (var source in group)
                {
                    var bound = EffectiveBound(call, source.Pipeline, limit);
                    var chain = PageIteration.Append(source.Pipeline, call, PageIteration.Operand(call, argument, predicate), bound);
                    origins = origins.Add(source with { Order = order, Pipeline = chain });
                }

                order++;
            }
        }

        if (call.TargetMethod.Name == nameof(Enumerable.DefaultIfEmpty))
        {
            var fallback = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == "defaultValue");
            (IOperation, object?) site = (call, allocationContext);
            arrays[site] = tuples.Create([Origin(fallback?.Value)]);
            var chain = PageIteration.Append(site, call, PageSet.Fallback, limit);
            origins = origins.Add(new Iterator(call.TargetMethod, call, call, order, chain));
        }

        return origins;
    }

    private int? EffectiveBound(IInvocationOperation call, object? pipeline, int? count)
    {
        if (call.TargetMethod.Name != nameof(Enumerable.Skip) || count is not (> 0 and < int.MaxValue)
            || PageIteration.Source(pipeline) is not { } site || !PageIteration.CanExceed(pipeline, count.Value))
        {
            return count;
        }

        var contents = arrays[site];
        if (contents.Contains(UnknownLength))
        {
            return null;
        }

        var length = contents.OfType<long>().FirstOrDefault();
        var omitted = Math.Max(0, length - MaximumTrackedLength - PageIteration.PreviousSkips(pipeline));
        return (int)Math.Max(0, count.Value - omitted);
    }

    private Iterator[] Inputs(IInvocationOperation call, IArgumentOperation argument)
    {
        if (argument.Parameter!.Name == "element" && PageIteration.Combines(call))
        {
            Allocate(argument.Value, [StoreValue(argument.Value)]);
            return [new Iterator(call.TargetMethod, call, call, 0, (argument.Value, allocationContext))];
        }

        return argument.Parameter.Ordinal != 0 && !PageIteration.Combines(call)
            ? [.. Sources(argument.Value, call)]
            : InputAlternatives(call, argument.Value);
    }

    private Iterator[] InputAlternatives(IInvocationOperation call, IOperation source)
    {
        var sources = Sources(source, call).ToArray();
        return sources.Length == 0 ? [UnknownSource(call, source, true), UnknownSource(call, source, false)] : sources;
    }

    private Iterator UnknownSource(IInvocationOperation call, IOperation argument, bool empty)
    {
        object context = (allocationContext, empty);
        var site = (argument, context);
        arrays[site] = empty ? tuples.Create([]) : SequenceValues([(null, false), (null, true)]).Add(UnknownLength);
        return new Iterator(call.TargetMethod, call, call, 0, site);
    }

    private IEnumerable<Iterator> Sources(IOperation? source, IInvocationOperation call)
    {
        var value = Origin(source);
        var allocations = Allocations(value).Select(site => new Iterator(call.TargetMethod, call, call, 0, site));
        return (value ?? Origins.Empty).OfType<Iterator>().Concat(allocations);
    }

    private IEnumerable<Iterator> Iterators(IOperation? source) => (Origin(source) ?? Origins.Empty).OfType<Iterator>();

    internal PageState ResumeIterator(PageIteration step)
    {
        if (step.Consumption == PageConsumption.Complete)
        {
            var resumed = RestoreFrame(step.Method, step.TaskFrame);
            resumed.allocationContext = step.TaskContext;
            return resumed;
        }

        return RestoreFrame(step.Method, Identity(step.Block == 0 ? step.Factory : step.Cursor));
    }

    private PageState RestoreFrame(ISymbol owner, object source)
    {
        var state = Capture();
        foreach (var slot in symbols.Keys.Where(item => SymbolEqualityComparer.Default.Equals(item.ContainingSymbol, owner)))
        {
            state.symbols.Remove(slot);
        }

        foreach (var pair in frames.Where(item => item.Key.Source.Equals(source) && item.Key.Slot is not IMethodSymbol))
        {
            state.symbols[pair.Key.Slot] = pair.Value;
        }

        return state;
    }

    internal void Suspend(PageIteration step, BasicBlock block, int offset, IOperation? value = null)
    {
        Suspended = true;
        Yielded = block.Kind == BasicBlockKind.Exit ? null : (block, offset, value);
        SaveFrame(step.Method, Identity(step.Cursor), block.Ordinal, offset);
        if (cursors.ContainsKey((Identity(step.Cursor), step.Order)))
        {
            cursors[(Identity(step.Cursor), step.Order)] = Origins.Empty.Add((block.Ordinal, offset));
        }
    }

    private void SaveFrame(IMethodSymbol method, object source, int block, int offset)
    {
        foreach (var key in frames.Keys.Where(item => item.Source.Equals(source)).ToArray())
        {
            frames.Remove(key);
        }

        frames[(source, method)] = Origins.Empty.Add((block, offset));
        foreach (var pair in symbols.Where(item => SymbolEqualityComparer.Default.Equals(item.Key.ContainingSymbol, method)))
        {
            frames[(source, pair.Key)] = pair.Value;
        }
    }
}
