using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

using Allocation = (Microsoft.CodeAnalysis.IOperation Site, object? Context);
using FieldSlot = (object Receiver, Microsoft.CodeAnalysis.ISymbol Member);
using MemberSlot = (object Storage, int Position);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly Dictionary<ISymbol, Origins> bindings = new(SymbolEqualityComparer.Default);

    private void Bind(IPatternOperation pattern, Origins? value)
    {
        if (pattern is IDeclarationPatternOperation { DeclaredSymbol: { } local })
        {
            BindVariable(local, value);
        }
        else if (pattern is IBinaryPatternOperation binary)
        {
            Bind(binary.LeftPattern, value);
            Bind(binary.RightPattern, value);
        }
        else if (pattern is INegatedPatternOperation negated)
        {
            Bind(negated.Pattern, value);
        }
        else if (pattern is IRecursivePatternOperation recursive)
        {
            if (recursive.DeclaredSymbol is { } receiver)
            {
                BindVariable(receiver, value);
            }

            BindMembers(recursive, value);
        }
    }

    private void BindVariable(ISymbol variable, Origins? value)
    {
        var local = (ILocalSymbol)variable;
        Set(symbols, local, CopyValue(local.Type, local, value));
    }

    private void BindMembers(IRecursivePatternOperation pattern, Origins? value)
    {
        foreach (var property in pattern.PropertySubpatterns)
        {
            Bind(property.Pattern, ReadMember(property.Member, value));
        }

        for (var index = 0; index < pattern.DeconstructionSubpatterns.Length; index++)
        {
            var element = pattern.DeconstructionSubpatterns[index];
            var origin = pattern.MatchedType.IsTupleType
                ? tuples.Get(value, index)
                : MatchedMember(element.InputType, value);
            Bind(element, origin);
        }
    }

    private Origins? MatchedMember(ITypeSymbol? type, Origins? value)
    {
        return ApplicationSymbolFacts.Same(type, expected) && value is not null && IsValid(value) && !Allocations(value).Any() ? Input : null;
    }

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

    private void WriteStorage(ISymbol symbol, Origins targets, Origins? value, bool ready)
    {
        foreach (var alias in bindings.Where(pair => pair.Value.Overlaps(targets)))
        {
            symbols.Remove(alias.Key);
        }

        WriteArray(targets, value, ready);
        WriteFields(targets, value);
        foreach (var (storage, position) in targets.OfType<MemberSlot>())
        {
            var previous = ReadLocation(storage);
            var updated = tuples.Set(previous, position, value);
            var result = targets.Count == 1 ? updated : MergeValues([previous, updated]);
            WriteStorage(symbol, Origins.Empty.Add(storage), result, ready);
        }

        foreach (var storage in targets.OfType<ISymbol>())
        {
            groupingWrites?.Add(storage);
            completedTasks.Remove(storage);
            if (targets.Count == 1 || value is null)
            {
                Set(symbols, storage, value);
            }
            else if (symbols.TryGetValue(storage, out var existing))
            {
                symbols[storage] = existing.Union(value);
            }
        }

        if (targets.Count != 1)
        {
            Set(symbols, symbol, value);
        }
    }

    private void Deconstruct(IOperation target, Origins? value)
    {
        if (target is IDeclarationExpressionOperation declaration)
        {
            Deconstruct(declaration.Expression, value);
        }
        else if (target is ITupleOperation tuple)
        {
            for (var index = 0; index < tuple.Elements.Length; index++)
            {
                var element = tuple.Elements[index];
                var origin = PageTuple.IsTuple(value) ? tuples.Get(value, index) : MatchedMember(element.Type, value);
                Deconstruct(element, origin);
            }
        }
        else
        {
            Write(target, value);
        }
    }

    private Origins? CopyValue(IOperation target, Origins? value) => CopyValue(target.Type, target, value);

    private Origins? CopyValue(ITypeSymbol? type, object target, Origins? value)
    {
        if (type is INamedTypeSymbol { IsTupleType: true } tuple && value is not null)
        {
            return tuples.Create(tuple.TupleElements.Select((field, index) =>
                CopyValue(field.Type, (target, index), tuples.Get(value, index))));
        }

        return type is { IsValueType: true } && PageSources.IsQuery(type, query)
            ? NewQuery(target, value is not null && IsValid(value))
            : value;
    }

    private void Write(IOperation target, Origins? value, bool byReference = false, bool ready = false)
    {
        if (!byReference)
        {
            value = CopyValue(target, value);
        }

        switch (target)
        {
            case IFlowCaptureReferenceOperation capture:
                foreach (var location in captureTargets[capture.Id].OfType<IOperation>())
                {
                    Write(location, value, byReference, ready);
                }

                break;
            case IPropertyReferenceOperation { Property.IsIndexer: true } indexer:
                var source = Origin(indexer.Instance);
                if (!UpdateDictionary(indexer, source, value))
                {
                    WriteArray(Slots(source, Index(indexer)), value, ready);
                }

                break;
            case IPropertyReferenceOperation property when IsStorageProperty(property):
                WriteField(property, value);
                break;
            case IPropertyReferenceOperation property when Request(property) is { } request:
                UpdateMember(request, value == Input);
                break;
            case IFieldReferenceOperation { Field.ContainingType.IsTupleType: true } field:
                var receiver = field.Instance!;
                Write(receiver, tuples.Set(Origin(receiver), PageTuple.Index(field.Field), value));
                break;
            case IFieldReferenceOperation field:
                WriteField(field, value);
                break;
            case IInvocationOperation call when returnedStorage.TryGetValue(call, out var storage):
                WriteStorage(call.TargetMethod, storage, value, ready);
                break;
            case IArrayElementReferenceOperation element:
                WriteArray(ArraySlots(element), value, ready);
                break;
            case ILocalReferenceOperation local:
                WriteSlot(local.Local, value, ready);
                break;
            case IParameterReferenceOperation input:
                WriteSlot(input.Parameter, value, ready);
                break;
        }
    }
}
