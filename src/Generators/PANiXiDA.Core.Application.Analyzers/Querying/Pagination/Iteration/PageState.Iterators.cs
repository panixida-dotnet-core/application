using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Linq.Sequences;

using Iterator = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory,
    Microsoft.CodeAnalysis.Operations.IInvocationOperation Cursor, int Order, object? Pipeline);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const int InnerCursor = -2;

    internal bool MaySkip { get; set; }
    internal PageSequencePaths? SequencePaths { get; set; }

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

        cursors[(Identity(call), CursorSlots.StageCounters)] = Origins.Empty;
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

    internal void StartInner(IInvocationOperation stage, Origins? outer)
    {
        cursors[(Identity(stage), InnerCursor)] = StartCursor(stage, stage).Union(tuples.Create([outer]));
    }

    internal PageIteration[] InnerSteps(IInvocationOperation stage, PageConsumption consumption, out Origins? outer)
    {
        cursors.TryGetValue((Identity(stage), InnerCursor), out var sources);
        outer = tuples.Get(sources, 0);
        return [.. CursorSteps((sources ?? Origins.Empty).OfType<Iterator>(), consumption).OrderBy(step => step.Order)];
    }

    internal void CloseInner(IInvocationOperation stage) => cursors.Remove((Identity(stage), InnerCursor));

    internal PageIteration OuterStep(PageIteration step, object? pipeline, PageConsumption consumption)
    {
        var position = cursors[(Identity(step.Cursor), step.Order)].OfType<(int, int)>().First();
        return new PageIteration(step.Method, step.Factory, step.Cursor, position, consumption, (step.Order, true, null), pipeline);
    }
}
