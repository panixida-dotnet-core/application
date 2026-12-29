using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed class PageInput(ITypeSymbol expected)
{
    private readonly HashSet<ISymbol> inputs = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol, ISymbol> requests = new(SymbolEqualityComparer.Default);
    private readonly HashSet<ISymbol> replaced = new(SymbolEqualityComparer.Default);

    internal bool IsForwarded(IOperation value, IMethodSymbol caller, INamedTypeSymbol? query, CancellationToken cancellationToken)
    {
        foreach (var parameter in caller.Parameters)
        {
            if (ApplicationSymbolFacts.Same(parameter.Type, expected))
            {
                inputs.Add(parameter);
            }
            else if (ApplicationSymbolFacts.Implements(parameter.Type, query))
            {
                requests.Add(parameter, parameter);
            }
        }

        var root = value;
        while (root.Parent is { } parent)
        {
            root = parent;
        }

        foreach (var operation in root.Descendants().TakeWhile(item => item.Syntax.SpanStart < value.Syntax.SpanStart))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (operation.Syntax.Span.End <= value.Syntax.SpanStart)
            {
                Track(operation);
            }
        }

        return ComesFromInput(value);
    }

    private void Track(IOperation operation)
    {
        switch (operation)
        {
            case IVariableDeclaratorOperation { Initializer: { } initializer } declaration:
                Assign(declaration.Symbol, initializer.Value);
                break;
            case ISimpleAssignmentOperation assignment:
                Write(assignment.Target, assignment.Value);
                break;
            case IDeconstructionAssignmentOperation assignment:
                Write(assignment.Target, null);
                break;
            case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument:
                Write(argument.Value, null);
                break;
        }
    }

    private void Write(IOperation target, IOperation? value)
    {
        switch (target)
        {
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements)
                {
                    Write(element, null);
                }

                break;
            case IPropertyReferenceOperation property when Request(property) is { } request:
                Update(replaced, request, !ComesFromInput(value));
                break;
            case ILocalReferenceOperation local:
                Assign(local.Local, value);
                break;
            case IParameterReferenceOperation input:
                Assign(input.Parameter, value);
                break;
        }
    }

    private void Assign(ISymbol symbol, IOperation? value)
    {
        Update(inputs, symbol, ComesFromInput(value));
        if (Origin(value) is { } request)
        {
            requests[symbol] = request;
        }
        else
        {
            requests.Remove(symbol);
        }
    }

    private static void Update(HashSet<ISymbol> symbols, ISymbol symbol, bool present)
    {
        if (present)
        {
            symbols.Add(symbol);
        }
        else
        {
            symbols.Remove(symbol);
        }
    }

    private ISymbol? Request(IPropertyReferenceOperation property)
    {
        return property.Property.Name == expected.Name ? Origin(property.Instance) : null;
    }

    private ISymbol? Origin(IOperation? value)
    {
        return value switch
        {
            ILocalReferenceOperation local => requests.TryGetValue(local.Local, out var origin) ? origin : null,
            IParameterReferenceOperation input => requests.TryGetValue(input.Parameter, out var origin) ? origin : null,
            IConversionOperation conversion => Origin(conversion.Operand),
            _ => null
        };
    }

    private bool ComesFromInput(IOperation? value)
    {
        return value switch
        {
            IParameterReferenceOperation input => inputs.Contains(input.Parameter),
            ILocalReferenceOperation local => inputs.Contains(local.Local),
            IConversionOperation conversion => ComesFromInput(conversion.Operand),
            IPropertyReferenceOperation property => Request(property) is { } request && !replaced.Contains(request),
            IConditionalOperation choice => ComesFromInput(choice.WhenTrue) && ComesFromInput(choice.WhenFalse),
            IInvocationOperation call => ComesFromInput(call.Instance) || call.Arguments.Any(argument => ComesFromInput(argument.Value)),
            _ => false
        };
    }
}
