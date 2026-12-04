using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeLocation(SymbolAnalysisContext context, INamedTypeSymbol type, Location location, string? requestRole, bool isReadModel)
        {
            var tree = location.SourceTree!;
            var folders = _layout.NamespaceFolders(type);
            if (_featureLayout)
            {
                AnalyzeFeatureLocations(context, type, location, folders, requestRole, isReadModel);
            }

            if (_abstractions && (ApplicationLayout.HasAbstractions(folders)
                || ApplicationLayout.HasAbstractions(_layout.SourceFolders(tree))))
            {
                var allowed = type.TypeKind is TypeKind.Interface or TypeKind.Delegate || type.IsAbstract || type.IsStatic;
                if (!allowed || !ApplicationLayout.HasAbstractions(folders) || !_layout.HasMatchingFile(type))
                {
                    var expectedNamespace = allowed && ApplicationLayout.FileName(tree) == type.Name
                        ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder)
                        : null;
                    ReportFix(context, ApplicationRules.Abstractions, location, null, expectedNamespace, type);
                }
            }
        }

        private void AnalyzeFeatureLocations(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, string? requestRole, bool isReadModel)
        {
            if (requestRole is not null)
            {
                AnalyzeFeatureLocation(context, type, location, folders,
                    candidate => ApplicationLayout.IsUseCase(candidate, requestRole),
                    requestRole == "Query" ? "<Feature>/Read/<UseCase>" : "<Feature>/(Write|Recurring|Deferred)/<UseCase>",
                    requireFile: false);
            }

            if (isReadModel)
            {
                AnalyzeFeatureLocation(context, type, location, folders, ApplicationLayout.IsReadModel,
                    "<Feature>/<Operation>/<UseCase> or <Feature>/Common/ReadModels", requireFile: true);
            }

            var support = GetSupportTypeFolders(type);
            if (support.Length > 0)
            {
                AnalyzeFeatureLocation(context, type, location, folders,
                    candidate => ApplicationLayout.IsSupportType(candidate, support), "<Feature>/" + string.Join("/", support),
                    requireFile: true);
            }
        }

        private void AnalyzeFeatureLocation(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, Func<string[]?, bool> matches, string expected, bool requireFile)
        {
            var tree = location.SourceTree!;
            if (!matches(folders) || (requireFile && !_layout.HasMatchingFile(type)))
            {
                var targetNamespace = !requireFile || ApplicationLayout.FileName(tree) == type.Name
                    ? _layout.NamespaceFromFile(tree, matches)
                    : null;
                ReportFix(context, ApplicationRules.FeatureLayout, location, null, targetNamespace, type,
                    expected, requireFile ? " and file" : "");
            }
        }

        private string[] GetSupportTypeFolders(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class)
            {
                return [];
            }

            if (ApplicationSymbols.Implements(type, _symbols.EventHandler))
            {
                return ["Events"];
            }

            return type.Name switch
            {
                var name when HasSuffix(name, "Policy") => ["Policies"],
                var name when HasSuffix(name, "Service") => ["Services"],
                var name when HasSuffix(name, "Options") => ["Common", "Options"],
                var name when HasSuffix(name, "Factory") => ["Common", "Factories"],
                _ => []
            };
        }
    }
}
