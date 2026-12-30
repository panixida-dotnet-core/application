using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private static readonly Origins Input = Origins.Empty;
    private readonly PageTuple tuples = new();
    private readonly Dictionary<ISymbol, Origins> symbols = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<CaptureId, Origins> captures = [];
    private readonly Dictionary<CaptureId, Origins> captureTargets = [];
    private readonly HashSet<Origins> restored = [];
    private Origins replaced = Origins.Empty;
    private readonly ITypeSymbol expected;
    private readonly INamedTypeSymbol? query;
    private readonly PaginationContracts contracts;

    internal PageState? Exceptional { get; private set; }

    internal PageState(IEnumerable<IParameterSymbol> parameters, ITypeSymbol expected, INamedTypeSymbol? query, PaginationContracts contracts)
    {
        this.expected = expected;
        this.query = query;
        this.contracts = contracts;
        InitializeInputs(parameters);
    }

    internal void InitializeNestedInputs(IMethodSymbol function)
    {
        var outer = PageInput.Parameters(function).Where(parameter =>
            !SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, function));
        if (!outer.Any(parameter => ApplicationSymbolFacts.Same(parameter.Type, expected)
            || PageSources.IsQuery(parameter.Type, query) && PageSources.Contracts(parameter.Type).Any(contracts.HasPaginationParameters)))
        {
            InitializeInputs(function.Parameters.Where(parameter => parameter.RefKind != RefKind.Out));
        }
    }

    private void InitializeInputs(IEnumerable<IParameterSymbol> parameters)
    {
        foreach (var parameter in parameters)
        {
            if (ApplicationSymbolFacts.Same(parameter.Type, expected))
            {
                bindings.Remove(parameter);
                symbols[parameter] = Input;
            }
            else if (PageSources.IsQuery(parameter.Type, query))
            {
                bindings.Remove(parameter);
                symbols[parameter] = Origins.Empty.Add(new object());
            }
            else if (StoresInputs(parameter.Type))
            {
                symbols[parameter] = NewQuery(parameter, false);
            }
        }
    }

    private PageState(PageState state)
    {
        groupingWrites = state.groupingWrites;
        completedTasks.UnionWith(state.completedTasks);
        completedSlots.UnionWith(state.completedSlots);
        tuples = state.tuples;
        frames = new(state.frames);
        fields = new(state.fields);
        arrays = new(state.arrays);
        allocationContext = state.allocationContext;
        changedSlots = state.changedSlots;
        cursors = new(state.cursors);
        owners = new(state.owners);
        restored.UnionWith(state.restored);
        bindings = new Dictionary<ISymbol, Origins>(state.bindings, SymbolEqualityComparer.Default);
        replaced = state.replaced;
        expected = state.expected;
        query = state.query;
        contracts = state.contracts;
        symbols = new Dictionary<ISymbol, Origins>(state.symbols, SymbolEqualityComparer.Default);
        captures = new Dictionary<CaptureId, Origins>(state.captures);
        captureTargets = new(state.captureTargets);
    }

    internal PageState Copy() => new(this);

    internal PageState Capture()
    {
        var closure = Copy();
        closure.captures.Clear();
        closure.captureTargets.Clear();
        return closure;
    }

    internal bool Merge(PageState incoming)
    {
        pendingWork |= incoming.pendingWork;
        ReturnsCompletedTask &= incoming.ReturnsCompletedTask;
        var completed = completedTasks.Count + completedSlots.Count;
        completedSlots.IntersectWith(incoming.completedSlots);
        completedTasks.IntersectWith(incoming.completedTasks);
        var previous = replaced.Count;
        var valid = restored.Count;
        restored.IntersectWith(incoming.restored);
        replaced = replaced.Union(incoming.replaced);
        var changed = completed != completedTasks.Count + completedSlots.Count;
        changed |= !incoming.changedSlots.IsSubsetOf(changedSlots);
        changedSlots = changedSlots.Union(incoming.changedSlots);
        changed |= Merge(symbols, incoming.symbols);
        changed |= Merge(bindings, incoming.bindings);
        changed |= Merge(fields, incoming.fields);
        changed |= MergeFrames(incoming);
        changed |= MergeStorage(captureTargets, incoming.captureTargets);
        changed |= MergeStorage(arrays, incoming.arrays);
        changed |= MergeStorage(cursors, incoming.cursors);
        return Merge(captures, incoming.captures) || changed || replaced.Count != previous || restored.Count != valid;
    }

    private static bool Merge<TKey>(Dictionary<TKey, Origins> current, Dictionary<TKey, Origins> incoming) where TKey : notnull
    {
        var changed = false;
        foreach (var pair in current.ToArray())
        {
            if (!incoming.TryGetValue(pair.Key, out var other))
            {
                current.Remove(pair.Key);
                changed = true;
            }
            else if (!other.IsSubsetOf(pair.Value))
            {
                current[pair.Key] = pair.Value.Union(other);
                changed = true;
            }
        }

        return changed;
    }

    internal void Track(IOperation operation, PageCalls calls)
    {
        switch (operation)
        {
            case IInvocationOperation { TargetMethod.Name: "TryGetValue" } call when contracts.IsResult(call.TargetMethod.ContainingType):
                Deconstruct(call.Arguments[0].Value, Origin(call.Instance));
                break;
            case IInvocationOperation { TargetMethod.Name: nameof(System.Collections.IEnumerable.GetEnumerator) or "GetAsyncEnumerator" } cursor
                when CreateCursor(cursor):
                RecordException(this);
                break;
            case IInvocationOperation scheduled when contracts.IsTaskRun(scheduled.TargetMethod):
                Schedule(scheduled);
                RecordException(this);
                break;
            case IInvocationOperation batch when contracts.IsWhenAll(batch.TargetMethod):
                ConsumeBatch(batch, calls);
                RecordException(this);
                break;
            case IInvocationOperation mutation when SortCollection(mutation, calls) || UpdateArray(mutation) || MutateDictionary(mutation) || UpdateList(mutation, calls):
                RecordException(this);
                break;
            case IInvocationOperation invocation:
                if (!calls.Apply(invocation, this))
                {
                    InvalidateArguments(invocation.Arguments);
                    RecordException(this);
                }

                break;
            case IObjectCreationOperation creation when IsList(creation.Type):
                results[creation] = AllocateStorage(creation, SequenceValues([.. creation.Arguments.Where(argument => argument.Parameter!.Name == "collection").SelectMany(argument => Items(argument.Value, calls))]));
                RecordException(this);
                break;
            case IObjectCreationOperation creation:
                if (creation.Arguments.Any(Writable))
                {
                    results[creation] = Origin(creation);
                    InvalidateArguments(creation.Arguments);
                }

                RecordException(this);
                break;
            case IArgumentOperation { Parameter.RefKind: RefKind.None } argument:
                results[argument.Value] = StoreValue(argument.Value);
                if (Completed(argument.Value))
                {
                    completedArguments.Add(argument);
                }

                break;
            case IAwaitOperation awaited:
                calls.Await(awaited, awaited.Operation, this);
                RecordException(this);
                break;
            case IPropertyReferenceOperation { Property.Name: nameof(Task<>.Result) } result when contracts.IsAwaitable(result.Property.ContainingType):
                calls.Await(result, result.Instance, this);
                RecordException(this);
                break;
            case IPropertyReferenceOperation or IArrayElementReferenceOperation or IThrowOperation:
                RecordException(this);
                break;
            case ISpreadOperation spread:
                Expand(spread, calls);
                break;
            case IFlowCaptureOperation capture:
                captureTargets[capture.Id] = Origins.Empty.Add(capture.Value);
                Set(captures, capture.Id, CopyValue(capture.Value, Origin(capture.Value)));
                break;
            case IIsPatternOperation test:
                Bind(test.Pattern, Origin(test.Value));
                break;
            case ICompoundAssignmentOperation { Type.TypeKind: TypeKind.Delegate } update:
                Write(update.Target, PageDelegates.Compose(update, update.OperatorKind, Origin(update.Target), Origin(update.Value)));
                break;
            case IIncrementOrDecrementOperation increment:
                TrackGroupingWrite(increment.Target);
                break;
            case ICompoundAssignmentOperation compound:
                TrackGroupingWrite(compound.Target);
                break;
            case ISimpleAssignmentOperation { IsRef: true } assignment when BindReference(assignment):
                break;
            case ISimpleAssignmentOperation assignment:
                Assign(assignment);
                break;
            case IDeconstructionAssignmentOperation assignment:
                Deconstruct(assignment.Target, Origin(assignment.Value));
                break;
        }
    }

    private void UpdateMember(Origins request, bool isInput)
    {
        if (!isInput)
        {
            replaced = replaced.Union(request);
            restored.RemoveWhere(alias => alias.Overlaps(request));
        }
        else if (request.Count == 1)
        {
            replaced = replaced.Except(request);
        }
        else
        {
            restored.Add(request);
        }
    }

    private static void Set<TKey>(Dictionary<TKey, Origins> sources, TKey key, Origins? value) where TKey : notnull
    {
        if (value is null)
        {
            sources.Remove(key);
        }
        else
        {
            sources[key] = value;
        }
    }

    internal bool IsInput(IOperation? operation) => Origin(operation) == Input;

    private Origins? Request(IPropertyReferenceOperation property)
    {
        return property.Property.Name == expected.Name ? Origin(property.Instance) : null;
    }

    private Origins NewQuery(object identity, bool forwarded)
    {
        replaced = forwarded ? replaced.Remove(identity) : replaced.Add(identity);
        return Origins.Empty.Add(identity);
    }

    private bool IsValid(Origins request) => !replaced.Overlaps(request) || restored.Contains(request);

    private Origins? Invoke(IInvocationOperation call, Origins? receiver = null)
    {
        if (call.TargetMethod.Name == nameof(Comparer<>.Create) && call.TargetMethod.ContainingType.MetadataName == typeof(Comparer<>).Name)
        {
            return Origin(call.Arguments[0].Value);
        }

        if (call.TargetMethod.Name == GetValueOrDefault && call.TargetMethod.ContainingType.ToDisplayString() == "System.Collections.Generic.CollectionExtensions")
        {
            return ReadDictionary(call);
        }

        if (contracts.IsWhenAll(call.TargetMethod))
        {
            return ArrayContents(Origin(call.Arguments[0].Value));
        }

        if (contracts.IsFromResult(call.TargetMethod) || contracts.IsSuccess(call.TargetMethod))
        {
            return StoreValue(call.Arguments[0].Value);
        }

        if (call.TargetMethod.Name is nameof(Task.ConfigureAwait) or nameof(ValueTask<>.AsTask) or nameof(Task.GetAwaiter)
            && contracts.IsAwaitable(call.TargetMethod.ContainingType))
        {
            return Origin(call.Instance);
        }

        if (IsGenerator(call.TargetMethod))
        {
            return Generator(call);
        }

        if (IsDeferredOperator(call.TargetMethod))
        {
            return Pipeline(call);
        }

        return ForwardedResult(call, receiver is not null && IsValid(receiver));
    }

    private Origins? ForwardedResult(IInvocationOperation call, bool bound)
    {
        var result = contracts.Unwrap(call.TargetMethod.ReturnType);
        if (PageSources.IsQuery(result, query))
        {
            return NewQuery(call, bound || SuppliesMember(call));
        }

        if (ApplicationSymbolFacts.Same(result, expected))
        {
            return bound || SuppliesMember(call) ? Input : null;
        }

        return IsInput(call.Instance) || call.Arguments.Any(argument => IsInput(argument.Value)) ? Input : null;
    }

    private bool SuppliesMember(IInvocationOperation call)
    {
        return call.Instance is { } receiver && SuppliesMember(receiver)
            || call.Arguments.Any(item => SuppliesMember(item.Value));
    }

    private bool SuppliesMember(IOperation value)
    {
        return Origin(value) is { } source && IsValid(source)
            && (source == Input || PageSources.IsQuery(value.Type!, query));
    }

    internal bool References(IOperation? value, IMethodSymbol method)
    {
        return PageDelegates.Targets(Origin(value)).SelectMany(targets => targets)
            .Any(target => SymbolEqualityComparer.Default.Equals(target.Method, method));
    }

    private Origins? Clone(Origins? source, WithExpressionSyntax copy)
    {
        if (source == Input)
        {
            return copy.Initializer.Expressions.Count == 0 ? Input : null;
        }

        return NewQuery(copy, source is not null && IsValid(source));
    }

    private Origins? ReadMember(IOperation member, Origins? source)
    {
        return member switch
        {
            IPropertyReferenceOperation { Property.IsIndexer: true } indexer => ReadIndex(indexer, source),
            IPropertyReferenceOperation property when IsStorageProperty(property) => ReadField(property, source),
            IFieldReferenceOperation field => ReadField(field, source),
            IPropertyReferenceOperation { Property.ContainingType.IsAnonymousType: true } anonymous
                => tuples.Get(source, AnonymousIndex(anonymous.Property)),
            IPropertyReferenceOperation { Property.Name: nameof(IGrouping<,>.Key) } group
                when group.Property.ContainingType.MetadataName == typeof(IGrouping<,>).Name => tuples.Get(source, 0),
            IPropertyReferenceOperation { Property.Name: nameof(System.Collections.IEnumerator.Current) } when HasCursor(source)
                => Current(source!),
            IPropertyReferenceOperation property when property.Property.Name is "Value" or "ValueOrDefault"
                && contracts.IsResult(property.Property.ContainingType) => source,
            IPropertyReferenceOperation property when property.Property.Name == nameof(Task<>.Result)
                && contracts.IsAwaitable(property.Property.ContainingType) => source,
            _ => MatchedMember(member.Type, source)
        };
    }

    private static int AnonymousIndex(IPropertySymbol property)
    {
        return property.ContainingType.GetMembers().OfType<IPropertySymbol>()
            .TakeWhile(member => !SymbolEqualityComparer.Default.Equals(member, property)).Count();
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
            IArrayElementReferenceOperation { Indices.Length: 1 } element when element.Indices[0].ConstantValue.Value is int index
                => ReadPosition(ArrayContents(Origin(element.ArrayReference)), index),
            ITupleOperation tuple => tuples.Create(tuple.Elements.Select(StoreValue)),
            IAnonymousObjectCreationOperation creation => tuples.Create(creation.Initializers.Select(StoreValue)),
            IFieldReferenceOperation { Field.ContainingType.IsTupleType: true } field
                => tuples.Get(Origin(field.Instance), PageTuple.Index(field.Field)),
            ILocalReferenceOperation local => ReadSlot(local.Local),
            IParameterReferenceOperation input => ReadSlot(input.Parameter),
            IFlowCaptureReferenceOperation capture => captures.TryGetValue(capture.Id, out var origin) ? origin : null,
            IConversionOperation conversion => StoreValue(conversion.Operand),
            IObjectCreationOperation creation when contracts.IsAwaitable(creation.Type!) && creation.Arguments.Length == 1
                => StoreValue(creation.Arguments[0].Value),
            IObjectCreationOperation creation when PageSources.IsQuery(creation.Type!, query)
                => NewQuery(creation, creation.Arguments.Any(item => SuppliesMember(item.Value))),
            IObjectCreationOperation creation when StoresInputs(creation.Type!) => NewQuery((creation, allocationContext), false),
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
