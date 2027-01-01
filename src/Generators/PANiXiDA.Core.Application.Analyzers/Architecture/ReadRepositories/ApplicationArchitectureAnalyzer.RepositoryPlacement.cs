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
        private const string EntitiesNamespaceSegment = "Entities";
        private const string MissingAggregatesMessage = "the corresponding Domain project has no aggregates";

        private static readonly Func<string[], bool> IsAbstractionsFolder = ApplicationLayout.HasAbstractions;

        private void AnalyzeRepositoryPlacement(SymbolAnalysisContext context, INamedTypeSymbol type, Location location)
        {
            var folders = _layout.NamespaceFolders(type);
            var tree = location.SourceTree!;
            if (!ApplicationLayout.HasAbstractions(folders) || !_layout.HasMatchingFile(type))
            {
                var targetNamespace = ApplicationFilePaths.FileName(tree) == type.Name
                    ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder)
                    : null;
                ReportFix(context, ApplicationRules.RepositoryLocation, location, null, targetNamespace, type);
            }

            if (_readRepositories.Value is { } repositories)
            {
                AnalyzeRepositoryName(context, type, location, folders, tree, repositories);
            }
        }

        private void AnalyzeRepositoryName(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            string[]? folders, SyntaxTree tree, (string Feature, string Name)[] repositories)
        {
            var feature = ApplicationLayout.RepositoryFeature(folders);
            var fileFeature = ApplicationLayout.RepositoryFeature(_layout.SourceFolders(tree));
            if (!repositories.Any(repository => repository.Feature == feature && repository.Name == type.Name)
                || (fileFeature is not null && fileFeature != feature))
            {
                var (name, targetNamespace) = GetRepositoryFix(tree, feature, fileFeature, repositories);
                var names = repositories.Select(repository => repository.Name).Distinct(StringComparer.Ordinal);
                ReportFix(context, ApplicationRules.RepositoryName, location, name, targetNamespace, type,
                    repositories.Length == 0 ? MissingAggregatesMessage : string.Join(ApplicationConventions.CommaSeparator, names));
            }
        }

        private (string? Name, string? Namespace) GetRepositoryFix(SyntaxTree tree, string? feature, string? fileFeature,
            (string Feature, string Name)[] repositories)
        {
            var fileName = ApplicationFilePaths.FileName(tree);
            var validFeature = repositories.Any(repository => repository.Feature == feature);
            var unambiguous = fileFeature is not null && (!validFeature || feature == fileFeature)
                && repositories.Count(repository => repository.Feature == fileFeature && repository.Name == fileName) == 1;
            var targetNamespace = unambiguous ? _layout.NamespaceFromFile(tree, IsAbstractionsFolder) : null;
            return (targetNamespace is not null ? fileName : null, targetNamespace);
        }

        private IEnumerable<(string Feature, string Name)> ReadRepositories(INamedTypeSymbol aggregate)
        {
            var feature = AggregateFeatureName(aggregate);
            var collections = ApplicationSymbolFacts.BaseTypes(aggregate)
                .SelectMany(type => type.GetMembers()).OfType<IPropertySymbol>()
                .Where(property => property is { IsStatic: false, IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public }
                    && CollectionElements(property.Type).OfType<INamedTypeSymbol>().Any(IsChild))
                .Select(collection => (
                    feature, ApplicationConventions.InterfacePrefix + aggregate.Name + collection.Name + ReadRepositorySuffix));
            return collections.Prepend((feature, ApplicationConventions.InterfacePrefix + feature + ReadRepositorySuffix));

            bool IsChild(INamedTypeSymbol type) => type is { TypeKind: TypeKind.Class, IsAbstract: false }
                && ApplicationSymbolFacts.Implements(type, _symbols.Entity)
                && !ApplicationSymbolFacts.Implements(type, _symbols.AggregateRoot)
                && type.ContainingNamespace.ContainingNamespace is { Name: EntitiesNamespaceSegment } entities
                && SymbolEqualityComparer.Default.Equals(entities.ContainingNamespace, aggregate.ContainingNamespace);
        }

        private static IEnumerable<ITypeSymbol> CollectionElements(ITypeSymbol type) =>
            type is IArrayTypeSymbol array
                ? [array.ElementType]
                : type.AllInterfaces.Cast<ITypeSymbol>().Prepend(type).OfType<INamedTypeSymbol>()
                    .Where(candidate => candidate.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                    .Select(candidate => candidate.TypeArguments[0]);

    }
}
