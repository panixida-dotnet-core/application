using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using FieldSlot = (object Receiver, Microsoft.CodeAnalysis.ISymbol Member);
using MemberSlot = (object Storage, int Position);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private static ISymbol? Slot(IOperation operation)
    {
        return operation switch
        {
            IDeclarationExpressionOperation declaration => Slot(declaration.Expression),
            ILocalReferenceOperation local => local.Local,
            IParameterReferenceOperation input => input.Parameter,
            _ => null
        };
    }

    private bool BindStorage(ISymbol target, IOperation value, PageState? caller = null)
    {
        var targets = (caller ?? this).Storage(value);
        if (targets is null)
        {
            bindings.Remove(target);
            return false;
        }

        if (!targets.Contains(target))
        {
            bindings[target] = targets;
            symbols.Remove(target);
        }

        return true;
    }

    private Origins? Storage(IOperation value)
    {
        if (Slot(value) is { } source)
        {
            return bindings.TryGetValue(source, out var resolved) ? resolved : Origins.Empty.Add(source);
        }

        if (value is IInvocationOperation call && returnedStorage.TryGetValue(call, out var storage))
        {
            return storage;
        }

        if (value is IArrayElementReferenceOperation element)
        {
            return ArraySlots(element);
        }

        if (value is not IFieldReferenceOperation field)
        {
            return null;
        }

        if (field.Instance is null || !field.Field.ContainingType.IsValueType)
        {
            return FieldTargets(field, Origin(field.Instance));
        }

        var position = field.Field.ContainingType.IsTupleType ? PageTuple.Index(field.Field) : MemberIndex(field);
        var receivers = Storage(field.Instance) ?? Origins.Empty;
        return Origins.Empty.Union(receivers.Select(receiver => (object)new MemberSlot(receiver, position)));
    }

    private bool BindReference(ISimpleAssignmentOperation assignment)
    {
        return Slot(assignment.Target) is { } target && BindStorage(target, assignment.Value);
    }

    private Origins? ReadSlot(ISymbol symbol)
    {
        if (symbols.TryGetValue(symbol, out var known))
        {
            return known;
        }

        if (!bindings.TryGetValue(symbol, out var references) || references.IsEmpty)
        {
            return null;
        }

        var result = Origins.Empty;
        foreach (var storage in references)
        {
            var value = ReadLocation(storage);
            if (value is null)
            {
                return null;
            }

            result = result.Union(value);
        }

        return result;
    }

    private Origins? ReadLocation(object storage)
    {
        return storage switch
        {
            ISymbol local => symbols.TryGetValue(local, out var value) ? value : null,
            MemberSlot member => tuples.Get(ReadLocation(member.Storage), member.Position),
            FieldSlot slot => ReadFieldSlot(slot),
            _ => ReadArraySlot(((Allocation, int?))storage)
        };
    }

    private void WriteSlot(ISymbol symbol, Origins? value, bool ready)
    {
        var targets = bindings.TryGetValue(symbol, out var references) ? references : Origins.Empty.Add(symbol);
        WriteStorage(symbol, targets, value, ready);
    }
}
