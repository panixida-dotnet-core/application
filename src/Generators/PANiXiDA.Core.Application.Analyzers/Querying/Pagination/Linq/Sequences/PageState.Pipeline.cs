using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Collections;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Iterator = (Microsoft.CodeAnalysis.IMethodSymbol Method, Microsoft.CodeAnalysis.Operations.IInvocationOperation Factory,
    Microsoft.CodeAnalysis.Operations.IInvocationOperation Cursor, int Order, object? Pipeline);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const string ElementParameter = "element";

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
            (ParameterNames.Comparer or ParameterNames.DefaultValue or ParameterNames.ResultSelector or ParameterNames.OuterKeySelector or ParameterNames.InnerKeySelector))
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
            var fallback = call.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == ParameterNames.DefaultValue);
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
        if (contents.Contains(SequenceStorage.UnknownLength))
        {
            return null;
        }

        var length = contents.OfType<long>().FirstOrDefault();
        var omitted = Math.Max(0, length - SequenceStorage.MaximumTrackedLength - PageIteration.PreviousSkips(pipeline));
        return (int)Math.Max(0, count.Value - omitted);
    }

    private Iterator[] Inputs(IInvocationOperation call, IArgumentOperation argument)
    {
        if (argument.Parameter!.Name == ElementParameter && PageIteration.Combines(call))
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
        arrays[site] = empty ? tuples.Create([]) : SequenceValues([(null, false), (null, true)]).Add(SequenceStorage.UnknownLength);
        return new Iterator(call.TargetMethod, call, call, 0, site);
    }

    private IEnumerable<Iterator> Sources(IOperation? source, IInvocationOperation call)
    {
        var value = Origin(source);
        var allocations = Allocations(value).Select(site => new Iterator(call.TargetMethod, call, call, 0, site));
        return (value ?? Origins.Empty).OfType<Iterator>().Concat(allocations);
    }

    private IEnumerable<Iterator> Iterators(IOperation? source) => (Origin(source) ?? Origins.Empty).OfType<Iterator>();
}
