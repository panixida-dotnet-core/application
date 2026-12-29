using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageState
{
    private static readonly Origins Input = Origins.Empty;
    private readonly Dictionary<ISymbol, Origins> symbols = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<CaptureId, Origins> captures = [];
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
        foreach (var parameter in parameters)
        {
            if (ApplicationSymbolFacts.Same(parameter.Type, expected))
            {
                symbols.Add(parameter, Input);
            }
            else if (PageSources.IsQuery(parameter.Type, query))
            {
                symbols.Add(parameter, Origins.Empty.Add(new object()));
            }
        }
    }

    private PageState(PageState state)
    {
        restored.UnionWith(state.restored);
        replaced = state.replaced;
        expected = state.expected;
        query = state.query;
        contracts = state.contracts;
        symbols = new Dictionary<ISymbol, Origins>(state.symbols, SymbolEqualityComparer.Default);
        captures = new Dictionary<CaptureId, Origins>(state.captures);
    }

    internal PageState Copy() => new(this);

    internal PageState Capture()
    {
        var closure = Copy();
        closure.captures.Clear();
        return closure;
    }

    internal bool Merge(PageState incoming)
    {
        var previous = replaced.Count;
        var valid = restored.Count;
        restored.IntersectWith(incoming.restored);
        replaced = replaced.Union(incoming.replaced);
        var changed = Merge(symbols, incoming.symbols);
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

    internal void Track(IOperation operation)
    {
        switch (operation)
        {
            case IInvocationOperation or IObjectCreationOperation or IPropertyReferenceOperation or IAwaitOperation
                or IArrayElementReferenceOperation or IThrowOperation:
                if (Exceptional is null)
                {
                    Exceptional = Copy();
                }
                else
                {
                    Exceptional.Merge(this);
                }

                break;
            case IFlowCaptureOperation capture:
                Set(captures, capture.Id, CopyValue(capture.Value, Origin(capture.Value)));
                break;
            case ISimpleAssignmentOperation assignment:
                Write(assignment.Target, Origin(assignment.Value), assignment.IsRef);
                break;
            case IDeconstructionAssignmentOperation assignment:
                Deconstruct(assignment.Target, Origin(assignment.Value));
                break;
            case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument:
                Write(argument.Value, null);
                break;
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
                Deconstruct(tuple.Elements[index], PageTuple.Get(value, index));
            }
        }
        else
        {
            Write(target, value);
        }
    }

    private Origins? CopyValue(IOperation target, Origins? value)
    {
        return target.Type is { IsValueType: true } type && PageSources.IsQuery(type, query)
            ? NewQuery(target, value is not null && IsValid(value))
            : value;
    }

    private void Write(IOperation target, Origins? value, bool byReference = false)
    {
        if (!byReference)
        {
            value = CopyValue(target, value);
        }

        switch (target)
        {
            case IPropertyReferenceOperation property when Request(property) is { } request:
                UpdateMember(request, value == Input);
                break;
            case IFieldReferenceOperation { Field.ContainingType.IsTupleType: true } field:
                var receiver = field.Instance!;
                Write(receiver, PageTuple.Set(Origin(receiver), PageTuple.Index(field.Field), value));
                break;
            case ILocalReferenceOperation local:
                Set(symbols, local.Local, value);
                break;
            case IParameterReferenceOperation input:
                Set(symbols, input.Parameter, value);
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

    private Origins? Invoke(IInvocationOperation call)
    {
        if (contracts.IsFromResult(call.TargetMethod))
        {
            return Origin(call.Arguments[0].Value);
        }

        if (call.TargetMethod.Name is nameof(Task.ConfigureAwait) or nameof(ValueTask<>.AsTask)
            && contracts.IsAwaitable(call.TargetMethod.ContainingType))
        {
            return Origin(call.Instance);
        }

        if (PageSources.IsQuery(contracts.Unwrap(call.TargetMethod.ReturnType), query))
        {
            return NewQuery(call, call.Arguments.Any(item => SuppliesMember(item.Value)));
        }

        return IsInput(call.Instance) || call.Arguments.Any(argument => IsInput(argument.Value)) ? Input : null;
    }

    private bool SuppliesMember(IOperation value)
    {
        return Origin(value) is { } source && IsValid(source)
            && (source == Input || PageSources.IsQuery(value.Type!, query));
    }

    internal bool References(IOperation? value, IMethodSymbol method)
    {
        return Origin(value) is { } origins && origins.OfType<IMethodSymbol>()
            .Any(target => SymbolEqualityComparer.Default.Equals(target, method));
    }

    private Origins? Clone(Origins? source, WithExpressionSyntax copy)
    {
        if (source == Input)
        {
            return copy.Initializer.Expressions.Count == 0 ? Input : null;
        }

        return NewQuery(copy, source is not null && IsValid(source));
    }

    private Origins? Origin(IOperation? value)
    {
        return value switch
        {
            ITupleOperation tuple => PageTuple.Create(tuple.Elements.Select(element => CopyValue(element, Origin(element)))),
            IFieldReferenceOperation { Field.ContainingType.IsTupleType: true } field
                => PageTuple.Get(Origin(field.Instance), PageTuple.Index(field.Field)),
            ILocalReferenceOperation local => symbols.TryGetValue(local.Local, out var origin) ? origin : null,
            IParameterReferenceOperation input => symbols.TryGetValue(input.Parameter, out var origin) ? origin : null,
            IFlowCaptureReferenceOperation capture => captures.TryGetValue(capture.Id, out var origin) ? origin : null,
            IConversionOperation conversion => Origin(conversion.Operand),
            IAwaitOperation awaited => Origin(awaited.Operation),
            IObjectCreationOperation creation when contracts.IsAwaitable(creation.Type!) && creation.Arguments.Length == 1
                => Origin(creation.Arguments[0].Value),
            IObjectCreationOperation creation when PageSources.IsQuery(creation.Type!, query)
                => NewQuery(creation, creation.Arguments.Any(item => SuppliesMember(item.Value))),
            IPropertyReferenceOperation property when property.Property.Name == nameof(Task<>.Result)
                && contracts.IsAwaitable(property.Property.ContainingType) => Origin(property.Instance),
            IPropertyReferenceOperation property when Request(property) is { } request && IsValid(request) => Input,
            IDelegateCreationOperation creation => Origin(creation.Target),
            IFlowAnonymousFunctionOperation function => Origins.Empty.Add(function.Symbol),
            IMethodReferenceOperation reference => Origins.Empty.Add(reference.Method),
            IInvocationOperation { Syntax: WithExpressionSyntax copy } clone => Clone(Origin(clone.Instance), copy),
            IInvocationOperation call => Invoke(call),
            _ => null
        };
    }
}
