using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using Positions = System.Collections.Generic.Dictionary<(Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Key), int>;
using Stage = (Microsoft.CodeAnalysis.Operations.IInvocationOperation Call, object? Predicate, int? Count, object? Previous);

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal enum PageSet
{
    Observed,
    Fallback,
    Exclusions,
    Matches,
    Difference,
    Intersection,
    Union
}

internal enum PageConsumption
{
    Complete,
    Cached,
    Advance,
    Resume,
    ResumeDispose,
    First,
    Dispose
}

internal sealed class PageIteration(IMethodSymbol method, IInvocationOperation factory, IInvocationOperation cursor,
    (int Block, int Offset) position, PageConsumption consumption, (int Order, bool ShortCircuit, object? Predicate)? terminal = null, object? pipeline = null)
{
    internal const int Buffered = -1;
    internal const string SkipLast = "SkipLast";
    internal const string TakeLast = "TakeLast";
    internal const string ToHashSet = "ToHashSet";
    internal const string MinBy = "MinBy";
    internal const string MaxBy = "MaxBy";
    internal const string DistinctBy = "DistinctBy";
    internal const string OrderAscending = "Order";
    internal const string OrderDescending = "OrderDescending";

    private static readonly HashSet<string> BufferedOperators =
    [
        SkipLast, TakeLast, nameof(Enumerable.Reverse), nameof(Enumerable.OrderBy), nameof(Enumerable.OrderByDescending),
        OrderAscending, OrderDescending, nameof(Enumerable.GroupBy), nameof(Enumerable.Zip), nameof(Enumerable.Join), nameof(Enumerable.GroupJoin)
    ];

    internal PageIteration((IMethodSymbol Method, IInvocationOperation Factory, object? Context) task, (int Block, int Offset) position,
        PageConsumption consumption) : this(task.Method, task.Factory, task.Factory, position, consumption)
    {
        TaskContext = task.Context;
    }

    internal object? TaskContext { get; }
    internal object TaskFrame => (Factory, TaskContext);
    internal IMethodSymbol Method { get; } = method;
    internal IInvocationOperation Factory { get; } = factory;
    internal IInvocationOperation Cursor { get; } = cursor;
    internal int Block { get; } = position.Block;
    internal int Offset { get; } = position.Offset;
    internal bool ShortCircuit { get; } = terminal?.ShortCircuit ?? false;
    internal int MatchLimit => Cursor.TargetMethod.Name switch
    {
        nameof(Enumerable.Single) or nameof(Enumerable.SingleOrDefault) => 2,
        _ => ShortCircuit ? 1 : int.MaxValue
    };

    internal object? Predicate { get; } = terminal?.Predicate;
    internal int Order { get; } = terminal?.Order ?? 0;
    internal PageConsumption Consumption { get; } = consumption;
    internal bool Advance => Consumption is PageConsumption.Advance or PageConsumption.First or PageConsumption.Resume;
    internal IEnumerable<Stage> Pipeline => Walk(pipeline).Reverse();
    internal IEnumerable<Stage> Stages => Pipeline.Where(stage => !Combines(stage.Call) || stage.Predicate is PageSet || Pairs(stage.Call));
    internal Allocation? ArraySource => Source(pipeline);
    internal static Allocation? Source(object? chain) => (Walk(chain).LastOrDefault().Previous ?? chain) as Allocation?;

    internal static long PreviousSkips(object? chain)
    {
        return Walk(chain).Where(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Skip))
            .Sum(stage => (long)Math.Max(0, Bound(stage.Call).GetValueOrDefault()));
    }

    internal static bool CanExceed(object? chain, int count)
    {
        return !Walk(chain).Any(stage => stage.Call.TargetMethod.Name == nameof(Enumerable.Take) && stage.Count <= count);
    }
    internal IInvocationOperation? Buffer => Stages.FirstOrDefault(stage => Buffers(stage.Call)).Call;

    internal static IEnumerable<PageIteration[]> Alternatives(PageIteration[] steps)
    {
        IEnumerable<PageIteration[]> paths = [[]];
        foreach (var group in steps.GroupBy(step => step.Order))
        {
            paths = paths.SelectMany(_ => group, (prefix, next) => (PageIteration[])[.. prefix, next]);
        }

        return paths;
    }

    internal static bool Combines(IInvocationOperation call)
    {
        return call.TargetMethod.Name is nameof(Enumerable.Concat) or nameof(Enumerable.Append) or nameof(Enumerable.Prepend)
            or nameof(Enumerable.Union) or nameof(Enumerable.DefaultIfEmpty) || Pairs(call) || ReadsSecondFirst(call);
    }

    internal static bool Pairs(IInvocationOperation call)
    {
        return call.TargetMethod.Name is nameof(Enumerable.Zip) or nameof(Enumerable.Join) or nameof(Enumerable.GroupJoin);
    }

    internal static bool ReadsSecondFirst(IInvocationOperation call)
    {
        return call.TargetMethod.Name is nameof(Enumerable.Except) or nameof(Enumerable.Intersect);
    }

    internal static object? Operand(IInvocationOperation call, IArgumentOperation argument, object? predicate)
    {
        if (Pairs(call))
        {
            return (argument.Parameter!.Ordinal, predicate);
        }

        var second = argument.Parameter!.Ordinal == 1;
        return call.TargetMethod.Name switch
        {
            nameof(Enumerable.Except) => second ? PageSet.Exclusions : PageSet.Difference,
            nameof(Enumerable.Intersect) => second ? PageSet.Matches : PageSet.Intersection,
            nameof(Enumerable.Union) => PageSet.Union,
            nameof(Enumerable.DefaultIfEmpty) => PageSet.Observed,
            _ => predicate
        };
    }

    internal static int? Bound(IInvocationOperation call)
    {
        return call.TargetMethod.Name is nameof(Enumerable.Take) or nameof(Enumerable.Skip)
            ? call.Arguments.First(argument => argument.Parameter!.Ordinal == 1).Value.ConstantValue.Value as int?
            : int.MaxValue;
    }

    internal static bool? WithinLimit(IInvocationOperation call, int count, Positions counts, bool optional, ref bool exhausted)
    {
        counts.TryGetValue((call, null), out var minimum);
        counts.TryGetValue((call, call), out var maximum);
        counts[(call, null)] = Math.Min(count, optional ? minimum : minimum + 1);
        counts[(call, call)] = Math.Min(count, maximum + 1);
        var skipping = call.TargetMethod.Name == nameof(Enumerable.Skip);
        exhausted |= !skipping && counts[(call, null)] >= count;
        if (minimum < count && maximum >= count)
        {
            return null;
        }

        return skipping == (minimum >= count);
    }

    internal static bool Slices(IInvocationOperation call)
    {
        return call.TargetMethod.Name == nameof(Enumerable.Take) && call.Arguments.Any(argument => argument.Parameter!.Name == "range");
    }

    internal static bool Buffers(IInvocationOperation call)
    {
        return BufferedOperators.Contains(call.TargetMethod.Name) || Secondary(call) || Slices(call);
    }

    internal static bool Secondary(IInvocationOperation call)
    {
        return call.TargetMethod.Name is nameof(Enumerable.ThenBy) or nameof(Enumerable.ThenByDescending);
    }

    internal static bool Includes(object? previous, IInvocationOperation call) => Walk(previous).Any(stage => stage.Call == call);

    internal static object? Append(object? previous, IInvocationOperation call, object? predicate, int? count)
    {
        if (predicate is null && !Buffers(call) && !Combines(call)
            && call.TargetMethod.Name is not (nameof(Enumerable.Distinct) or nameof(Enumerable.OfType) or nameof(Enumerable.Take) or nameof(Enumerable.Skip)))
        {
            return previous;
        }

        return new Stage(call, predicate, count, previous);
    }

    private static IEnumerable<Stage> Walk(object? pipeline)
    {
        while (pipeline is Stage stage)
        {
            yield return stage;
            pipeline = stage.Previous;
        }
    }
}
