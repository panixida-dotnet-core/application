using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Iteration;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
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

    internal PageState ResumeIterator(PageIteration step)
    {
        if (step.Consumption == PageConsumption.Complete)
        {
            var resumed = RestoreFrame(step.Method, step.TaskFrame);
            resumed.allocationContext = step.TaskContext;
            return resumed;
        }

        var iterator = RestoreFrame(step.Method, Identity(step.Block == 0 ? step.Factory : step.Cursor));
        iterator.allocationContext = (allocationContext, Identity(step.Factory), Identity(step.Cursor));
        return iterator;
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
