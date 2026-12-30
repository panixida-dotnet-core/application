using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using MemberSlot = (object Storage, int Position);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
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
                var targets = captureTargets[capture.Id];
                WriteArray(targets, value, ready);
                foreach (var location in targets.OfType<IOperation>())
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
