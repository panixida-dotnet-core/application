using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeFeatureVisibility(SymbolAnalysisContext context, INamedTypeSymbol type, string? requestRole, bool isReadModel)
        {
            if (type.TypeKind != TypeKind.Class || ApplicationConventions.IsPublic(type)
                || ApplicationAnalyzerOptions.IsTestProject(context.Options)
                || type.GetAttributes().Any(attribute => ApplicationSymbolFacts.Same(attribute.AttributeClass, _symbols.CompilerGenerated)))
            {
                return;
            }

            if (ApplicationSymbols.IsConcreteClass(type) && ApplicationSymbolFacts.Implements(type, _symbols.Validator))
            {
                return;
            }

            if (requestRole is not null || isReadModel || HasFeatureSuffix(type.Name)
                || _symbols.RequestHandlers(type).Any() || ApplicationSymbolFacts.Implements(type, _symbols.EventHandler))
            {
                Report(context, ApplicationRules.FeatureVisibility, UseCaseLocation(type, context.CancellationToken), type);
            }
        }

        private static bool HasFeatureSuffix(string name) =>
            HasSuffix(name, ApplicationSymbols.CommandSuffix) || HasSuffix(name, ApplicationSymbols.QuerySuffix)
            || HasSuffix(name, HandlerSuffix) || HasSuffix(name, ReadModelSuffix);
    }
}
