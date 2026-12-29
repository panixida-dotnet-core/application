using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeReadModelLocation(SymbolAnalysisContext context, INamedTypeSymbol type, string[]? folders)
        {
            var authored = type.Locations.Where(location =>
                _sources.HasAuthoredDeclaration(type, location.SourceTree!, context.CancellationToken)).ToArray();
            if (authored.Length == 0)
            {
                return;
            }

            var misplaced = _layout.HasProjectDirectory && folders is not null
                ? authored.Where(location => _layout.SourceFolders(location.SourceTree!) is not { } source
                    || !source.SequenceEqual(folders, StringComparer.Ordinal)).ToArray()
                : [];

            foreach (var location in misplaced)
            {
                ReportReadModelLocation(context, type, location);
            }

            if (misplaced.Length == 0 && (!ApplicationLayout.IsReadModel(folders)
                || !_layout.HasMatchingFile(type, authored.Select(location => location.SourceTree!), requireProjectFile: true)))
            {
                ReportReadModelLocation(context, type, authored[0]);
            }
        }

        private void ReportReadModelLocation(SymbolAnalysisContext context, INamedTypeSymbol type, Location location)
        {
            ReportFeatureLocation(context, type, location, ApplicationLayout.IsReadModel, ApplicationLayout.ReadModelPath, requireFile: true);
        }
    }
}
