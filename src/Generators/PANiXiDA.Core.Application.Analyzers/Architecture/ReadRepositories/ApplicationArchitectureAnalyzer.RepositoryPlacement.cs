using System.Collections.Immutable;

using Humanizer;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private const string ReadRepositorySuffix = "ReadRepository";
        private const string MissingAggregatesMessage = "the corresponding Domain project has no aggregates";

        private static readonly Func<string[], bool> IsAbstractionsFolder = ApplicationLayout.HasAbstractions;

        private void AnalyzeRepositoryPlacement(SymbolAnalysisContext context, INamedTypeSymbol type, Location location)
        {
            var folders = _layout.NamespaceFolders(type);
            var tree = location.SourceTree!;
            if (_abstractions && (!ApplicationLayout.HasAbstractions(folders) || !_layout.HasMatchingFile(type)))
            {
                var targetNamespace = ApplicationFilePaths.FileName(tree) == type.Name
                    ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder)
                    : null;
                ReportFix(context, ApplicationRules.RepositoryLocation, location, null, targetNamespace, type);
            }

            if (_aggregateFeatures.Value is { } features)
            {
                AnalyzeRepositoryName(context, type, location, folders, tree, features);
            }
        }

        private void AnalyzeRepositoryName(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, SyntaxTree tree, string[] features)
        {
            var feature = ApplicationLayout.RepositoryFeature(folders, _abstractions);
            var fileFeature = _abstractions ? ApplicationLayout.RepositoryFeature(_layout.SourceFolders(tree), requireAbstractions: true) : null;
            var validFeature = feature is not null && features.Contains(feature, StringComparer.Ordinal);
            var expected = validFeature ? ApplicationConventions.InterfacePrefix + feature + ReadRepositorySuffix : null;
            if (expected != type.Name || (fileFeature is not null && fileFeature != feature))
            {
                var (name, targetNamespace) = GetRepositoryFix(tree, feature, fileFeature, validFeature, features);
                var names = features.Distinct(StringComparer.Ordinal)
                    .Select(candidate => ApplicationConventions.InterfacePrefix + candidate + ReadRepositorySuffix);
                ReportFix(context, ApplicationRules.RepositoryName, location, name, targetNamespace, type,
                    features.Length == 0 ? MissingAggregatesMessage : string.Join(ApplicationConventions.CommaSeparator, names));
            }
        }

        private (string? Name, string? Namespace) GetRepositoryFix(SyntaxTree tree, string? feature, string? fileFeature,
            bool validFeature, string[] features)
        {
            var fileName = ApplicationFilePaths.FileName(tree);
            var inferredFeature = _abstractions ? fileFeature : feature;
            var inferredName = ApplicationConventions.InterfacePrefix + inferredFeature + ReadRepositorySuffix;
            var unambiguous = inferredFeature is not null && fileName == inferredName
                && (!validFeature || feature == inferredFeature) && features.Count(candidate => candidate == inferredFeature) == 1;
            var targetNamespace = _abstractions && unambiguous ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder) : null;
            var name = unambiguous && (!_abstractions || targetNamespace is not null) ? inferredName : null;
            return (name, targetNamespace);
        }

        private string[]? GetAggregateFeatures(Compilation compilation, CancellationToken cancellationToken)
        {
            var name = compilation.Assembly.Name;
            var domainName = name.Substring(0, name.Length - ApplicationConventions.ApplicationSuffix.Length) + ApplicationSymbols.DomainSuffix;
            var domains = compilation.SourceModule.ReferencedAssemblySymbols.Where(assembly => assembly.Name == domainName).ToArray();
            if (domains.Length != 1 || _symbols.AggregateRoot is null)
            {
                return null;
            }

            return
            [
                .. ApplicationSymbolFacts.Types(domains[0].GlobalNamespace, cancellationToken)
                    .Where(type => ApplicationSymbols.IsConcreteClass(type) && ApplicationSymbolFacts.Implements(type, _symbols.AggregateRoot))
                    .Select(type => type.Name.Pluralize(inputIsKnownToBeSingular: true))
                    .OrderBy(feature => feature, StringComparer.Ordinal)
            ];
        }
    }
}
