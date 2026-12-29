using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private const string PolicySuffix = "Policy";
        private const string ServiceSuffix = "Service";
        private const string OptionsName = "Options";
        private const string FactorySuffix = "Factory";
        private const string EventsFolder = "Events";
        private const string PoliciesFolder = "Policies";
        private const string ServicesFolder = "Services";
        private const string FactoriesFolder = "Factories";
        private const string MatchingFileSuffix = " and file";

        private void AnalyzeFeatureLocations(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, string? requestRole)
        {
            if (requestRole is not null)
            {
                AnalyzeFeatureLocation(context, type, location, folders,
                    candidate => ApplicationLayout.IsUseCase(candidate, requestRole),
                    requestRole == ApplicationSymbols.QuerySuffix ? ApplicationLayout.QueryUseCasePath : ApplicationLayout.CommandUseCasePath,
                    requireFile: false);
            }

            var support = GetSupportTypeFolders(type);
            if (support.Length > 0)
            {
                AnalyzeFeatureLocation(context, type, location, folders,
                    candidate => ApplicationLayout.IsSupportType(candidate, support),
                    ApplicationLayout.FeaturePathPrefix + string.Join(ApplicationLayout.PathSeparator, support),
                    requireFile: true);
            }
        }

        private void AnalyzeFeatureLocation(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, Func<string[]?, bool> matches, string expected, bool requireFile)
        {
            if (!matches(folders) || (requireFile && !_layout.HasMatchingFile(type)))
            {
                ReportFeatureLocation(context, type, location, matches, expected, requireFile);
            }
        }

        private void ReportFeatureLocation(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            Func<string[]?, bool> matches, string expected, bool requireFile)
        {
            var tree = location.SourceTree!;
            var targetNamespace = type.DeclaringSyntaxReferences.Length == 1 && (!requireFile || ApplicationFilePaths.FileName(tree) == type.Name)
                ? _layout.NamespaceFromFile(tree, matches)
                : null;
            ReportFix(context, ApplicationRules.FeatureLayout, location, null, targetNamespace, type,
                expected, requireFile ? MatchingFileSuffix : string.Empty);
        }

        private string[] GetSupportTypeFolders(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class)
            {
                return [];
            }

            if (ApplicationSymbolFacts.Implements(type, _symbols.EventHandler))
            {
                return [EventsFolder];
            }

            return type.Name switch
            {
                var name when HasSuffix(name, PolicySuffix) => [PoliciesFolder],
                var name when HasSuffix(name, ServiceSuffix) => [ServicesFolder],
                var name when HasSuffix(name, OptionsName) => [ApplicationLayout.CommonFolder, OptionsName],
                var name when HasSuffix(name, FactorySuffix) => [ApplicationLayout.CommonFolder, FactoriesFolder],
                _ => []
            };
        }
    }
}
