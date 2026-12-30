using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Storage;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private const string ResultValue = "Value";
    private const string ResultValueOrDefault = "ValueOrDefault";

    private Origins? ReadMember(IOperation member, Origins? source)
    {
        if (member is IFieldReferenceOperation field)
        {
            return ReadField(field, source);
        }

        var property = (IPropertyReferenceOperation)member;
        return property.Property switch
        {
            { IsIndexer: true } => ReadIndex(property, source),
            { ContainingType.IsAnonymousType: true } => tuples.Get(source, AnonymousIndex(property.Property)),
            { Name: nameof(IGrouping<,>.Key) } group when group.ContainingType.MetadataName == typeof(IGrouping<,>).Name => tuples.Get(source, 0),
            { Name: nameof(System.Collections.IEnumerator.Current) } when HasCursor(source) => Current(source!),
            { Name: ResultValue or ResultValueOrDefault } result when contracts.IsResult(result.ContainingType) => source,
            { Name: nameof(Task<>.Result) } task when contracts.IsAwaitable(task.ContainingType) => source,
            _ => IsStorageProperty(property) ? ReadField(property, source) : MatchedMember(member.Type, source)
        };
    }

    private static int AnonymousIndex(IPropertySymbol property)
    {
        return property.ContainingType.GetMembers().OfType<IPropertySymbol>()
            .TakeWhile(member => !SymbolEqualityComparer.Default.Equals(member, property)).Count();
    }

    private Origins? CreatedValue(IObjectCreationOperation creation)
    {
        if (contracts.IsAwaitable(creation.Type!) && creation.Arguments.Length == 1)
        {
            return StoreValue(creation.Arguments[0].Value);
        }

        if (PageSources.IsQuery(creation.Type!, query))
        {
            return NewQuery(creation, creation.Arguments.Any(item => SuppliesMember(item.Value)));
        }

        return StoresInputs(creation.Type!) ? NewQuery((creation, allocationContext), false) : null;
    }

    private Origins? StoreValue(IOperation value) => CopyValue(value, Origin(value));

    private Origins? Origin(IOperation? value)
    {
        if (value is not null && results.TryGetValue(value, out var evaluated))
        {
            return evaluated;
        }

        return value switch
        {
            ISimpleAssignmentOperation assignment => Origin(assignment.Value),
            IArrayCreationOperation array => AllocateArray(array),
            ICollectionExpressionOperation collection => AllocateStorage(collection, SequenceValues([.. collection.Elements.SelectMany(CollectionItems)])),
            IArrayElementReferenceOperation element => ReadArray(element),
            ITupleOperation tuple => tuples.Create(tuple.Elements.Select(StoreValue)),
            IAnonymousObjectCreationOperation creation => tuples.Create(creation.Initializers.Select(StoreValue)),
            IFieldReferenceOperation { Field.ContainingType.IsTupleType: true } field
                => tuples.Get(Origin(field.Instance), PageTuple.Index(field.Field)),
            ILocalReferenceOperation local => ReadSlot(local.Local),
            IParameterReferenceOperation input => ReadSlot(input.Parameter),
            IFlowCaptureReferenceOperation capture => captures.TryGetValue(capture.Id, out var origin) ? origin : null,
            IConversionOperation conversion => StoreValue(conversion.Operand),
            IObjectCreationOperation creation => CreatedValue(creation),
            IFieldReferenceOperation field => ReadField(field, Origin(field.Instance)),
            IPropertyReferenceOperation property => ReadMember(property, Origin(property.Instance)),
            IDelegateCreationOperation creation => Origin(creation.Target),
            IFlowAnonymousFunctionOperation function => PageDelegates.Create(function.Symbol),
            IMethodReferenceOperation reference => PageDelegates.Create(reference.Method, CopyValue(reference.Instance?.Type, reference, Origin(reference.Instance))),
            IBinaryOperation { Type.TypeKind: TypeKind.Delegate } binary
                => PageDelegates.Compose(binary, binary.OperatorKind, Origin(binary.LeftOperand), Origin(binary.RightOperand)),
            IInvocationOperation { Syntax: WithExpressionSyntax copy } clone => Clone(Origin(clone.Instance), copy),
            IInvocationOperation call => Invoke(call),
            _ => null
        };
    }
}
