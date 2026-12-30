using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Calls;
using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Shared;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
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

    internal bool IsInput(IOperation? operation) => Origin(operation) == Input;

    private Origins? Request(IPropertyReferenceOperation property)
    {
        return property.Property.Name == expected.Name ? Origin(property.Instance) : null;
    }

    private Origins NewQuery(object site, bool forwarded)
    {
        var identity = (site, allocationContext);
        replaced = forwarded ? replaced.Remove(identity) : replaced.Add(identity);
        return Origins.Empty.Add(identity);
    }

    private bool IsValid(Origins request) => !replaced.Overlaps(request) || restored.Contains(request);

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
}
