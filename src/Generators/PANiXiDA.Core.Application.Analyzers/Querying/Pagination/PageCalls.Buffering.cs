using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Element = (Microsoft.CodeAnalysis.IOperation? Item, System.Collections.Immutable.ImmutableHashSet<object>? Value);
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageCalls
{
    private PageState MoveCursor(IInvocationOperation call, PageIteration step, PageState state, PageIteration[] steps,
        List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        var flatten = step.Stages.Reverse().TakeWhile(stage => !PageIteration.Buffers(stage.Call))
            .FirstOrDefault(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.SelectMany));
        if (flatten.Call is not null)
        {
            return Flatten(call, step, flatten, state.Copy(), elements);
        }

        if (step.Block == 0 && Limited(step.Stages, state.CursorCounts(step)))
        {
            return state.Copy();
        }

        if (step.Block == PageIteration.Buffered)
        {
            return ReadBuffer(step, state.Copy(), elements);
        }

        if (step.Consumption == PageConsumption.Dispose)
        {
            return step.ArraySource is null ? Run(step.Method, call, state, step) : state.Copy();
        }

        if (step.Buffer is not null)
        {
            return Buffer(step, state.Copy(), steps, elements);
        }

        return step.ArraySource is null ? Advance(call, step, state, elements) : AdvanceArray(step, state.Copy(), elements);
    }

    private static bool Limited(IEnumerable<Stage> stages, Positions counts)
    {
        return stages.Any(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Take)
            && counts.TryGetValue((stage.Call, null), out var previous) && previous >= stage.Count);
    }

    private PageState AdvanceArray(PageIteration step, PageState state, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        EnsureIndex();
        state.Buffer(step, [.. state.BufferedItems(step.ArraySource!.Value)], []);
        return ReadBuffer(step, state, elements);
    }

    private PageState ReadBuffer(PageIteration step, PageState state, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        var stages = step.Stages.Reverse().TakeWhile(stage => !PageIteration.Buffers(stage.Call)).Reverse().ToArray();
        var counts = state.CursorCounts(step);
        var offset = step.Offset;
        while (state.ReadBuffer(step, offset, out var element))
        {
            offset++;
            var skipped = state.MaySkip ? state.Copy() : null;
            var item = Restore(state, element);
            var accepted = Filter(stages, state, ref item, counts, out var exhausted);
            if (skipped is not null)
            {
                state.Merge(skipped);
            }

            if (exhausted)
            {
                state.ReadBuffer(step, int.MaxValue, out _);
            }

            if (accepted != false)
            {
                elements.Add((step, item, state.Element(item)));
                break;
            }

            if (exhausted)
            {
                break;
            }
        }

        state.SaveCounts(step, counts);
        return state;
    }

    private static IOperation? Restore(PageState state, Element element)
    {
        if (element.Item is { } item)
        {
            state.RecordValue(item, element.Value);
        }

        return element.Item;
    }

    private PageState Advance(IInvocationOperation call, PageIteration step, PageState state, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        var visited = new HashSet<(int Block, int Offset)>();
        var current = step;
        var counts = state.CursorCounts(step);
        while (true)
        {
            if (Limited(step.Stages, counts))
            {
                var disposal = new PageIteration(step.Method, step.Factory, step.Cursor, (current.Block, current.Offset), PageConsumption.Dispose, (step.Order, true, null));
                return Run(step.Method, step.Factory, state, disposal);
            }

            state = Run(current.Method, call, state, current);
            if (state.Yielded is not { } yielded)
            {
                return state;
            }

            var item = yielded.Value;
            var accepted = Filter(step.Stages, state, ref item, counts, out var exhausted);
            state.SaveCounts(step, counts);
            if (accepted != false || !visited.Add((yielded.Block.Ordinal, yielded.Offset)))
            {
                elements.Add((step, item, state.Element(item)));
                return state;
            }

            if (exhausted)
            {
                return DisposeIterator(functions[step.Method], state, step, yielded.Block);
            }

            current = new PageIteration(step.Method, step.Factory, step.Cursor, (yielded.Block.Ordinal, yielded.Offset), PageConsumption.Advance, (step.Order, true, null));
        }
    }

    private static bool? Duplicate(IInvocationOperation call, IOperation? item, Positions counts, PageState state)
    {
        var key = item is { ConstantValue.HasValue: true } ? StorageKey(call, item.ConstantValue.Value) : null;
        if (key is null)
        {
            var seen = counts.Keys.Any(entry => entry.Call == call);
            counts[(call, UnknownKey)] = 1;
            return seen ? null : false;
        }

        var previous = counts.TryGetValue((call, key), out var present);
        if (present > 0)
        {
            return true;
        }

        counts[(call, key)] = state.MaySkip ? 0 : 1;
        return previous || counts.ContainsKey((call, UnknownKey)) ? null : false;
    }

    internal static object? DistinctKey(IInvocationOperation call, object? value, PageState state)
    {
        var identity = ComparisonKey(call, value);
        if (identity != UnknownKey)
        {
            return identity;
        }

        state.MaySkip = true;
        return value;
    }

    internal static object? StorageKey(IInvocationOperation call, object? value)
    {
        var key = ComparisonKey(call, value);
        return key == UnknownKey ? null : key ?? call;
    }

    private static object? ComparisonKey(IInvocationOperation call, object? value)
    {
        var comparer = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == "comparer")?.Value;
        if (comparer is null || comparer.ConstantValue is { HasValue: true, Value: null })
        {
            return value;
        }

        while (comparer is IConversionOperation conversion)
        {
            comparer = conversion.Operand;
        }

        if (value is string text && comparer is IPropertyReferenceOperation property
            && property.Property.ContainingType.ToDisplayString() == typeof(StringComparer).FullName)
        {
            return property.Property.Name.EndsWith("IgnoreCase", StringComparison.Ordinal) ? text.ToUpperInvariant() : text;
        }

        return UnknownKey;
    }

    private static bool? Include(PageSet operand, IInvocationOperation call, IOperation? item, PageState state, Positions counts)
    {
        if (operand == PageSet.Observed)
        {
            counts.TryGetValue((call, null), out var seen);
            counts[(call, null)] = state.MaySkip ? seen : 1;
            return true;
        }

        if (operand == PageSet.Fallback)
        {
            return UseFallback(call, counts);
        }

        var building = operand is PageSet.Exclusions or PageSet.Matches;
        if (item is not { ConstantValue.HasValue: true })
        {
            counts[(call, call)] = 1;
            return building ? false : null;
        }

        var key = (call, DistinctKey(call, item.ConstantValue.Value, state));
        if (building)
        {
            counts.TryGetValue(key, out var prior);
            counts[key] = state.MaySkip ? prior : 1;
            return false;
        }

        return MatchKey(operand, call, item, state, counts, key);
    }

    private static bool? MatchKey(PageSet operand, IInvocationOperation call, IOperation item, PageState state, Positions counts,
        (IInvocationOperation Call, object? Key) key)
    {
        if (state.MaySkip || counts.ContainsKey((call, call)) || counts.TryGetValue(key, out var membership) && membership == 0)
        {
            return null;
        }

        if (operand == PageSet.Intersection)
        {
            return counts.Remove(key);
        }

        return !Duplicate(call, item, counts, state);
    }

    private static bool? UseFallback(IInvocationOperation call, Positions counts)
    {
        if (!counts.TryGetValue((call, null), out var seen))
        {
            return true;
        }

        return seen > 0 ? false : null;
    }

    private bool? ApplyFilter(object? predicate, IInvocationOperation call, int? count, PageState state, ref IOperation? item,
        Positions counts, ref bool exhausted)
    {
        if (predicate is PageSet operand)
        {
            return Include(operand, call, item, state, counts);
        }

        if (predicate is not null)
        {
            return ApplyStage(predicate, call, state, ref item, counts);
        }

        if (count.HasValue)
        {
            return PageIteration.WithinLimit(call, count.Value, counts, state.MaySkip, ref exhausted);
        }

        return call.TargetMethod.Name == nameof(Enumerable.Take) ? true : null;
    }

    private bool? Filter(IEnumerable<Stage> stages, PageState state, ref IOperation? item, Positions counts, out bool exhausted)
    {
        PageState? rejected = null;
        var result = EvaluateStages(stages, state, ref item, counts, out exhausted, ref rejected);
        if (rejected is not null)
        {
            state.Merge(rejected);
        }

        return result;
    }

    private bool? EvaluateStages(IEnumerable<Stage> stages, PageState state, ref IOperation? item, Positions counts, out bool exhausted,
        ref PageState? rejected)
    {
        exhausted = false;
        foreach (var (call, predicate, count, _) in stages)
        {
            bool? result;
            if (call.TargetMethod.Name is nameof(Enumerable.Distinct) or PageIteration.DistinctBy)
            {
                var key = predicate is null ? item : SelectorKey(predicate, Callback(predicate, call, state, item), item);
                result = !Duplicate(call, key, counts, state);
            }
            else
            {
                result = call.TargetMethod.Name == nameof(Enumerable.OfType)
                    ? state.MatchesType(item, call.TargetMethod.TypeArguments[0])
                    : ApplyFilter(predicate, call, count, state, ref item, counts, ref exhausted);
            }

            if (result == false)
            {
                exhausted |= call.TargetMethod.Name == nameof(Enumerable.TakeWhile);
                return false;
            }

            if (result is null)
            {
                Collect(ref rejected, state.Copy());
            }
        }

        return rejected is null ? true : null;
    }

    private PageState Buffer(PageIteration step, PageState state, PageIteration[] steps, List<(PageIteration Step, IOperation? Item, ImmutableHashSet<object>? Value)> elements)
    {
        if (state.Exhausted(step))
        {
            return state;
        }

        var inputs = steps.Where(input => input.Buffer == step.Buffer).ToArray();
        var last = step.Stages.Last(stage => PageIteration.Buffers(stage.Call));
        state.Buffer(step, [.. Compose(inputs, state, last.Call).Select(item => (item, state.MaySkip))], inputs);
        return ReadBuffer(step, state, elements);
    }
}
