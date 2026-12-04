using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.SourceGenerators.Querying.Sorting;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static partial class ConventionEdits
{
    private static async Task<bool> CanChangeSortingNamesAsync(Document document, INamedTypeSymbol type, Compilation compilation,
        string name, string? targetNamespace, CancellationToken cancellationToken)
    {
        var marker = compilation.GetTypeByMetadataName(ApplicationSymbols.ReadModelName);
        var affected = new[] { type }.Concat(ApplicationSymbols.Types(type, cancellationToken))
            .Where(candidate => ApplicationSymbols.Implements(candidate, marker));
        var destination = targetNamespace is null ? type.ContainingNamespace : FindNamespace(compilation.GlobalNamespace, targetNamespace.Split('.'));
        foreach (var model in affected)
        {
            var targetName = SortingValidatorGenerator.GetValidatorName(model, containing =>
                ApplicationSymbols.Same(containing, type) ? name : containing.Name);
            if (destination?.GetTypeMembers(targetName).Length > 0)
            {
                return false;
            }

            var generated = compilation.GetTypeByMetadataName(SortingValidatorGenerator.GetQualifiedValidatorName(model));
            if (generated is not null && (await SymbolFinder.FindReferencesAsync(generated, document.Project.Solution, cancellationToken)
                .ConfigureAwait(false)).Any(reference => reference.Locations.Any()))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanGenerateValidator(INamedTypeSymbol model, INamedTypeSymbol marker,
        CancellationToken cancellationToken)
    {
        for (var type = model; type is not null; type = type.ContainingType)
        {
            if (type.IsGenericType)
            {
                return false;
            }
        }

        var name = SortingValidatorGenerator.GetValidatorName(model);
        if (model.ContainingNamespace.GetTypeMembers(name).Length > 0
            || ApplicationSymbols.Types(model.ContainingNamespace, cancellationToken).Any(type =>
                !type.IsAbstract && SymbolEqualityComparer.Default.Equals(type.ContainingNamespace, model.ContainingNamespace)
                && ApplicationSymbols.Implements(type, marker) && SortingValidatorGenerator.GetValidatorName(type) == name))
        {
            return false;
        }

        var paths = SortingValidatorGenerator.GetPaths(model, cancellationToken);
        return paths.Count == paths.Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }
}
