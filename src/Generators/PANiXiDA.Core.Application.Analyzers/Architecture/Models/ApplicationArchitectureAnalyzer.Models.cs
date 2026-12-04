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
        private const string ReadModelSuffix = "ReadModel";
        private const string FilterName = "Filter";
        private const string ReadModelLabel = "Read model";

        private void AnalyzeModels(SymbolAnalysisContext context, INamedTypeSymbol type, Location location, bool isReadModel)
        {
            if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct))
            {
                return;
            }

            var hasReadModelSuffix = HasSuffix(type.Name, ReadModelSuffix);
            if (ApplicationSymbols.IsConcreteClass(type))
            {
                if (isReadModel)
                {
                    AnalyzeSuffix(context, type, location, ReadModelSuffix);
                }
                else if (hasReadModelSuffix)
                {
                    Report(context, ApplicationRules.ReadModelMarker, location, type);
                }
            }

            var isFilter = HasSuffix(type.Name, FilterName) || ApplicationSymbolFacts.Implements(type, _symbols.Filter);
            if (!isReadModel && !hasReadModelSuffix && !isFilter)
            {
                return;
            }

            if (!type.IsRecord || type.TypeKind != TypeKind.Class || !type.IsSealed)
            {
                Report(context, ApplicationRules.RecordShape, location, isReadModel || hasReadModelSuffix ? ReadModelLabel : FilterName, type);
            }

            AnalyzeRecordKeyword(context, type);
        }

        private static void AnalyzeRecordKeyword(SymbolAnalysisContext context, INamedTypeSymbol type)
        {
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax(context.CancellationToken) is RecordDeclarationSyntax declaration
                    && declaration.ClassOrStructKeyword.IsKind(SyntaxKind.ClassKeyword))
                {
                    Report(context, ApplicationRules.RecordKeyword, declaration.ClassOrStructKeyword.GetLocation(), type);
                }
            }
        }
    }
}
