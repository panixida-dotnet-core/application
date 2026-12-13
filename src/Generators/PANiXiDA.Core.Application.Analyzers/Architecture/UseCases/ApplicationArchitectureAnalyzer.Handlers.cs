using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeConcreteType(SymbolAnalysisContext context, INamedTypeSymbol type, Location location)
        {
            var isValidator = ApplicationSymbolFacts.Implements(type, _symbols.Validator);
            if (isValidator)
            {
                if (!ApplicationConventions.IsPublic(type))
                {
                    Report(context, ApplicationRules.ValidatorVisibility, location, type);
                }

                if (!type.IsSealed)
                {
                    Report(context, ApplicationRules.SealValidator, location, type);
                }
            }

            var handlers = _symbols.RequestHandlers(type).ToArray();
            if (!type.IsSealed && (handlers.Length > 0 || ApplicationSymbolFacts.Implements(type, _symbols.EventHandler)))
            {
                Report(context, ApplicationRules.SealHandler, location, type);
            }

            AnalyzeOpenRequestValidators(context, type, location, handlers);
            AnalyzeInjectedWriteRepositories(context, type, location);

            if (context.IsGeneratedCode)
            {
                return;
            }

            AnalyzeHandlerContracts(context, type, location, handlers);
            AnalyzeInjectedRepositories(context, type);
        }

        private void AnalyzeHandlerContracts(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            INamedTypeSymbol[] handlers)
        {
            foreach (var handler in handlers)
            {
                var request = handler.TypeArguments[0];
                if (request.TypeKind != TypeKind.Error && request.TypeKind != TypeKind.TypeParameter
                    && !_participants.Value.Validators(request).Any(validator => !_symbols.IsSortingValidator(validator)))
                {
                    Report(context, ApplicationRules.HandlerValidator, location, type, request);
                }

                if (ApplicationSymbolFacts.Same(handler.OriginalDefinition, _symbols.QueryHandler)
                    && _readSide.InvalidQueryResult(handler.TypeArguments[1], context.CancellationToken) is { } invalid)
                {
                    Report(context, ApplicationRules.QueryResult,
                        GetTypeArgumentLocation(context, type, handler, 1) ?? location, type, invalid, handler.TypeArguments[1]);
                }
            }
        }

        private static Location? GetTypeArgumentLocation(SymbolAnalysisContext context, INamedTypeSymbol type,
            INamedTypeSymbol contract, int argumentIndex)
        {
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                var declaration = (TypeDeclarationSyntax)reference.GetSyntax(context.CancellationToken);
                if (declaration.BaseList is not { } list)
                {
                    continue;
                }

                var model = context.Compilation.GetSemanticModel(reference.SyntaxTree);
                foreach (var baseType in list.Types.Select(baseType => baseType.Type))
                {
                    var name = baseType switch
                    {
                        QualifiedNameSyntax qualified => qualified.Right,
                        AliasQualifiedNameSyntax alias => alias.Name,
                        SimpleNameSyntax simple => simple,
                        _ => null
                    };
                    if (ApplicationSymbolFacts.Same(model.GetTypeInfo(baseType, context.CancellationToken).Type, contract)
                        && name is GenericNameSyntax generic
                        && generic.TypeArgumentList.Arguments.Count == contract.Arity)
                    {
                        return generic.TypeArgumentList.Arguments[argumentIndex].GetLocation();
                    }
                }
            }

            return null;
        }
    }
}
