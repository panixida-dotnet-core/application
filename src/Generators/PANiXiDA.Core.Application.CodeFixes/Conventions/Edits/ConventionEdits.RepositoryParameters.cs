using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Rename;

using PANiXiDA.Core.Application.Analyzers.Architecture;

namespace PANiXiDA.Core.Application.CodeFixes;

internal static partial class ConventionEdits
{
    internal static async Task<Solution?> RenameRepositoryParametersAsync(Document document, SyntaxAnnotation repositoryAnnotation,
        string oldParameterName, CancellationToken cancellationToken)
    {
        var repository = await GetAnnotatedTypeAsync(document, repositoryAnnotation, cancellationToken).ConfigureAwait(false);
        if (repository is null)
        {
            return null;
        }

        var solution = document.Project.Solution;
        var expectedName = ApplicationSymbols.RepositoryParameterName(repository)!;
        var references = await SymbolFinder.FindReferencesAsync(repository, solution, cancellationToken).ConfigureAwait(false);
        var groups = references.SelectMany(reference => reference.Locations).GroupBy(reference => reference.Document.Id);
        var parameters = new List<(DocumentId DocumentId, SyntaxAnnotation Annotation)>();

        foreach (var group in groups)
        {
            if (solution.GetDocument(group.Key) is not { } usage
                || !usage.Project.AssemblyName.EndsWith(ApplicationSymbols.ApplicationSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            var root = (await usage.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
            var model = (await usage.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
            var matching = group.Select(reference => root.FindToken(reference.Location.SourceSpan.Start).Parent?
                    .FirstAncestorOrSelf<ParameterSyntax>())
                .OfType<ParameterSyntax>()
                .Distinct()
                .Where(syntax => model.GetDeclaredSymbol(syntax, cancellationToken) is IParameterSymbol symbol
                    && symbol.Name == oldParameterName && symbol.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor }
                    && ApplicationSymbols.Same(symbol.Type.OriginalDefinition, repository.OriginalDefinition))
                .ToDictionary(syntax => syntax, _ => new SyntaxAnnotation());

            if (matching.Count > 0)
            {
                solution = solution.WithDocumentSyntaxRoot(usage.Id, root.ReplaceNodes(matching.Keys,
                    (original, updated) => updated.WithAdditionalAnnotations(matching[original])));
                parameters.AddRange(matching.Values.Select(annotation => (usage.Id, annotation)));
            }
        }

        return await RenameParametersAsync(solution, parameters, expectedName, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<Solution?> RenameParametersAsync(Solution solution,
        IReadOnlyList<(DocumentId DocumentId, SyntaxAnnotation Annotation)> parameters, string expectedName,
        CancellationToken cancellationToken)
    {
        foreach (var parameter in parameters)
        {
            var usage = solution.GetDocument(parameter.DocumentId)!;
            var root = (await usage.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
            var model = (await usage.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
            var syntax = root.GetAnnotatedNodes(parameter.Annotation).OfType<ParameterSyntax>().SingleOrDefault();
            if (syntax is null)
            {
                return null;
            }

            var symbol = model.GetDeclaredSymbol(syntax, cancellationToken)!;
            if (!CanRenameParameter(symbol, expectedName))
            {
                return null;
            }

            solution = await Renamer.RenameSymbolAsync(solution, symbol, default, expectedName, cancellationToken)
                .ConfigureAwait(false);
        }

        return solution;
    }

    private static bool CanRenameParameter(IParameterSymbol parameter, string expectedName)
    {
        return SyntaxFacts.IsValidIdentifier(expectedName)
            && parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
            && !constructor.Parameters.Any(candidate => candidate.Name == expectedName)
            && !parameter.ContainingType.GetMembers(expectedName).Any()
            && !parameter.IsImplicitlyDeclared;
    }
}
